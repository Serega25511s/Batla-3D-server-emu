using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private const float DelayedProjectileSimulationStepSeconds = 0.0625f;
    private const float DelayedProjectileMaximumRayDistance = 300f;
    private const double RecoveredScoutMineArmingSeconds = 1d;
    private const double RecoveredSoldierTankMineArmingSeconds = 3d;

    private bool TryRegisterMine(
        NetConnection ownerConnection,
        PlayerSession owner,
        ShootEventMessage shot,
        double placedAtServerSeconds)
    {
        var mineId = shot.UniqueId;
        if (string.IsNullOrWhiteSpace(mineId))
        {
            return false;
        }

        var normalLengthSquared =
            shot.Direction.X * shot.Direction.X +
            shot.Direction.Y * shot.Direction.Y +
            shot.Direction.Z * shot.Direction.Z;
        if (!float.IsFinite(shot.Origin.X) ||
            !float.IsFinite(shot.Origin.Y) ||
            !float.IsFinite(shot.Origin.Z) ||
            !float.IsFinite(normalLengthSquared) ||
            normalLengthSquared < 0.25f)
        {
            return false;
        }

        var inverseNormalLength = 1f / MathF.Sqrt(normalLengthSquared);
        var surfaceNormal = new WireVector3(
            shot.Direction.X * inverseNormalLength,
            shot.Direction.Y * inverseNormalLength,
            shot.Direction.Z * inverseNormalLength);

        var runtime = GetRoomRuntime(owner);
        return runtime.ActiveMines.TryAdd(
            mineId,
            new ActiveMine(
                ownerConnection,
                owner.NetworkId,
                owner.RobotClass,
                owner.Team,
                shot.Origin,
                surfaceNormal,
                shot.ShotTime,
                placedAtServerSeconds));
    }

    private void TryDetonateMine(
        NetServer server,
        PlayerSession shooter,
        string mineId,
        string reason)
    {
        if (string.IsNullOrWhiteSpace(mineId))
        {
            return;
        }

        var runtime = GetRoomRuntime(shooter);
        if (!runtime.ActiveMines.TryGetValue(mineId, out var mine))
        {
            return;
        }

        DetonateMine(server, runtime, mineId, mine, reason);
    }

    private void TryDetonateMinesAtDelayedImpact(
        NetServer server,
        PlayerSession shooter,
        ActiveShot shot,
        DelayedImpactSegment impactSegment,
        WireVector3? exactImpactPosition)
    {
        var radiusSquared = GetDelayedMineImpactRadiusSquared(shot);
        if (radiusSquared <= 0f)
        {
            return;
        }

        if (exactImpactPosition is { } exactPosition)
        {
            if (!IsFiniteVector(exactPosition))
            {
                return;
            }

            var exactRuntime = GetRoomRuntime(shooter);
            var exactMines = exactRuntime.ActiveMines
                .Where(pair =>
                    SquaredDistance(pair.Value.Position, exactPosition) <=
                    radiusSquared)
                .ToArray();
            foreach (var pair in exactMines)
            {
                DetonateMine(
                    server,
                    exactRuntime,
                    pair.Key,
                    pair.Value,
                    $"exact delayed projectile impact by actor {shooter.NetworkId}");
            }

            return;
        }

        if (!impactSegment.HasRay)
        {
            return;
        }

        var direction = NormalizeDirection(shot.Direction, default);
        var directionLengthSquared =
            direction.X * direction.X +
            direction.Y * direction.Y +
            direction.Z * direction.Z;
        if (directionLengthSquared < 0.5f)
        {
            return;
        }

        var runtime = GetRoomRuntime(shooter);
        string? anchorMineId = null;
        var anchorAlong = float.NegativeInfinity;
        var anchorDistanceSquared = float.PositiveInfinity;
        foreach (var pair in runtime.ActiveMines.ToArray())
        {
            var collisionAlong = ClosestDelayedImpactPointAlongRay(
                shot.Origin,
                direction,
                impactSegment,
                pair.Value.Position,
                out var distanceSquared);
            if (!float.IsFinite(distanceSquared) || distanceSquared > radiusSquared)
            {
                continue;
            }

            if (collisionAlong < anchorAlong ||
                (collisionAlong == anchorAlong &&
                 distanceSquared >= anchorDistanceSquared))
            {
                continue;
            }

            anchorMineId = pair.Key;
            anchorAlong = collisionAlong;
            anchorDistanceSquared = distanceSquared;
        }

        if (anchorMineId is null)
        {
            return;
        }

        var collisionPoint = new WireVector3(
            shot.Origin.X + direction.X * anchorAlong,
            shot.Origin.Y + direction.Y * anchorAlong,
            shot.Origin.Z + direction.Z * anchorAlong);
        var selectedMines = runtime.ActiveMines
            .Where(pair => SquaredDistance(pair.Value.Position, collisionPoint) <= radiusSquared)
            .ToArray();
        foreach (var pair in selectedMines)
        {
            DetonateMine(
                server,
                runtime,
                pair.Key,
                pair.Value,
                $"delayed projectile impact by actor {shooter.NetworkId}");
        }
    }

    private static float ClosestDelayedImpactPointAlongRay(
        WireVector3 origin,
        WireVector3 direction,
        DelayedImpactSegment segment,
        WireVector3 target,
        out float distanceSquared)
    {
        var offsetX = target.X - origin.X;
        var offsetY = target.Y - origin.Y;
        var offsetZ = target.Z - origin.Z;
        var along =
            offsetX * direction.X +
            offsetY * direction.Y +
            offsetZ * direction.Z;
        var collisionAlong = Math.Clamp(along, segment.StartDistance, segment.EndDistance);
        var perpendicularX = offsetX - direction.X * collisionAlong;
        var perpendicularY = offsetY - direction.Y * collisionAlong;
        var perpendicularZ = offsetZ - direction.Z * collisionAlong;
        distanceSquared =
            perpendicularX * perpendicularX +
            perpendicularY * perpendicularY +
            perpendicularZ * perpendicularZ;
        return collisionAlong;
    }

    private static float SquaredDistance(WireVector3 left, WireVector3 right)
    {
        var offsetX = left.X - right.X;
        var offsetY = left.Y - right.Y;
        var offsetZ = left.Z - right.Z;
        return offsetX * offsetX + offsetY * offsetY + offsetZ * offsetZ;
    }

    private static float GetDelayedMineImpactRadiusSquared(ActiveShot shot)
    {
        if (shot.ShotType == 10 ||
            (shot.RobotClass == 2 && shot.ShotType is 1 or 10 or 11) ||
            (shot.RobotClass == 3 && shot.ShotType is 1 or 7))
        {
            return 1f;
        }

        var radius = shot.Profile.OuterDamageDistance;
        if (!float.IsFinite(radius) || radius <= 0f)
        {
            return 0f;
        }

        var squared = radius * radius;
        return float.IsFinite(squared) ? squared : 0f;
    }

    private void DetonateMine(
        NetServer server,
        RoomRuntime runtime,
        string mineId,
        ActiveMine mine,
        string reason)
    {
        if (!runtime.ActiveMines.Remove(mineId))
        {
            return;
        }

        if (_sessions.TryGetValue(mine.OwnerConnection, out var owner))
        {
            owner.ActiveShots.Remove(mineId);
        }

        BroadcastMineDel(server, runtime.RoomId, mineId);
        if (_sessions.TryGetValue(mine.OwnerConnection, out owner) &&
            owner.NetworkId == mine.OwnerNetworkId &&
            string.Equals(owner.RoomId, runtime.RoomId, StringComparison.Ordinal))
        {
            if (mine.OwnerRobotClass == 2)
            {
                ApplyScoutMinePellets(server, mine, owner);
            }
            else
            {
                ApplyExplosiveMineDamage(server, mine, owner);
            }
        }

        logger.LogInformation(
            "Detonated class {RobotClass} mine {MineId} in level {LevelId}, mode {GameMode}: {Reason}",
            mine.OwnerRobotClass,
            mineId,
            runtime.LevelId,
            runtime.GameMode,
            reason);
    }

    private void TickMines(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        var tuning = options.Gameplay.Tuning.Mines;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            if (now - runtime.LastMineSweepAtServerSeconds <
                tuning.TriggerSweepIntervalSeconds)
            {
                continue;
            }

            runtime.LastMineSweepAtServerSeconds = now;
            foreach (var pair in runtime.ActiveMines.ToArray())
            {
                var mine = pair.Value;
                if (now - mine.PlacedAtServerSeconds < MineArmingDelaySeconds(mine.OwnerRobotClass))
                {
                    continue;
                }

                var trigger = _sessions.FirstOrDefault(candidate =>
                    IsEnemyMineTriggerTarget(
                        runtime,
                        mine,
                        candidate.Key,
                        candidate.Value,
                        now) &&
                    IsInsideMineTrigger(
                        runtime.LevelId,
                        mine,
                        candidate.Value));
                if (trigger.Key is null)
                {
                    continue;
                }

                DetonateMine(
                    server,
                    runtime,
                    pair.Key,
                    mine,
                    $"armed trigger by actor {trigger.Value.NetworkId}");
            }
        }
    }

    private static double MineArmingDelaySeconds(byte ownerRobotClass) =>
        ownerRobotClass == 2
            ? RecoveredScoutMineArmingSeconds
            : RecoveredSoldierTankMineArmingSeconds;

    private bool IsEnemyMineTriggerTarget(
        RoomRuntime runtime,
        ActiveMine mine,
        NetConnection connection,
        PlayerSession target,
        double now)
    {
        if (!target.IsInGame ||
            target.IsDead ||
            !string.Equals(target.RoomId, runtime.RoomId, StringComparison.Ordinal) ||
            target.PositionX is null ||
            target.PositionY is null ||
            target.PositionZ is null)
        {
            return false;
        }

        var tuning = options.Gameplay.Tuning.Mines;

        if (!IsPoseFreshForTargeting(
                target,
                now,
                tuning.TriggerPoseFreshnessSeconds))
        {
            return false;
        }
        if (connection == mine.OwnerConnection)
        {
            return tuning.OwnerTriggers;
        }

        var isAlly =
            target.GameMode != 1 &&
            mine.OwnerTeam != 0 &&
            target.Team != 0 &&
            target.Team == mine.OwnerTeam;
        return !isAlly || tuning.AlliesTrigger;
    }

    private bool IsInsideMineTrigger(
        int levelId,
        ActiveMine mine,
        PlayerSession target)
    {
        var offsetX = target.PositionX!.Value - mine.Position.X;
        var offsetY = target.PositionY!.Value - mine.Position.Y;
        var offsetZ = target.PositionZ!.Value - mine.Position.Z;
        var tuning = options.Gameplay.Tuning.Mines;
        if (mine.OwnerRobotClass == 3)
        {
            var triggerRadiusSquared =
                tuning.TankTriggerRadiusMeters *
                tuning.TankTriggerRadiusMeters;
            return offsetX * offsetX + offsetY * offsetY + offsetZ * offsetZ <=
                   triggerRadiusSquared &&
                   HasAuthoritativeLineOfSight(
                       levelId,
                       mine.Position,
                       new WireVector3(
                           target.PositionX.Value,
                           target.PositionY.Value,
                           target.PositionZ.Value));
        }

        var along =
            offsetX * mine.SurfaceNormal.X +
            offsetY * mine.SurfaceNormal.Y +
            offsetZ * mine.SurfaceNormal.Z;
        if (along < 0.05f || along > tuning.TripBeamLengthMeters)
        {
            return false;
        }

        var perpendicularX = offsetX - mine.SurfaceNormal.X * along;
        var perpendicularY = offsetY - mine.SurfaceNormal.Y * along;
        var perpendicularZ = offsetZ - mine.SurfaceNormal.Z * along;
        var actorRadiusSquared =
            tuning.TripBeamActorRadiusMeters *
            tuning.TripBeamActorRadiusMeters;
        return perpendicularX * perpendicularX +
               perpendicularY * perpendicularY +
               perpendicularZ * perpendicularZ <= actorRadiusSquared &&
               HasAuthoritativeLineOfSight(
                   levelId,
                   mine.Position,
                   new WireVector3(
                       target.PositionX.Value,
                       target.PositionY.Value,
                       target.PositionZ.Value));
    }

    private void ApplyExplosiveMineDamage(
        NetServer server,
        ActiveMine mine,
        PlayerSession owner)
    {
        if (!TryGetWeaponProfile(
                owner,
                shotType: 13,
                out var profile))
        {
            return;
        }
        var fullDamageRadius = profile.FullDamageDistance;
        var outerRadius = profile.OuterDamageDistance;
        if (fullDamageRadius <= 0f || outerRadius <= fullDamageRadius)
        {
            return;
        }

        foreach (var candidate in _sessions.ToArray())
        {
            var target = candidate.Value;
            if (!target.IsInGame ||
                target.IsDead ||
                !string.Equals(target.RoomId, owner.RoomId, StringComparison.Ordinal) ||
                !CanMineDamageTarget(owner, target) ||
                target.PositionX is null ||
                target.PositionY is null ||
                target.PositionZ is null)
            {
                continue;
            }

            var direction = new WireVector3(
                target.PositionX.Value - mine.Position.X,
                target.PositionY.Value - mine.Position.Y,
                target.PositionZ.Value - mine.Position.Z);
            var distance = MathF.Sqrt(
                direction.X * direction.X +
                direction.Y * direction.Y +
                direction.Z * direction.Z);
            if (distance > outerRadius)
            {
                continue;
            }

            if (!HasAuthoritativeLineOfSight(
                    owner.LevelId,
                    mine.Position,
                    new WireVector3(
                        target.PositionX.Value,
                        target.PositionY.Value,
                        target.PositionZ.Value)))
            {
                continue;
            }

            if (!WeaponDamageCatalog.TryResolveRadialDamage(
                    profile,
                    distance,
                    out var damage))
            {
                continue;
            }

            ApplyDamage(
                server,
                mine.OwnerConnection,
                owner,
                target.NetworkId,
                damage,
                profile.ArmorPenetrationPercent,
                shotType: 13,
                isHeadshot: false,
                shotOrigin: mine.Position,
                shotDirection: direction,
                impactPosition: mine.Position);
        }
    }

    private void ApplyScoutMinePellets(
        NetServer server,
        ActiveMine mine,
        PlayerSession owner)
    {
        if (!TryGetWeaponProfile(owner, shotType: 13, out var profile))
        {
            return;
        }

        for (var pellet = 0; pellet < profile.ProjectilesPerShot; pellet++)
        {
            if (!WeaponDamageCatalog.TryRollDamage(
                    profile,
                    Random.Shared,
                    out var pelletDamage))
            {
                continue;
            }

            var direction = CreateScoutMinePelletDirection(
                mine.SurfaceNormal,
                profile.Scatter * 0.01f);
            var target = FindFirstMinePelletTarget(owner, mine.Position, direction);
            if (target is null)
            {
                continue;
            }

            ApplyDamage(
                server,
                mine.OwnerConnection,
                owner,
                target.NetworkId,
                pelletDamage,
                profile.ArmorPenetrationPercent,
                shotType: 13,
                isHeadshot: false,
                shotOrigin: mine.Position,
                shotDirection: direction,
                impactPosition: mine.Position);
        }
    }

    private PlayerSession? FindFirstMinePelletTarget(
        PlayerSession owner,
        WireVector3 origin,
        WireVector3 direction)
    {
        var tuning = options.Gameplay.Tuning.Mines;
        var actorRadiusSquared =
            tuning.ScoutPelletActorRadiusMeters *
            tuning.ScoutPelletActorRadiusMeters;
        PlayerSession? nearest = null;
        var nearestAlong = tuning.ScoutPelletMaximumDistanceMeters;
        foreach (var candidate in _sessions.Values)
        {
            if (!candidate.IsInGame ||
                candidate.IsDead ||
                !string.Equals(candidate.RoomId, owner.RoomId, StringComparison.Ordinal) ||
                !CanMineDamageTarget(owner, candidate) ||
                candidate.PositionX is null ||
                candidate.PositionY is null ||
                candidate.PositionZ is null)
            {
                continue;
            }

            var offsetX = candidate.PositionX.Value - origin.X;
            var offsetY = candidate.PositionY.Value - origin.Y;
            var offsetZ = candidate.PositionZ.Value - origin.Z;
            var along =
                offsetX * direction.X +
                offsetY * direction.Y +
                offsetZ * direction.Z;
            if (along <= 0f || along >= nearestAlong)
            {
                continue;
            }

            var perpendicularX = offsetX - direction.X * along;
            var perpendicularY = offsetY - direction.Y * along;
            var perpendicularZ = offsetZ - direction.Z * along;
            if (perpendicularX * perpendicularX +
                perpendicularY * perpendicularY +
                perpendicularZ * perpendicularZ > actorRadiusSquared)
            {
                continue;
            }

            var impactPosition = new WireVector3(
                origin.X + direction.X * along,
                origin.Y + direction.Y * along,
                origin.Z + direction.Z * along);
            if (!HasAuthoritativeLineOfSight(
                    owner.LevelId,
                    origin,
                    impactPosition))
            {
                continue;
            }

            nearest = candidate;
            nearestAlong = along;
        }

        return nearest;
    }

    private bool CanMineDamageTarget(
        PlayerSession owner,
        PlayerSession target)
    {
        var tuning = options.Gameplay.Tuning.Mines;
        if (target.NetworkId == owner.NetworkId)
        {
            return tuning.OwnerTakesDamage;
        }

        var isAlly =
            owner.GameMode != 1 &&
            owner.Team != 0 &&
            target.Team != 0 &&
            owner.Team == target.Team;
        return !isAlly || tuning.AlliesTakeDamage;
    }

    private static WireVector3 CreateScoutMinePelletDirection(
        WireVector3 normal,
        float scatter)
    {
        var randomX = 1f - Random.Shared.NextSingle() * 2f;
        var randomY = 1f - Random.Shared.NextSingle() * 2f;
        var randomLength = MathF.Sqrt(randomX * randomX + randomY * randomY);
        if (randomLength > 0.0001f)
        {
            randomX /= randomLength;
            randomY /= randomLength;
        }

        var radial = Random.Shared.NextSingle();
        var tangentX = -normal.Z;
        var tangentY = 0f;
        var tangentZ = normal.X;
        var bitangentX = normal.Y * tangentZ;
        var bitangentY = normal.Z * tangentX - normal.X * tangentZ;
        var bitangentZ = -normal.Y * tangentX;
        var resolvedScatter = float.IsFinite(scatter)
            ? Math.Clamp(scatter, 0f, 1f)
            : 0f;
        var directionX =
            normal.X +
            (tangentX * randomX + bitangentX * randomY) *
            resolvedScatter *
            radial;
        var directionY =
            normal.Y +
            (tangentY * randomX + bitangentY * randomY) *
            resolvedScatter *
            radial;
        var directionZ =
            normal.Z +
            (tangentZ * randomX + bitangentZ * randomY) *
            resolvedScatter *
            radial;
        var length = MathF.Sqrt(
            directionX * directionX +
            directionY * directionY +
            directionZ * directionZ);
        return new WireVector3(directionX / length, directionY / length, directionZ / length);
    }

    private bool RemoveMineRegistration(
        NetConnection ownerConnection,
        PlayerSession owner,
        string mineId)
    {
        var runtime = GetRoomRuntime(owner);
        if (!runtime.ActiveMines.TryGetValue(mineId, out var mine) ||
            mine.OwnerConnection != ownerConnection)
        {
            return false;
        }

        return runtime.ActiveMines.Remove(mineId);
    }

    private void RemoveOwnedMines(
        NetServer server,
        NetConnection ownerConnection,
        PlayerSession owner,
        bool broadcast)
    {
        if (!TryGetRoomRuntime(owner.RoomId, out var runtime))
        {
            return;
        }

        var keys = runtime.ActiveMines
            .Where(pair => pair.Value.OwnerConnection == ownerConnection)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var key in keys)
        {
            if (!runtime.ActiveMines.Remove(key))
            {
                continue;
            }

            owner.ActiveShots.Remove(key);
            if (broadcast)
            {
                BroadcastMineDel(server, runtime.RoomId, key);
            }
        }
    }

    private void BroadcastMineDel(
        NetServer server,
        string roomId,
        string mineId)
    {
        foreach (var recipient in RoomConnections(roomId))
        {
            var outgoing = server.CreateMessage(32);
            outgoing.Write((byte)NetFlag.MineDel);
            outgoing.Write(mineId);
            server.SendMessage(outgoing, recipient, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private static void SendActiveMines(
        NetServer server,
        NetConnection connection,
        RoomRuntime runtime)
    {
        foreach (var pair in runtime.ActiveMines
                     .OrderBy(pair => pair.Value.OwnerNetworkId)
                     .ThenBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var mine = pair.Value;
            var outgoing = server.CreateMessage(64);
            outgoing.Write((byte)NetFlag.ShootEventServer);
            outgoing.Write(mine.OwnerNetworkId);
            outgoing.Write(mine.Position.X);
            outgoing.Write(mine.Position.Y);
            outgoing.Write(mine.Position.Z);
            outgoing.Write(mine.SurfaceNormal.X);
            outgoing.Write(mine.SurfaceNormal.Y);
            outgoing.Write(mine.SurfaceNormal.Z);
            outgoing.Write((byte)13);
            outgoing.Write(mine.ClientShotTime);
            outgoing.Write(pair.Key);
            server.SendMessage(
                outgoing,
                connection,
                NetDeliveryMethod.ReliableOrdered,
                0);
        }
    }

}
