using Batla.Server.Models;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private void ApplyDirectShotDamage(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        ShootEventMessage shot)
    {
        if (shooter.IsDead || CombatProtocol.UsesDelayedImpact(shooter.RobotClass, shot.ShotType))
        {
            return;
        }

        if (TryApplyDirectShotToCombatDroid(
                server,
                shooter,
                shot))
        {
            return;
        }

        var acceptedHitNumbers = new HashSet<byte>();
        var acceptedPassiveTargets = new HashSet<int>();
        var acceptedTargetHits = 0;
        var projectileLimit = TryGetWeaponProfile(
            shooter,
            shot.ShotType,
            out var profile)
            ? Math.Max(1, (int)profile.ProjectilesPerShot)
            : 1;
        foreach (var hit in shot.Hits)
        {
            if (!acceptedHitNumbers.Add(hit.HitNumber) ||
                hit.HitNumber >= projectileLimit ||
                acceptedTargetHits >= projectileLimit)
            {
                continue;
            }

            if (hit.ObjectType == 1)
            {
                acceptedTargetHits++;
                if (TryValidateDirectMineHit(
                        shooter,
                        hit.MineId,
                        hit.HitNumber,
                        shot,
                        profile))
                {
                    TryDetonateMine(
                        server,
                        shooter,
                        hit.MineId,
                        "direct weapon hit");
                }

                continue;
            }

            if (hit.ObjectType == 2)
            {
                acceptedTargetHits++;
                TryBroadcastLevelEffect(server, shooter, shot);
                continue;
            }

            if (hit.ObjectType is not (0 or 5) || hit.TargetNetworkId == shooter.NetworkId)
            {
                continue;
            }

            acceptedTargetHits++;
            var accepted = TryValidateDirectActorHit(
                shooter,
                hit,
                shot,
                profile,
                out var serverConfirmedHeadshot,
                out var hitOutcome,
                out var missMarginMeters);
            if (!accepted)
            {
                RecordHitRegistrationOutcome(
                    shooter,
                    hitOutcome,
                    missMarginMeters);
                continue;
            }

            var isHeadshot = serverConfirmedHeadshot;
            if (!TryResolveDamage(
                    shooter,
                    shot.ShotType,
                    hasTargetRecord: true,
                    isHeadshot,
                    out var baseDamage,
                    out var armorPenetrationPercent))
            {
                RecordHitRegistrationOutcome(
                    shooter,
                    HitRegistrationOutcome.DamageResolutionFailed,
                    missMarginMeters: null);
                continue;
            }

            RecordHitRegistrationOutcome(
                shooter,
                hitOutcome,
                missMarginMeters);

            ApplyDamage(
                server,
                shooterConnection,
                shooter,
                hit.TargetNetworkId,
                baseDamage,
                armorPenetrationPercent,
                shot.ShotType,
                isHeadshot,
                shotOrigin: shot.Origin,
                shotDirection: shot.Direction);
            if (acceptedPassiveTargets.Add(hit.TargetNetworkId))
            {
                ApplyPassiveUpgradeActorHit(
                    server,
                    shooterConnection,
                    shooter,
                    hit.TargetNetworkId,
                    baseDamage,
                    armorPenetrationPercent,
                    shot.ShotType,
                    shot.Origin,
                    shot.Direction);
            }
        }
    }

    private void ApplyDelayedShotDamage(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        ActiveShot activeShot,
        DelayedDamageMessage delayedDamage,
        WireVector3? impactPosition,
        DelayedImpactSegment impactSegment)
    {
        var acceptedTargets = new HashSet<int>();
        var radialDamage =
            HandGrenadeCatalog.TryGet(
                activeShot.ShotType,
                out var delayedGrenade) &&
            delayedGrenade.BaseDamage > 0 ||
            activeShot.ShotType is 5 or 14 or 15 &&
            activeShot.Profile.OuterDamageDistance >
            activeShot.Profile.FullDamageDistance;
        var acceptedDirectTargets = 0;
        foreach (var target in delayedDamage.Targets)
        {
            if (!acceptedTargets.Add(target.NetworkId) ||
                (!radialDamage && acceptedDirectTargets >= 1) ||
                (target.NetworkId == shooter.NetworkId &&
                 activeShot.RobotClass == 2 &&
                 activeShot.ShotType == 10 &&
                  activeShot.RemainingRicochets >=
                  activeShot.Profile.RicochetCount) ||
                 !TryResolveDelayedDamage(
                     shooter,
                     activeShot,
                     target,
                     impactPosition,
                     impactSegment,
                     out var baseDamage,
                     out var armorPenetrationPercent))
            {
                continue;
            }

            if (!radialDamage)
            {
                acceptedDirectTargets++;
            }

            ApplyDamage(
                server,
                shooterConnection,
                shooter,
                target.NetworkId,
                baseDamage,
                armorPenetrationPercent,
                activeShot.ShotType,
                target.IsHeadshot,
                impactPosition ?? activeShot.Origin,
                activeShot.Direction,
                impactPosition);
            ApplyPassiveUpgradeActorHit(
                server,
                shooterConnection,
                shooter,
                target.NetworkId,
                baseDamage,
                armorPenetrationPercent,
                activeShot.ShotType,
                impactPosition ?? activeShot.Origin,
                activeShot.Direction);
        }
    }

    private bool TryResolveDelayedDamage(
        PlayerSession shooter,
        ActiveShot activeShot,
        DelayedDamageTarget target,
        WireVector3? impactPosition,
        DelayedImpactSegment impactSegment,
        out short damage,
        out byte armorPenetrationPercent)
    {
        if (impactPosition is { } grenadeImpact &&
            HandGrenadeCatalog.TryGet(activeShot.ShotType, out var grenade) &&
            grenade.BaseDamage > 0)
        {
            if (!IsReportedTargetInsideGrenadeRadius(
                    shooter,
                    target.NetworkId,
                    target.SnapshotTime,
                    grenadeImpact,
                    grenade.EffectRadius))
            {
                damage = 0;
                armorPenetrationPercent = 0;
                return false;
            }

            damage = grenade.BaseDamage;
            armorPenetrationPercent =
                grenade.ArmorPenetrationPercent;
            return true;
        }

        if (impactPosition is { } exactPosition &&
            activeShot.ShotType is 5 or 14 or 15 &&
            activeShot.Profile.OuterDamageDistance >
            activeShot.Profile.FullDamageDistance)
        {
            if (!TryResolveReportedRadialTarget(
                    shooter,
                    target.NetworkId,
                    target.SnapshotTime,
                    exactPosition,
                    activeShot.Profile.OuterDamageDistance,
                    out _,
                    out var targetPosition))
            {
                damage = 0;
                armorPenetrationPercent = 0;
                return false;
            }

            var offsetX = targetPosition.X - exactPosition.X;
            var offsetY = targetPosition.Y - exactPosition.Y;
            var offsetZ = targetPosition.Z - exactPosition.Z;
            var distance = MathF.Sqrt(
                offsetX * offsetX +
                offsetY * offsetY +
                offsetZ * offsetZ);
            if (!WeaponDamageCatalog.TryResolveRadialDamage(
                    activeShot.Profile,
                    distance,
                    out damage))
            {
                armorPenetrationPercent = 0;
                return false;
            }

            if (target.IsHeadshot &&
                activeShot.Profile.HeadshotMultiplier > 0d)
            {
                damage = checked((short)Math.Round(
                    damage *
                    activeShot.Profile.HeadshotMultiplier));
            }

            armorPenetrationPercent =
                activeShot.Profile.ArmorPenetrationPercent;
            return damage > 0;
        }

        if (!TryValidateDelayedDirectTarget(
                shooter,
                activeShot,
                target,
                impactSegment))
        {
            damage = 0;
            armorPenetrationPercent = 0;
            return false;
        }

        return TryResolveDamage(
            activeShot.Profile,
            activeShot.ShotType,
            hasTargetRecord: true,
            isHeadshot: target.IsHeadshot,
            out damage,
            out armorPenetrationPercent);
    }

    private bool IsReportedTargetInsideGrenadeRadius(
        PlayerSession shooter,
        int targetNetworkId,
        float targetSnapshotTime,
        WireVector3 impactPosition,
        float radius)
    {
        return TryResolveReportedRadialTarget(
            shooter,
            targetNetworkId,
            targetSnapshotTime,
            impactPosition,
            radius,
            out _,
            out _);
    }

    private static bool TryResolveDamage(
        PlayerSession shooter,
        byte shotType,
        bool hasTargetRecord,
        bool isHeadshot,
        out short damage,
        out byte armorPenetrationPercent)
    {
        TryGetWeaponProfile(shooter, shotType, out var profile);
        return TryResolveDamage(
            profile,
            shotType,
            hasTargetRecord,
            isHeadshot,
            out damage,
            out armorPenetrationPercent);
    }

    private static bool TryResolveDamage(
        WeaponDamageProfile profile,
        byte shotType,
        bool hasTargetRecord,
        bool isHeadshot,
        out short damage,
        out byte armorPenetrationPercent)
    {
        if (HandGrenadeCatalog.TryGet(shotType, out var grenade))
        {
            damage = hasTargetRecord ? grenade.BaseDamage : (short)0;
            armorPenetrationPercent = grenade.ArmorPenetrationPercent;
            return damage > 0;
        }

        if (profile.ConfigurationId != 0 &&
            WeaponDamageCatalog.TryRollDamage(profile, Random.Shared, out damage))
        {
            if (isHeadshot && profile.HeadshotMultiplier > 0d)
            {
                damage = checked((short)Math.Round(
                    damage * profile.HeadshotMultiplier));
            }

            armorPenetrationPercent = profile.ArmorPenetrationPercent;
            return damage > 0;
        }

        damage = 0;
        armorPenetrationPercent = 0;
        return false;
    }

    private void ApplyDamage(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooterSnapshot,
        int targetNetworkId,
        short damage,
        byte armorPenetrationPercent,
        byte shotType,
        bool isHeadshot,
        WireVector3 shotOrigin,
        WireVector3 shotDirection,
        WireVector3? impactPosition = null)
    {
        if (damage <= 0 ||
            !_sessions.TryGetValue(shooterConnection, out var shooter) ||
            shooter.NetworkId != shooterSnapshot.NetworkId ||
            !string.Equals(
                shooter.RoomId,
                shooterSnapshot.RoomId,
                StringComparison.Ordinal))
        {
            return;
        }

        var runtime = GetRoomRuntime(shooter);
        var victimPair = _sessions.FirstOrDefault(pair =>
            pair.Value.IsInGame &&
            pair.Value.NetworkId == targetNetworkId &&
            string.Equals(
                pair.Value.RoomId,
                shooter.RoomId,
                StringComparison.Ordinal));
        if (victimPair.Key is null || victimPair.Value.IsDead)
        {
            return;
        }

        var victim = victimPair.Value;
        var shooterStats = RobotDeviceStats.Aggregate(
            state.GetRobotInventory(shooter.UserId).GetLoadout(shooter.RobotClass));
        var victimStats = RobotDeviceStats.Aggregate(
            state.GetRobotInventory(victim.UserId).GetLoadout(victim.RobotClass));
        var shooterPremium = state.GetPremiumEffects(shooter.UserId);
        var victimPremium = state.GetPremiumEffects(victim.UserId);
        var modifiedDamage = CombatModifierRules.Resolve(
            damage,
            shooterStats.DamagePercent + shooterPremium.AttackPercent,
            shooterStats.CriticalPercent + shooterPremium.BonusCriticalPercent,
            victimStats.Defence + victimPremium.DefencePercent,
            victimStats.DodgePercent + victimPremium.BonusDodgePercent,
            criticalRoll: Random.Shared.Next(100),
            dodgeRoll: Random.Shared.Next(100),
            options.Gameplay.Tuning.DodgeDamageReductionPercent);

        var resolvedDamage = ApplyQuadDamage(
            shooter,
            modifiedDamage.Damage);
        if (victim.RobotClass == 2 &&
            victim.ShieldActive &&
            victim.SpecialEnergy > 0 &&
            IsFacingScoutShield(victim, shotOrigin, shotDirection))
        {
            var shieldTuning = options.Gameplay.Tuning.ScoutShield;
            var absorptionCapacity =
                (long)victim.SpecialEnergy *
                shieldTuning.DamageAbsorbedPerEnergy;
            var absorbedDamage = (int)Math.Min(
                Math.Max(0, (int)resolvedDamage),
                absorptionCapacity);
            var consumedEnergy =
                (absorbedDamage + shieldTuning.DamageAbsorbedPerEnergy - 1) /
                shieldTuning.DamageAbsorbedPerEnergy;
            resolvedDamage = SaturatingShort(resolvedDamage - absorbedDamage);
            var remainingEnergy = SaturatingShort(victim.SpecialEnergy - consumedEnergy);
            var shieldDepleted = remainingEnergy <= 0;
            victim = victim with
            {
                SpecialEnergy = remainingEnergy,
                ShieldActive = !shieldDepleted,
                LastShieldDamageAtServerSeconds = _gameClock.Elapsed.TotalSeconds
            };
            _sessions[victimPair.Key] = victim;

            BroadcastScoutDamageBlocked(server, victim);
            if (shieldDepleted)
            {
                RelayScoutShieldState(server, victimPair.Key, victim);
            }

            if (resolvedDamage <= 0)
            {
                SendDamageFeedback(
                    server,
                    shooterConnection,
                    victim.NetworkId,
                    damage: 0,
                    result: 0);
                BroadcastPlayerVitals(server, victim, causeFlag: 1);
                return;
            }
        }

        var requestedDamage = Math.Max(0, (int)resolvedDamage);
        var armorAvailable = Math.Max(0, (int)victim.Armor);
        var penetration = Math.Clamp((int)armorPenetrationPercent, 0, 100);
        var absorbTarget = (int)Math.Round(requestedDamage * (100 - penetration) / 100d);
        var armorDamage = Math.Min(armorAvailable, absorbTarget);
        var healthDamage = requestedDamage - armorDamage;
        var newArmor = SaturatingShort(armorAvailable - armorDamage);
        var newHealth = SaturatingShort((int)victim.Health - healthDamage);
        var killed = !victim.IsDead && newHealth <= 0;

        victim = victim with
        {
            Health = newHealth,
            Armor = newArmor,
            IsDead = killed || victim.IsDead,
            Deaths = killed ? SaturatingIncrement(victim.Deaths) : victim.Deaths,
            CurrentShootingState = killed ? (byte)0 : victim.CurrentShootingState
        };
        if (killed)
        {
            victim = ResetSecondMachineGun(victim);
            victim = ResetScoutShieldState(server, victimPair.Key, victim);
        }

        _sessions[victimPair.Key] = victim;
        if (killed)
        {
            RemoveActorStatuses(victim, server, broadcast: false);
            RemoveOwnedMines(server, victimPair.Key, victim, broadcast: true);
            HandleTankModuleOwnerDeath(server, victim);
            runtime.CombatDroids.Remove(victim.NetworkId);
        }
        else
        {
            ApplyActorStatus(server, victim, shooter.RobotClass, shotType);
        }

        var isSelfKill = shooterConnection == victimPair.Key;
        var isEnemyKill = !isSelfKill &&
                          (shooter.GameMode == 1 ||
                           shooter.Team == 0 ||
                           victim.Team == 0 ||
                           shooter.Team != victim.Team);
        var secondMachineGunActivated = false;
        if (killed && isEnemyKill)
        {
            shooter = shooter with
            {
                Frags = SaturatingIncrement(shooter.Frags)
            };
            shooter = RegisterEnemyKillForSecondMachineGun(
                shooter,
                out secondMachineGunActivated);
            _sessions[shooterConnection] = shooter;

            if (shooter.GameMode == 2)
            {
                if (shooter.Team == 1)
                {
                    runtime.BlueScore = SaturatingIncrement(runtime.BlueScore);
                }
                else if (shooter.Team == 2)
                {
                    runtime.RedScore = SaturatingIncrement(runtime.RedScore);
                }
            }
        }

        SendDamageFeedback(
            server,
            shooterConnection,
            victim.NetworkId,
            resolvedDamage,
            modifiedDamage.Result);
        BroadcastDamageAccept(
            server,
            victim,
            resolvedDamage,
            shotType,
            stunsVictim: shooter.RobotClass == CrossbowRobotClass);
        BroadcastPlayerVitals(server, victim, causeFlag: 1);

        if (!killed)
        {
            return;
        }

        DropCarriedFlag(server, victim);
        DropCurrentWeapon(server, victim, runtime);
        if (isSelfKill)
        {
            BroadcastUsersStats(server, victim.RoomId);
        }

        BroadcastDeath(
            server,
            shooter.NetworkId,
            victim,
            isHeadshot ? (byte)2 : shotType,
            ResolveDeathImpactPosition(victim, impactPosition, shotOrigin));
        if (secondMachineGunActivated)
        {
            BroadcastSecondMachineGunActivated(server, shooter);
        }

        if (!isSelfKill)
        {
            BroadcastUsersStats(server, victim.RoomId);
        }

        logger.LogInformation(
            "UDP player {Victim} was killed by {Killer}; shot type {ShotType}, HP {Health}, armor {Armor}",
            victim.DisplayName,
            shooter.DisplayName,
            shotType,
            victim.Health,
            victim.Armor);
    }

    private static void SendDamageFeedback(
        NetServer server,
        NetConnection shooterConnection,
        int victimNetworkId,
        short damage,
        byte result)
    {
        var outgoing = server.CreateMessage(12);
        outgoing.Write((byte)NetFlag.Damage);
        outgoing.Write(victimNetworkId);
        outgoing.Write(damage);
        outgoing.Write(result);
        server.SendMessage(outgoing, shooterConnection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private bool IsFacingScoutShield(
        PlayerSession victim,
        WireVector3 shotOrigin,
        WireVector3 shotDirection)
    {
        var viewLengthSquared =
            victim.LastViewX * victim.LastViewX +
            victim.LastViewY * victim.LastViewY +
            victim.LastViewZ * victim.LastViewZ;
        if (viewLengthSquared < 0.0001f)
        {
            return false;
        }

        float incomingX;
        float incomingY;
        float incomingZ;
        if (victim.PositionX is { } positionX &&
            victim.PositionY is { } positionY &&
            victim.PositionZ is { } positionZ)
        {
            incomingX = shotOrigin.X - positionX;
            incomingY = shotOrigin.Y - positionY;
            incomingZ = shotOrigin.Z - positionZ;
        }
        else
        {
            incomingX = -shotDirection.X;
            incomingY = -shotDirection.Y;
            incomingZ = -shotDirection.Z;
        }

        var incomingLengthSquared =
            incomingX * incomingX +
            incomingY * incomingY +
            incomingZ * incomingZ;
        if (incomingLengthSquared < 0.0001f)
        {
            return false;
        }

        var facingDot =
            victim.LastViewX * incomingX +
            victim.LastViewY * incomingY +
            victim.LastViewZ * incomingZ;
        var normalizedFacingDot = facingDot /
            MathF.Sqrt(viewLengthSquared * incomingLengthSquared);
        return float.IsFinite(normalizedFacingDot) &&
               normalizedFacingDot >
               options.Gameplay.Tuning.ScoutShield.MinimumFacingDot;
    }

    private void BroadcastScoutDamageBlocked(NetServer server, PlayerSession victim)
    {
        foreach (var connection in RoomConnections(victim.RoomId))
        {
            var outgoing = server.CreateMessage(8);
            outgoing.Write((byte)NetFlag.ScoutDamageBlocked);
            outgoing.Write(victim.NetworkId);
            server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private void BroadcastDamageAccept(
        NetServer server,
        PlayerSession victim,
        short damage,
        byte shotType,
        bool stunsVictim)
    {
        IEnumerable<NetConnection> recipients;
        if (shotType == StunningShotType)
        {
            recipients = TryGetRoomConnection(victim, out var victimConnection)
                ? [victimConnection]
                : [];
        }
        else
        {
            recipients = RoomConnections(victim.RoomId);
        }

        foreach (var connection in recipients)
        {
            var outgoing = server.CreateMessage(12);
            outgoing.Write((byte)NetFlag.DamageAccept);
            outgoing.Write(victim.NetworkId);
            outgoing.Write(damage);
            outgoing.Write(stunsVictim ? shotType : NonStunningShotType);
            server.SendMessage(
                outgoing,
                connection,
                NetDeliveryMethod.ReliableOrdered,
                0);
        }
    }

    private const byte StunningShotType = 11;

    private const byte NonStunningShotType = 0;

    private const byte CrossbowRobotClass = 2;

    private bool TryGetRoomConnection(
        PlayerSession player,
        out NetConnection connection)
    {
        foreach (var candidate in _sessions.ConnectionsInRoom(player.RoomId))
        {
            if (_sessions.TryGetValue(candidate, out var session) &&
                session.NetworkId == player.NetworkId)
            {
                connection = candidate;
                return true;
            }
        }

        connection = null!;
        return false;
    }

    private void BroadcastDeath(
        NetServer server,
        int killerNetworkId,
        PlayerSession victim,
        byte shotType,
        WireVector3 impactPosition)
    {
        foreach (var connection in RoomConnections(victim.RoomId))
        {
            var outgoing = server.CreateMessage(32);
            outgoing.Write((byte)NetFlag.Death);
            outgoing.Write(killerNetworkId);
            outgoing.Write(victim.NetworkId);
            outgoing.Write(victim.Health);
            outgoing.Write(shotType);
            outgoing.Write(impactPosition.X);
            outgoing.Write(impactPosition.Y);
            outgoing.Write(impactPosition.Z);
            outgoing.Write((short)0);
            server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private static WireVector3 ResolveDeathImpactPosition(
        PlayerSession victim,
        WireVector3? impactPosition,
        WireVector3 fallbackOrigin)
    {
        if (impactPosition is { } resolved && IsFiniteVector(resolved))
        {
            return resolved;
        }

        if (victim.PositionX is { } x &&
            victim.PositionY is { } y &&
            victim.PositionZ is { } z)
        {
            var victimPosition = new WireVector3(x, y, z);
            if (IsFiniteVector(victimPosition))
            {
                return victimPosition;
            }
        }

        return IsFiniteVector(fallbackOrigin)
            ? fallbackOrigin
            : default;
    }

    private static short SaturatingShort(int value) =>
        (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    private static short SaturatingIncrement(short value) =>
        value == short.MaxValue ? short.MaxValue : (short)(value + 1);
}
