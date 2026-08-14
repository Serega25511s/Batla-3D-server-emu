using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private const short RecoveredTankRepairAmount = 1;
    private const double RecoveredTankRepairIntervalSeconds = 1d;

    private void InitializeCombatDroid(PlayerSession owner)
    {
        var runtime = GetRoomRuntime(owner);
        runtime.CombatDroids.Remove(owner.NetworkId);
        if (owner.RobotClass != 3 || !owner.IsInGame || owner.IsDead)
        {
            return;
        }

        var moduleId = owner.SelectedTankModuleId;
        if (moduleId is not (9_920_001 or 9_920_005))
        {
            return;
        }

        var spawn = owner.Spawn ?? LevelSpawnCatalog.SelectForRoom(
            owner.RoomId,
            owner.LevelId,
            owner.GameMode,
            owner.Team);
        var aim = NormalizeDirection(
            new WireVector3(spawn.ViewX, spawn.ViewY, spawn.ViewZ),
            new WireVector3(0f, 0f, 1f));
        var tuning = options.Gameplay.Tuning.CombatDroids;
        runtime.CombatDroids[owner.NetworkId] = new CombatDroidState(
            owner.NetworkId,
            moduleId,
            tuning.MaximumHealth,
            new WireVector3(
                spawn.PositionX,
                spawn.PositionY + tuning.FollowHeightMeters,
                spawn.PositionZ),
            aim,
            _gameClock.Elapsed.TotalSeconds + tuning.InitialShotDelaySeconds);
    }

    private void TickCombatDroids(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        var tuning = options.Gameplay.Tuning.CombatDroids;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            if (now - runtime.LastCombatDroidTickAtServerSeconds <
                tuning.StateTickIntervalSeconds)
            {
                continue;
            }

            runtime.LastCombatDroidTickAtServerSeconds = now;
            foreach (var droid in runtime.CombatDroids.Values.ToArray())
            {
                var ownerPair = _sessions.FirstOrDefault(pair =>
                    pair.Value.NetworkId == droid.OwnerNetworkId &&
                    string.Equals(
                        pair.Value.RoomId,
                        runtime.RoomId,
                        StringComparison.Ordinal));
                if (ownerPair.Key is null ||
                    !ownerPair.Value.IsInGame ||
                    ownerPair.Value.IsDead ||
                    ownerPair.Value.RobotClass != 3)
                {
                    runtime.CombatDroids.Remove(droid.OwnerNetworkId);
                    continue;
                }

                if (droid.Health <= 0)
                {
                    continue;
                }

                var owner = ownerPair.Value;
                UpdateCombatDroidTransform(droid, owner);
                var target = FindCombatDroidTarget(owner, droid, now);
                if (target is not null)
                {
                    droid.Aim = NormalizeDirection(
                        new WireVector3(
                            target.PositionX!.Value - droid.Position.X,
                            target.PositionY!.Value +
                            tuning.TargetAimHeightMeters -
                            droid.Position.Y,
                            target.PositionZ!.Value - droid.Position.Z),
                        droid.Aim);
                }

                foreach (var recipient in RoomConnections(runtime.RoomId))
                {
                    SendCombatDroidUpdate(
                        server,
                        recipient,
                        droid,
                        NetDeliveryMethod.ReliableOrdered);
                }

                if (target is null || now < droid.NextShotAtServerSeconds)
                {
                    continue;
                }

                var shotType = droid.ModuleId == 9_920_001 ? (byte)150 : (byte)152;
                if (!WeaponDamageCatalog.TryGetProfile(3, shotType, out var profile) ||
                    !WeaponDamageCatalog.TryRollDamage(3, shotType, Random.Shared, out var damage))
                {
                    continue;
                }

                droid.NextShotAtServerSeconds = now + profile.ShootIntervalMs / 1000d;
                var shotSequence = Interlocked.Increment(ref runtime.NextDroidShotId);
                var clientSpreadSeed = 1024 + (int)(shotSequence & 1023L);
                var shotId = string.Create(
                    CultureInfo.InvariantCulture,
                    $"dron-{owner.NetworkId}-{shotSequence}_{clientSpreadSeed}");
                BroadcastCombatDroidShot(server, owner, droid, shotType, shotId);
                var damageDirection = ClientSpreadRandom.ApplySpread(
                    droid.Aim,
                    profile.Scatter,
                    clientSpreadSeed);
                if (!DroidShotIntersectsTarget(droid.Position, damageDirection, target))
                {
                    continue;
                }

                ApplyDamage(
                    server,
                    ownerPair.Key,
                    owner,
                    target.NetworkId,
                    damage,
                    profile.ArmorPenetrationPercent,
                    shotType,
                    isHeadshot: false,
                    shotOrigin: droid.Position,
                    shotDirection: damageDirection);
            }
        }
    }

    private bool DroidShotIntersectsTarget(
        WireVector3 origin,
        WireVector3 direction,
        PlayerSession target)
    {
        if (target.PositionX is null || target.PositionY is null || target.PositionZ is null)
        {
            return false;
        }

        var offsetX = target.PositionX.Value - origin.X;
        var tuning = options.Gameplay.Tuning.CombatDroids;
        var offsetY =
            target.PositionY.Value +
            tuning.TargetAimHeightMeters -
            origin.Y;
        var offsetZ = target.PositionZ.Value - origin.Z;
        var along = offsetX * direction.X + offsetY * direction.Y + offsetZ * direction.Z;
        if (along <= 0f)
        {
            return false;
        }

        var perpendicularX = offsetX - direction.X * along;
        var perpendicularY = offsetY - direction.Y * along;
        var perpendicularZ = offsetZ - direction.Z * along;
        var actorRadiusSquared =
            tuning.TargetActorRadiusMeters *
            tuning.TargetActorRadiusMeters;
        return perpendicularX * perpendicularX +
               perpendicularY * perpendicularY +
               perpendicularZ * perpendicularZ <= actorRadiusSquared;
    }

    private void UpdateCombatDroidTransform(
        CombatDroidState droid,
        PlayerSession owner)
    {
        var spawn = owner.Spawn;
        var ownerX = owner.PositionX ?? spawn?.PositionX ?? 0f;
        var ownerY = owner.PositionY ?? spawn?.PositionY ?? 0f;
        var ownerZ = owner.PositionZ ?? spawn?.PositionZ ?? 0f;
        var ownerView = NormalizeDirection(
            new WireVector3(owner.LastViewX, owner.LastViewY, owner.LastViewZ),
            spawn is null
                ? new WireVector3(0f, 0f, 1f)
                : new WireVector3(spawn.Value.ViewX, spawn.Value.ViewY, spawn.Value.ViewZ));
        var horizontalLength = MathF.Sqrt(
            ownerView.X * ownerView.X + ownerView.Z * ownerView.Z);
        var rightX = horizontalLength > 0.001f ? ownerView.Z / horizontalLength : 1f;
        var rightZ = horizontalLength > 0.001f ? -ownerView.X / horizontalLength : 0f;
        var tuning = options.Gameplay.Tuning.CombatDroids;
        droid.Position = new WireVector3(
            ownerX + rightX * tuning.FollowRightOffsetMeters,
            ownerY + tuning.FollowHeightMeters,
            ownerZ + rightZ * tuning.FollowRightOffsetMeters);
        if (ownerView.X * ownerView.X +
            ownerView.Y * ownerView.Y +
            ownerView.Z * ownerView.Z > 0.5f)
        {
            droid.Aim = ownerView;
        }
    }

    private PlayerSession? FindCombatDroidTarget(
        PlayerSession owner,
        CombatDroidState droid,
        double now)
    {
        var tuning = options.Gameplay.Tuning.CombatDroids;
        var maximumRange = droid.ModuleId == 9_920_001
            ? tuning.GunnerTargetRangeMeters
            : tuning.RocketTargetRangeMeters;
        var bestDistanceSquared = maximumRange * maximumRange;
        PlayerSession? best = null;
        foreach (var candidate in _sessions.Values)
        {
            if (!candidate.IsInGame ||
                candidate.IsDead ||
                candidate.NetworkId == owner.NetworkId ||
                !string.Equals(candidate.RoomId, owner.RoomId, StringComparison.Ordinal) ||
                candidate.PositionX is null ||
                candidate.PositionY is null ||
                candidate.PositionZ is null ||
                !IsPoseFreshForTargeting(
                    candidate,
                    now,
                    tuning.TargetPoseFreshnessSeconds) ||
                (owner.GameMode != 1 &&
                 owner.Team != 0 &&
                 candidate.Team != 0 &&
                 owner.Team == candidate.Team))
            {
                continue;
            }

            var deltaX = candidate.PositionX.Value - droid.Position.X;
            var deltaY =
                candidate.PositionY.Value +
                tuning.TargetAimHeightMeters -
                droid.Position.Y;
            var deltaZ = candidate.PositionZ.Value - droid.Position.Z;
            var distanceSquared = deltaX * deltaX + deltaY * deltaY + deltaZ * deltaZ;
            if (distanceSquared >= bestDistanceSquared ||
                !HasAuthoritativeLineOfSight(
                    owner.LevelId,
                    droid.Position,
                    new WireVector3(
                        candidate.PositionX.Value,
                        candidate.PositionY.Value + tuning.TargetAimHeightMeters,
                        candidate.PositionZ.Value)))
            {
                continue;
            }

            best = candidate;
            bestDistanceSquared = distanceSquared;
        }

        return best;
    }

    private static WireVector3 NormalizeDirection(
        WireVector3 value,
        WireVector3 fallback)
    {
        var lengthSquared = value.X * value.X + value.Y * value.Y + value.Z * value.Z;
        if (!float.IsFinite(lengthSquared) || lengthSquared < 0.0001f)
        {
            return fallback;
        }

        var inverseLength = 1f / MathF.Sqrt(lengthSquared);
        var normalized = new WireVector3(
            value.X * inverseLength,
            value.Y * inverseLength,
            value.Z * inverseLength);
        return normalized with { Y = Math.Clamp(normalized.Y, -1f, 1f) };
    }

    private static bool IsFiniteVector(WireVector3 value) =>
        float.IsFinite(value.X) &&
        float.IsFinite(value.Y) &&
        float.IsFinite(value.Z);

    private static void SendCombatDroidUpdate(
        NetServer server,
        NetConnection connection,
        CombatDroidState droid,
        NetDeliveryMethod deliveryMethod)
    {
        var outgoing = server.CreateMessage(40);
        outgoing.Write((byte)NetFlag.UpdateDron);
        outgoing.Write(droid.OwnerNetworkId);
        outgoing.Write(droid.Health);
        outgoing.Write(droid.Position.X);
        outgoing.Write(droid.Position.Y);
        outgoing.Write(droid.Position.Z);
        outgoing.Write(droid.Aim.X);
        outgoing.Write(droid.Aim.Y);
        outgoing.Write(droid.Aim.Z);
        server.SendMessage(outgoing, connection, deliveryMethod, 0);
    }

    private void BroadcastCombatDroidShot(
        NetServer server,
        PlayerSession owner,
        CombatDroidState droid,
        byte shotType,
        string uniqueId)
    {
        foreach (var recipient in RoomConnections(owner.RoomId))
        {
            var outgoing = server.CreateMessage(64);
            outgoing.Write((byte)NetFlag.ShootEventServer);
            outgoing.Write(owner.NetworkId);
            outgoing.Write(droid.Position.X);
            outgoing.Write(droid.Position.Y);
            outgoing.Write(droid.Position.Z);
            outgoing.Write(droid.Aim.X);
            outgoing.Write(droid.Aim.Y);
            outgoing.Write(droid.Aim.Z);
            outgoing.Write(shotType);
            outgoing.Write(GetSessionTime(owner));
            outgoing.Write(uniqueId);
            server.SendMessage(outgoing, recipient, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private bool TryApplyDirectShotToCombatDroid(
        NetServer server,
        PlayerSession shooter,
        ShootEventMessage shot)
    {
        if (shot.Hits.Count != 0 ||
            CombatProtocol.UsesDelayedImpact(shooter.RobotClass, shot.ShotType) ||
            !TryGetWeaponProfile(
                shooter,
                shot.ShotType,
                out var directProfile) ||
            directProfile.ProjectilesPerShot != 1 ||
            !IsFiniteVector(shot.Origin) ||
            !IsFiniteVector(shot.Direction))
        {
            return false;
        }

        if (!TryResolveDamage(
                shooter,
                shot.ShotType,
                hasTargetRecord: true,
                isHeadshot: false,
                out var baseDamage,
                out _))
        {
            return false;
        }

        return TryApplyRayDamageToCombatDroid(
            server,
            shooter,
            shot.Origin,
            shot.Direction,
            baseDamage);
    }

    private bool TryApplyRayDamageToCombatDroid(
        NetServer server,
        PlayerSession shooter,
        WireVector3 origin,
        WireVector3 rawDirection,
        short baseDamage)
    {
        if (!IsFiniteVector(origin) || !IsFiniteVector(rawDirection))
        {
            return false;
        }

        var direction = NormalizeDirection(rawDirection, default);
        if (direction == default)
        {
            return false;
        }

        CombatDroidState? nearest = null;
        var tuning = options.Gameplay.Tuning.CombatDroids;
        var nearestAlong = tuning.IncomingRayMaximumDistanceMeters;
        var hitRadiusSquared =
            tuning.HitSphereRadiusMeters *
            tuning.HitSphereRadiusMeters;
        var runtime = GetRoomRuntime(shooter);
        foreach (var droid in runtime.CombatDroids.Values)
        {
            if (droid.OwnerNetworkId == shooter.NetworkId || droid.Health <= 0)
            {
                continue;
            }

            var owner = _sessions.Values.FirstOrDefault(candidate =>
                candidate.NetworkId == droid.OwnerNetworkId &&
                candidate.IsInGame &&
                !candidate.IsDead &&
                string.Equals(
                    candidate.RoomId,
                    shooter.RoomId,
                    StringComparison.Ordinal));
            if (owner is null ||
                (shooter.GameMode != 1 &&
                 shooter.Team != 0 &&
                 owner.Team != 0 &&
                 shooter.Team == owner.Team))
            {
                continue;
            }

            var offsetX = droid.Position.X - origin.X;
            var offsetY = droid.Position.Y - origin.Y;
            var offsetZ = droid.Position.Z - origin.Z;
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
                perpendicularZ * perpendicularZ > hitRadiusSquared)
            {
                continue;
            }

            nearest = droid;
            nearestAlong = along;
        }

        if (nearest is null)
        {
            return false;
        }

        var attackerStats = RobotDeviceStats.Aggregate(
            state.GetRobotInventory(shooter.UserId).GetLoadout(shooter.RobotClass));
        var modified = CombatModifierRules.Resolve(
            baseDamage,
            attackerStats.DamagePercent,
            attackerStats.CriticalPercent,
            victimDefencePercent: 0,
            victimDodgePercent: 0,
            criticalRoll: Random.Shared.Next(100),
            dodgeRoll: 99,
            options.Gameplay.Tuning.DodgeDamageReductionPercent);
        var resolvedDamage = ApplyQuadDamage(shooter, modified.Damage);
        nearest.Health = Math.Max(0, nearest.Health - resolvedDamage);

        var ownerPair = _sessions.First(pair =>
            pair.Value.NetworkId == nearest.OwnerNetworkId);
        foreach (var recipient in RoomConnections(shooter.RoomId))
        {
            SendCombatDroidUpdate(
                server,
                recipient,
                nearest,
                NetDeliveryMethod.ReliableOrdered);
        }

        var hitCue = server.CreateMessage(1);
        hitCue.Write((byte)NetFlag.DronDamage);
        server.SendMessage(hitCue, ownerPair.Key, NetDeliveryMethod.ReliableOrdered, 0);

        if (nearest.Health <= 0)
        {
            var dead = server.CreateMessage(8);
            dead.Write((byte)NetFlag.DronDead);
            dead.Write(nearest.OwnerNetworkId);
            server.SendMessage(dead, ownerPair.Key, NetDeliveryMethod.ReliableOrdered, 0);
        }

        logger.LogInformation(
            "Combat droid {OwnerId} took {Damage} damage from {Shooter}; HP {Health}",
            nearest.OwnerNetworkId,
            resolvedDamage,
            shooter.DisplayName,
            nearest.Health);
        return true;
    }

    private void TickTankSupportModules(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        var tuning = options.Gameplay.Tuning.CombatDroids;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            if (now - runtime.LastTankSupportTickAtServerSeconds <
                RecoveredTankRepairIntervalSeconds)
            {
                continue;
            }

            runtime.LastTankSupportTickAtServerSeconds = now;
            foreach (var pair in _sessions
                         .Where(pair => string.Equals(
                             pair.Value.RoomId,
                             runtime.RoomId,
                             StringComparison.Ordinal))
                         .ToArray())
            {
                var session = pair.Value;
                if (!session.IsInGame ||
                    session.IsDead ||
                    session.RobotClass != 3 ||
                    session.SelectedTankModuleId != 9_920_003 ||
                    now < session.NextTankRepairAtServerSeconds)
                {
                    continue;
                }

                var repairedHealth = session.Health < tuning.RepairMaximumHealth
                    ? (short)Math.Min(
                        tuning.RepairMaximumHealth,
                        session.Health + RecoveredTankRepairAmount)
                    : session.Health;
                var repairedArmor = session.Armor < tuning.RepairMaximumArmor
                    ? (short)Math.Min(
                        tuning.RepairMaximumArmor,
                        session.Armor + RecoveredTankRepairAmount)
                    : session.Armor;
                var repairedVitals =
                    repairedHealth != session.Health ||
                    repairedArmor != session.Armor;
                session = session with
                {
                    Health = repairedHealth,
                    Armor = repairedArmor,
                    NextTankRepairAtServerSeconds =
                        now + RecoveredTankRepairIntervalSeconds
                };
                _sessions[pair.Key] = session;
                if (repairedVitals)
                {
                    BroadcastPlayerVitals(server, session);
                }
            }
        }
    }

    private void HandleTankModuleOwnerDeath(NetServer server, PlayerSession victim)
    {
        if (victim.RobotClass != 3 ||
            victim.SelectedTankModuleId != 9_920_004)
        {
            return;
        }

        var spawn = victim.Spawn;
        var position = new WireVector3(
            victim.PositionX ?? spawn?.PositionX ?? 0f,
            victim.PositionY ?? spawn?.PositionY ?? 0f,
            victim.PositionZ ?? spawn?.PositionZ ?? 0f);
        var wireSeed = 1024 + Random.Shared.Next(1024);
        foreach (var recipient in RoomConnections(victim.RoomId))
        {
            var outgoing = server.CreateMessage(24);
            outgoing.Write((byte)NetFlag.LevelTankDronCluter);
            outgoing.Write(victim.NetworkId);
            outgoing.Write(position.X);
            outgoing.Write(position.Y);
            outgoing.Write(position.Z);
            outgoing.Write(wireSeed);
            server.SendMessage(outgoing, recipient, NetDeliveryMethod.ReliableOrdered, 0);
        }

        ApplyClusterDamagePolicy(server, victim, position);
    }

    private void SendCreateRobot(
        NetServer server,
        NetConnection connection,
        PlayerSession session,
        bool includeInitialGrenades,
        bool replayCurrentPose = false)
    {
        var spawn = session.Spawn ?? LevelSpawnCatalog.SelectForRoom(
            session.RoomId,
            session.LevelId,
            session.GameMode,
            session.Team);
        var currentPositionX = session.PositionX.GetValueOrDefault();
        var currentPositionY = session.PositionY.GetValueOrDefault();
        var currentPositionZ = session.PositionZ.GetValueOrDefault();
        var hasCurrentPose =
            replayCurrentPose &&
            session.LastClientTick >= 0 &&
            session.PositionX.HasValue &&
            session.PositionY.HasValue &&
            session.PositionZ.HasValue;
        var inventory = state.GetRobotInventory(session.UserId);
        var runtime = GetRoomRuntime(session);
        var loadout = inventory.GetLoadout(session.RobotClass);
        var deviceStats = RobotDeviceStats.Aggregate(loadout);
        var activeUpgradeIds = inventory.WeaponUpgrades
            .Where(upgrade => upgrade.Active)
            .Select(upgrade => upgrade.Id)
            .OrderBy(id => id)
            .ToArray();
        var activeSuperBonus = ResolveActiveSuperBonus(session);
        var weaponConfigurationIds = WeaponConfigurationSelector.Select(
            session.RobotClass,
            inventory.OwnedWeapons);
        var outgoing = server.CreateMessage(512);
        outgoing.Write((byte)NetFlag.CreateRobot);
        outgoing.Write(session.NetworkId);
        outgoing.Write((Environment.TickCount ^ session.NetworkId) & 1023);
        outgoing.Write(session.InternalUserId);
        outgoing.Write(session.RobotClass);

        if (session.RobotClass == 3)
        {
            var selectedDroidId = session.SelectedTankModuleId;
            outgoing.Write(selectedDroidId);
            if (selectedDroidId is 9_920_001 or 9_920_005)
            {
                var droidHealth = runtime.CombatDroids.TryGetValue(session.NetworkId, out var droid)
                    ? droid.Health
                    : options.Gameplay.Tuning.CombatDroids.MaximumHealth;
                outgoing.Write(droidHealth);
            }
        }

        outgoing.Write((byte)0);
        outgoing.Write(GetScoreboardLevel(session));
        outgoing.Write(loadout.Configuration);
        outgoing.Write(loadout.Pallet);
        outgoing.Write(activeUpgradeIds.Length);
        foreach (var upgradeId in activeUpgradeIds)
        {
            outgoing.Write(upgradeId);
        }
        outgoing.Write(string.Empty);
        outgoing.Write(session.Health);
        outgoing.Write(session.Armor);
        outgoing.Write(session.SpecialEnergy);
        outgoing.Write(session.CurrentWeapon);
        outgoing.Write(session.CurrentShootingState);

        foreach (var weaponId in weaponConfigurationIds)
        {
            outgoing.Write(weaponId);
        }

        var speedPremium = state.GetPremiumEffects(session.UserId);
        outgoing.Write(
            1f + (deviceStats.SpeedPercent + speedPremium.BonusSpeedPercent) / 100f);
        outgoing.Write((byte)(
            state.GetPremiumEffects(session.UserId)
                .Has(PremiumSlot.InstantRespawn)
                ? 1
                : 0));
        outgoing.Write((byte)(
            state.GetPremiumEffects(session.UserId).Has(PremiumSlot.AirControl)
                ? 1
                : 0));
        outgoing.Write(session.Team);
        outgoing.Write(activeSuperBonus.Variant);
        outgoing.Write(activeSuperBonus.RemainingSeconds);
        outgoing.Write((byte)(session.SecondMachineGunActive ? 1 : 0));

        if (session.RobotClass == 2)
        {
            outgoing.Write((byte)(session.ShieldActive ? 1 : 0));
        }

        outgoing.Write(0f);

        outgoing.Write(
            hasCurrentPose
                ? session.LastClientTick
                : GetRawMovementTick(session));
        outgoing.Write(
            hasCurrentPose
                ? session.LastInputState
                : (byte)0);
        outgoing.Write(hasCurrentPose ? session.LastViewX : -spawn.ViewX);
        outgoing.Write(hasCurrentPose ? session.LastViewY : -spawn.ViewY);
        outgoing.Write(hasCurrentPose ? session.LastViewZ : -spawn.ViewZ);
        outgoing.Write(hasCurrentPose ? currentPositionX : spawn.PositionX);
        outgoing.Write(hasCurrentPose ? currentPositionY : spawn.PositionY);
        outgoing.Write(hasCurrentPose ? currentPositionZ : spawn.PositionZ);

        outgoing.Write((byte)1);
        outgoing.Write((byte)0);
        outgoing.Write(0f);
        outgoing.Write(0f);
        outgoing.Write(0f);
        outgoing.Write((byte)0);
        outgoing.Write(6f);
        outgoing.Write(0f);

        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
        if (runtime.CombatDroids.TryGetValue(session.NetworkId, out var initialDroid))
        {
            SendCombatDroidUpdate(
                server,
                connection,
                initialDroid,
                NetDeliveryMethod.ReliableOrdered);
        }

        if (!includeInitialGrenades)
        {
            return;
        }

        foreach (var grenade in session.GrenadeAmmo.OrderBy(pair => pair.Key))
        {
            SendAmmoDelta(server, connection, grenade.Key, grenade.Value, autoSwitch: false);
        }
    }

    private (byte Variant, float RemainingSeconds) ResolveActiveSuperBonus(
        PlayerSession session)
    {
        var remainingSeconds =
            session.ActiveSuperBonusExpiresAtServerSeconds -
            _gameClock.Elapsed.TotalSeconds;
        if (session.ActiveSuperBonusVariant is not (0 or 1) ||
            !double.IsFinite(remainingSeconds) ||
            remainingSeconds <= 0d)
        {
            return (byte.MaxValue, 0f);
        }

        return (
            session.ActiveSuperBonusVariant,
            (float)Math.Min(
                remainingSeconds,
                options.Gameplay.SuperBonus.DurationSeconds));
    }

    private float GetSessionTime(PlayerSession session)
        => GetSessionTime(
            session,
            _gameClock.Elapsed.TotalSeconds);

    private float GetSessionTime(
        PlayerSession session,
        double now)
    {
        var runtime = GetRoomRuntime(session);
        return runtime.MatchStarted
            ? (float)Math.Max(
                0d,
                now - runtime.MatchStartedAtServerSeconds)
            : 0f;
    }

    private short GetInitialSpecialEnergy(string userId, byte robotClass)
    {
        if (robotClass != 2)
        {
            return 0;
        }

        var loadout = state.GetRobotInventory(userId).GetLoadout(robotClass);
        var shieldEnergy = RobotDeviceStats.Aggregate(loadout).ShieldEnergy;
        return (short)Math.Clamp(shieldEnergy, 0, short.MaxValue);
    }

}
