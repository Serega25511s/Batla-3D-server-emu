using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private readonly Dictionary<string, PassiveUpgradeRoomRuntime>
        _passiveUpgradeRoomRuntimes = new(StringComparer.Ordinal);

    private void ApplyPassiveUpgradeActorHit(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        int primaryTargetNetworkId,
        short acceptedBaseDamage,
        byte armorPenetrationPercent,
        byte shotType,
        WireVector3 shotOrigin,
        WireVector3 shotDirection)
    {
        var policy = options.Gameplay.PassiveUpgrades;
        if (!policy.Enabled || acceptedBaseDamage <= 0)
        {
            return;
        }

        if (!TryFindRoomPlayer(
                shooter.RoomId,
                primaryTargetNetworkId,
                out _,
                out var primary) ||
            !PassiveUpgradeRules.AreEnemies(
                shooter.GameMode,
                shooter.Team,
                primary.Team))
        {
            return;
        }

        if (PassiveUpgradeRules.IsPolarizer(
                shooter.RobotClass,
                shotType,
                shooter.ActiveUpgradeIds))
        {
            ApplyPassiveRadialDamage(
                server,
                shooterConnection,
                shooter,
                primaryTargetNetworkId,
                GetPosition(primary),
                policy.Polarizer.RadiusMeters,
                PassiveUpgradeRules.ScaleDamage(
                    acceptedBaseDamage,
                    policy.Polarizer.DamageMultiplier),
                armorPenetrationPercent,
                shotType,
                policy.Polarizer.MaximumAdditionalTargets,
                shotDirection);
        }

        if (PassiveUpgradeRules.IsFireArrows(
                shooter.RobotClass,
                shotType,
                shooter.ActiveUpgradeIds) &&
            !primary.IsDead)
        {
            ActivateFireArrowsBurn(
                server,
                shooterConnection,
                shooter,
                primary,
                shotOrigin,
                shotDirection);
        }

        if (PassiveUpgradeRules.IsTracers(
                shooter.RobotClass,
                shotType,
                shooter.ActiveUpgradeIds))
        {
            ApplyPassiveRadialDamage(
                server,
                shooterConnection,
                shooter,
                primaryTargetNetworkId,
                GetPosition(primary),
                policy.Tracers.RadiusMeters,
                PassiveUpgradeRules.ScaleDamage(
                    acceptedBaseDamage,
                    policy.Tracers.DamageMultiplier),
                armorPenetrationPercent,
                shotType,
                policy.Tracers.MaximumAdditionalTargets,
                shotDirection);
        }

        if (PassiveUpgradeRules.IsAmplifiedMagnet(
                shooter.RobotClass,
                shotType,
                shooter.ActiveUpgradeIds) &&
            !primary.IsDead)
        {
            ApplyAmplifiedMagnetPull(
                server,
                shooter,
                primaryTargetNetworkId,
                shotOrigin);
        }
    }

    private void RegisterPassiveUpgradeDelayedImpact(
        NetConnection shooterConnection,
        PlayerSession shooter,
        ActiveShot activeShot,
        string shotId,
        WireVector3? impactPosition)
    {
        var policy = options.Gameplay.PassiveUpgrades;
        if (!policy.Enabled ||
            !PassiveUpgradeRules.IsSprayer(
                shooter.RobotClass,
                activeShot.ShotType,
                shooter.ActiveUpgradeIds))
        {
            return;
        }

        if (impactPosition is not { } position ||
            !IsFiniteVector(position))
        {
            return;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        var room = GetPassiveUpgradeRoomRuntime(shooter.RoomId);
        room.GasClouds[new PassiveShotKey(shooter.NetworkId, shotId)] =
            new ActiveGasCloud(
                shooterConnection,
                shooter.NetworkId,
                position,
                now + policy.Sprayer.DurationSeconds,
                now + policy.Sprayer.TickIntervalSeconds);
    }

    private void TickPassiveWeaponUpgrades(NetServer server)
    {
        var policy = options.Gameplay.PassiveUpgrades;
        if (!policy.Enabled)
        {
            return;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        TickFireArrowsBurns(server, policy, now);
        TickSprayerGasClouds(server, policy, now);
        TickInstabilityGenerators(server, policy, now);
        PrunePassiveUpgradeRuntimes();
    }

    private void TickFireArrowsBurns(
        NetServer server,
        PassiveUpgradeOptions policy,
        double now)
    {
        foreach (var roomPair in _passiveUpgradeRoomRuntimes.ToArray())
        {
            var room = roomPair.Value;
            foreach (var burnPair in room.Burns.ToArray())
            {
                var burn = burnPair.Value;
                if (burn.ExpiresAtServerSeconds <= now ||
                    !_sessions.TryGetValue(
                        burn.ShooterConnection,
                        out var shooter) ||
                    shooter.NetworkId != burn.ShooterNetworkId ||
                     !TryFindRoomPlayer(
                         roomPair.Key,
                         burnPair.Key,
                         out _,
                         out var victim) ||
                     victim.Deaths != burn.VictimDeathsAtActivation ||
                     victim.IsDead)
                {
                    room.Burns.Remove(burnPair.Key);
                    continue;
                }

                if (burn.NextTickAtServerSeconds > now)
                {
                    continue;
                }

                room.Burns[burnPair.Key] = burn with
                {
                    NextTickAtServerSeconds =
                        now + burn.TickIntervalSeconds
                };
                ApplyDamage(
                    server,
                    burn.ShooterConnection,
                    shooter,
                    burnPair.Key,
                    burn.DamagePerTick,
                    burn.ArmorPenetrationPercent,
                    burn.SourceShotType,
                    isHeadshot: false,
                    burn.ShotOrigin,
                    burn.ShotDirection);
            }
        }
    }

    private void TickSprayerGasClouds(
        NetServer server,
        PassiveUpgradeOptions policy,
        double now)
    {
        foreach (var roomPair in _passiveUpgradeRoomRuntimes.ToArray())
        {
            var room = roomPair.Value;
            foreach (var cloudPair in room.GasClouds.ToArray())
            {
                var cloud = cloudPair.Value;
                if (cloud.ExpiresAtServerSeconds <= now ||
                    !_sessions.TryGetValue(
                        cloud.ShooterConnection,
                        out var shooter) ||
                    shooter.NetworkId != cloud.ShooterNetworkId)
                {
                    room.GasClouds.Remove(cloudPair.Key);
                    continue;
                }

                if (cloud.NextTickAtServerSeconds > now)
                {
                    continue;
                }

                room.GasClouds[cloudPair.Key] = cloud with
                {
                    NextTickAtServerSeconds =
                        now + policy.Sprayer.TickIntervalSeconds
                };
                ApplyPassiveRadialDamage(
                    server,
                    cloud.ShooterConnection,
                    shooter,
                    excludedTargetNetworkId: shooter.NetworkId,
                    cloud.Position,
                    policy.Sprayer.RadiusMeters,
                    policy.Sprayer.DamagePerTick,
                    policy.Sprayer.ArmorPenetrationPercent,
                    shotType: 14,
                    policy.Sprayer.MaximumTargetsPerTick,
                    fallbackDirection: default);
            }
        }
    }

    private void TickInstabilityGenerators(
        NetServer server,
        PassiveUpgradeOptions policy,
        double now)
    {
        foreach (var sessionPair in _sessions.ToArray())
        {
            var shooter = sessionPair.Value;
            if (!shooter.IsInGame ||
                shooter.IsDead ||
                !PassiveUpgradeRules.IsInstabilityGenerator(
                    shooter.RobotClass,
                    shotType: 15,
                    shooter.ActiveUpgradeIds))
            {
                continue;
            }

            var room = GetPassiveUpgradeRoomRuntime(shooter.RoomId);
            foreach (var shotPair in shooter.ActiveShots
                         .Where(pair => pair.Value.ShotType == 15)
                         .ToArray())
            {
                var key = new PassiveShotKey(shooter.NetworkId, shotPair.Key);
                if (room.LastInstabilityPulseAt.TryGetValue(
                        key,
                        out var lastPulse) &&
                    now - lastPulse <
                    policy.InstabilityGenerator.TickIntervalSeconds)
                {
                    continue;
                }

                var shot = shotPair.Value;
                if (!WeaponUpgradeRules.TryGetProjectilePosition(
                        shot.Origin,
                        shot.Direction,
                        now - shot.SegmentStartedAtServerSeconds,
                        shot.Profile.BulletSpeed,
                        out var projectilePosition))
                {
                    continue;
                }

                room.LastInstabilityPulseAt[key] = now;
                ApplyPassiveRadialDamage(
                    server,
                    sessionPair.Key,
                    shooter,
                    excludedTargetNetworkId: shooter.NetworkId,
                    projectilePosition,
                    policy.InstabilityGenerator.RadiusMeters,
                    policy.InstabilityGenerator.DamagePerTick,
                    policy.InstabilityGenerator.ArmorPenetrationPercent,
                    shotType: 15,
                    policy.InstabilityGenerator.MaximumTargetsPerTick,
                    shot.Direction);
            }

            foreach (var staleKey in room.LastInstabilityPulseAt.Keys
                         .Where(key =>
                             key.OwnerNetworkId == shooter.NetworkId &&
                             !shooter.ActiveShots.ContainsKey(key.ShotId))
                         .ToArray())
            {
                room.LastInstabilityPulseAt.Remove(staleKey);
            }
        }
    }

    private void ActivateFireArrowsBurn(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        PlayerSession victim,
        WireVector3 shotOrigin,
        WireVector3 shotDirection)
    {
        var policy = options.Gameplay.PassiveUpgrades.FireArrows;
        var now = _gameClock.Elapsed.TotalSeconds;
        var room = GetPassiveUpgradeRoomRuntime(shooter.RoomId);
        var nextTick = now + policy.TickIntervalSeconds;
        if (room.Burns.TryGetValue(
                victim.NetworkId,
                out var previous))
        {
            nextTick = Math.Min(
                previous.NextTickAtServerSeconds,
                nextTick);
        }

        room.Burns[victim.NetworkId] = new ActiveFireArrowsBurn(
            shooterConnection,
            shooter.NetworkId,
            victim.Deaths,
            now + policy.DurationSeconds,
            nextTick,
            shotOrigin,
            shotDirection,
            policy.TickIntervalSeconds,
            policy.DamagePerTick,
            policy.ArmorPenetrationPercent,
            SourceShotType: 11);

        var gameplayRoom = GetRoomRuntime(shooter);
        var visualKey =
            new ActorStatusKey(victim.NetworkId, NetFlag.ActorFireState);
        var wasActive =
            gameplayRoom.ActiveActorStatuses.ContainsKey(visualKey);
        gameplayRoom.ActiveActorStatuses[visualKey] =
            now + policy.DurationSeconds;
        if (!wasActive)
        {
            BroadcastActorStatus(
                server,
                gameplayRoom,
                visualKey,
                stateValue: 1);
        }
    }

    private void ApplyAmplifiedMagnetPull(
        NetServer server,
        PlayerSession shooter,
        int targetNetworkId,
        WireVector3 shotOrigin)
    {
        if (!TryFindRoomPlayer(
                shooter.RoomId,
                targetNetworkId,
                out var victimConnection,
                out var victim) ||
            victim.IsDead ||
            GetPosition(victim) is not { } victimPosition)
        {
            return;
        }

        var policy = options.Gameplay.PassiveUpgrades.AmplifiedMagnet;
        var now = _gameClock.Elapsed.TotalSeconds;
        var room = GetPassiveUpgradeRoomRuntime(shooter.RoomId);
        var cooldownKey =
            new MagnetTargetKey(shooter.NetworkId, targetNetworkId);
        if (room.LastMagnetPullAt.TryGetValue(
                cooldownKey,
                out var lastPull) &&
            now - lastPull < policy.TargetCooldownSeconds)
        {
            return;
        }

        var source = GetPosition(shooter) ?? shotOrigin;
        if (!PassiveUpgradeRules.TryComputePulledPosition(
                source,
                victimPosition,
                policy.PullDistanceMeters,
                policy.MinimumSeparationMeters,
                out var pulledPosition))
        {
            return;
        }

        if (!HasAuthoritativeLineOfSight(
                victim.LevelId,
                victimPosition,
                pulledPosition,
                endpointPaddingMeters: 0f))
        {
            return;
        }

        room.LastMagnetPullAt[cooldownKey] = now;
        victim.PoseHistory.Add(
            Math.Max(0, victim.LastClientTick),
            pulledPosition,
            options.Gameplay.CombatValidation.PoseHistorySeconds);
        victim = victim with
        {
            PositionX = pulledPosition.X,
            PositionY = pulledPosition.Y,
            PositionZ = pulledPosition.Z,
            HasAcceptedMovementBaseline = true,
            LastAcceptedPoseAtServerSeconds = now,
            ConsecutiveMovementViolations = 0,
            LastOwnerResyncAtServerSeconds = now
        };
        _sessions[victimConnection] = victim;
        SendOwnerMovementResync(server, victimConnection, victim);
    }

    private void ApplyPassiveRadialDamage(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        int excludedTargetNetworkId,
        WireVector3? center,
        float radius,
        short damage,
        byte armorPenetrationPercent,
        byte shotType,
        int maximumTargets,
        WireVector3 fallbackDirection)
    {
        if (center is not { } origin || damage <= 0)
        {
            return;
        }

        var targets = _sessions
            .Where(pair =>
                pair.Value.IsInGame &&
                !pair.Value.IsDead &&
                pair.Value.NetworkId != shooter.NetworkId &&
                pair.Value.NetworkId != excludedTargetNetworkId &&
                string.Equals(
                    pair.Value.RoomId,
                    shooter.RoomId,
                    StringComparison.Ordinal) &&
                PassiveUpgradeRules.AreEnemies(
                    shooter.GameMode,
                    shooter.Team,
                    pair.Value.Team))
            .Select(pair => (
                Session: pair.Value,
                Position: GetPosition(pair.Value)))
            .Where(candidate =>
                candidate.Position is { } position &&
                PassiveUpgradeRules.IsInsideRadius(
                    origin,
                    position,
                    radius,
                    out _) &&
                HasAuthoritativeLineOfSight(
                    shooter.LevelId,
                    origin,
                    position))
            .Select(candidate =>
            {
                PassiveUpgradeRules.TryGetDistanceSquared(
                    origin,
                    candidate.Position!.Value,
                    out var distanceSquared);
                return (
                    candidate.Session,
                    Position: candidate.Position.Value,
                    DistanceSquared: distanceSquared);
            })
            .OrderBy(candidate => candidate.DistanceSquared)
            .ThenBy(candidate => candidate.Session.NetworkId)
            .Take(maximumTargets)
            .ToArray();

        foreach (var target in targets)
        {
            var direction = new WireVector3(
                target.Position.X - origin.X,
                target.Position.Y - origin.Y,
                target.Position.Z - origin.Z);
            if (!IsFiniteVector(direction) ||
                direction == default)
            {
                direction = fallbackDirection;
            }

            ApplyDamage(
                server,
                shooterConnection,
                shooter,
                target.Session.NetworkId,
                damage,
                armorPenetrationPercent,
                shotType,
                isHeadshot: false,
                origin,
                direction);
        }
    }

    private bool TryFindRoomPlayer(
        string roomId,
        int networkId,
        out NetConnection connection,
        out PlayerSession session)
    {
        var pair = _sessions.FirstOrDefault(candidate =>
            candidate.Value.NetworkId == networkId &&
            string.Equals(
                candidate.Value.RoomId,
                roomId,
                StringComparison.Ordinal));
        connection = pair.Key!;
        session = pair.Value!;
        return pair.Key is not null;
    }

    private static WireVector3? GetPosition(PlayerSession session) =>
        session.PositionX is { } x &&
        session.PositionY is { } y &&
        session.PositionZ is { } z
            ? new WireVector3(x, y, z)
            : null;

    private PassiveUpgradeRoomRuntime GetPassiveUpgradeRoomRuntime(
        string roomId)
    {
        if (_passiveUpgradeRoomRuntimes.TryGetValue(
                roomId,
                out var existing))
        {
            return existing;
        }

        var created = new PassiveUpgradeRoomRuntime();
        _passiveUpgradeRoomRuntimes.Add(roomId, created);
        return created;
    }

    private void PrunePassiveUpgradeRuntimes()
    {
        foreach (var roomPair in _passiveUpgradeRoomRuntimes.ToArray())
        {
            var room = roomPair.Value;
            var sessionsByNetworkId = _sessions.Values
                .Where(session => string.Equals(
                    session.RoomId,
                    roomPair.Key,
                    StringComparison.Ordinal))
                .ToDictionary(
                    session => session.NetworkId,
                    session => session);

            foreach (var key in room.LastInstabilityPulseAt.Keys.ToArray())
            {
                if (!sessionsByNetworkId.TryGetValue(
                        key.OwnerNetworkId,
                        out var owner) ||
                    !owner.ActiveShots.ContainsKey(key.ShotId))
                {
                    room.LastInstabilityPulseAt.Remove(key);
                }
            }

            foreach (var key in room.LastMagnetPullAt.Keys.ToArray())
            {
                if (!sessionsByNetworkId.ContainsKey(key.OwnerNetworkId) ||
                    !sessionsByNetworkId.ContainsKey(key.TargetNetworkId))
                {
                    room.LastMagnetPullAt.Remove(key);
                }
            }

            if (room.Burns.Count == 0 &&
                room.GasClouds.Count == 0 &&
                room.LastInstabilityPulseAt.Count == 0 &&
                room.LastMagnetPullAt.Count == 0)
            {
                _passiveUpgradeRoomRuntimes.Remove(roomPair.Key);
            }
        }
    }

    private void CleanupPassiveUpgradeRoom(string roomId) =>
        _passiveUpgradeRoomRuntimes.Remove(roomId);

    private void CleanupPassiveUpgradeRuntimes() =>
        _passiveUpgradeRoomRuntimes.Clear();

    private sealed class PassiveUpgradeRoomRuntime
    {
        public Dictionary<int, ActiveFireArrowsBurn> Burns { get; } = new();

        public Dictionary<PassiveShotKey, ActiveGasCloud> GasClouds { get; } =
            new();

        public Dictionary<PassiveShotKey, double> LastInstabilityPulseAt
        {
            get;
        } = new();

        public Dictionary<MagnetTargetKey, double> LastMagnetPullAt { get; } =
            new();
    }

    private readonly record struct PassiveShotKey(
        int OwnerNetworkId,
        string ShotId);

    private readonly record struct MagnetTargetKey(
        int OwnerNetworkId,
        int TargetNetworkId);

    private void IgniteActor(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        PlayerSession victim,
        WireVector3 shotOrigin,
        WireVector3 shotDirection,
        CocktailTuningOptions policy)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        var room = GetPassiveUpgradeRoomRuntime(shooter.RoomId);
        var nextTick = now + policy.TickIntervalSeconds;
        if (room.Burns.TryGetValue(victim.NetworkId, out var previous))
        {
            nextTick = Math.Min(previous.NextTickAtServerSeconds, nextTick);
        }

        room.Burns[victim.NetworkId] = new ActiveFireArrowsBurn(
            shooterConnection,
            shooter.NetworkId,
            victim.Deaths,
            now + policy.DurationSeconds,
            nextTick,
            shotOrigin,
            shotDirection,
            policy.TickIntervalSeconds,
            policy.DamagePerTick,
            policy.ArmorPenetrationPercent,
            SourceShotType: 55);

        var gameplayRoom = GetRoomRuntime(shooter);
        var visualKey =
            new ActorStatusKey(victim.NetworkId, NetFlag.ActorFireState);
        var wasActive = gameplayRoom.ActiveActorStatuses.ContainsKey(visualKey);
        gameplayRoom.ActiveActorStatuses[visualKey] =
            now + policy.DurationSeconds;
        if (!wasActive)
        {
            BroadcastActorStatus(server, gameplayRoom, visualKey, stateValue: 1);
        }
    }

    private sealed record ActiveFireArrowsBurn(
        NetConnection ShooterConnection,
        int ShooterNetworkId,
        short VictimDeathsAtActivation,
        double ExpiresAtServerSeconds,
        double NextTickAtServerSeconds,
        WireVector3 ShotOrigin,
        WireVector3 ShotDirection,
        double TickIntervalSeconds,
        short DamagePerTick,
        byte ArmorPenetrationPercent,
        byte SourceShotType);

    private sealed record ActiveGasCloud(
        NetConnection ShooterConnection,
        int ShooterNetworkId,
        WireVector3 Position,
        double ExpiresAtServerSeconds,
        double NextTickAtServerSeconds);
}
