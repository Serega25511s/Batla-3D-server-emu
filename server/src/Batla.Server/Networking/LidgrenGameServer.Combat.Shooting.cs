using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private const double DelayedImpactNetworkTimingToleranceSeconds = 0.25d;
    private const double RecentShotIdRetentionSeconds = 120d;
    private const float ExactImpactRayToleranceMeters = 0.5f;

    private void HandleShootEvent(NetServer server, NetIncomingMessage message)
    {
        if (!_sessions.TryGetValue(message.SenderConnection, out var session))
        {
            logger.LogWarning("Ignoring shoot event before UDP authentication from {Endpoint}", message.SenderEndPoint);
            return;
        }

        var shot = CombatProtocol.ReadShootEvent(message, session.RobotClass);
        var now = _gameClock.Elapsed.TotalSeconds;
        if (!session.IsInGame || session.IsDead)
        {
            return;
        }

        if (!IsShotOriginPlausible(session, shot, out var originReason))
        {
            RecordShotAdmission(session, originReason);
            logger.LogWarning(
                "Rejected shot from {Name}: type {ShotType}, reason {Reason}, " +
                "bound clock offset {Offset:F3}s",
                session.DisplayName,
                shot.ShotType,
                originReason,
                session.MovementTickOffsetSeconds ?? 0d);
            return;
        }

        foreach (var expiredId in session.ActiveShots
                     .Where(pair =>
                         pair.Value.ShotType != 13 &&
                         now - pair.Value.ReceivedAtServerSeconds > 30d)
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            session.ActiveShots.Remove(expiredId);
        }

        var usesDelayedImpact = CombatProtocol.UsesDelayedImpact(session.RobotClass, shot.ShotType);
        var requiresUniqueId =
            usesDelayedImpact ||
            HandGrenadeCatalog.TryGet(shot.ShotType, out _);
        var recentShotIds = session.RecentShotIds
            .Where(pair => now - pair.Value <= RecentShotIdRetentionSeconds)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if ((requiresUniqueId && string.IsNullOrWhiteSpace(shot.UniqueId)) ||
            (!string.IsNullOrWhiteSpace(shot.UniqueId) &&
             recentShotIds.ContainsKey(shot.UniqueId)))
        {
            RecordShotAdmission(session, ShotRejectionReason.MissingOrReplayedId);
            logger.LogDebug(
                "Rejected missing/replayed shot id for type {ShotType} from {Name}",
                shot.ShotType,
                session.DisplayName);
            return;
        }

        ShotCadenceState? previousCadence =
            session.ShotCadenceStates.TryGetValue(shot.ShotType, out var cadenceState)
                ? cadenceState
                : null;
        TryGetWeaponProfile(session, shot.ShotType, out var selectedProfile);
        if (!WeaponCadence.TryAccept(
                session.RobotClass,
                shot.ShotType,
                selectedProfile,
                session.SecondMachineGunActive,
                now,
                previousCadence,
                out var nextCadence))
        {
            RecordShotAdmission(session, ShotRejectionReason.OverCadence);
            logger.LogDebug(
                "Rejected over-cadence shot type {ShotType} from {Name}",
                shot.ShotType,
                session.DisplayName);
            return;
        }

        if (shot.ShotType == 13 &&
            !TryRegisterMine(message.SenderConnection, session, shot, now))
        {
            logger.LogDebug(
                "Rejected duplicate room-scoped mine id {MineId} from {Name}",
                shot.UniqueId,
                session.DisplayName);
            return;
        }

        var weaponAmmo = new Dictionary<byte, short>(session.WeaponAmmo);
        var grenadeAmmo = new Dictionary<byte, short>(session.GrenadeAmmo);
        if (WeaponAmmoCatalog.TryGetProfile(session.RobotClass, shot.ShotType, out _))
        {
            if (!WeaponInventoryRules.TryConsumeTrigger(
                    session.RobotClass,
                    session.OwnedWeapons,
                    weaponAmmo,
                    shot.ShotType,
                    amount: 1,
                    session.WeaponProfiles.GetValueOrDefault(shot.ShotType),
                    out _))
            {
                if (shot.ShotType == 13)
                {
                    RemoveMineRegistration(
                        message.SenderConnection,
                        session,
                        shot.UniqueId);
                }

                RecordShotAdmission(session, ShotRejectionReason.UnownedOrEmptyWeapon);
                logger.LogDebug(
                    "Rejected unowned or empty weapon type {ShotType} from {Name}",
                    shot.ShotType,
                    session.DisplayName);
                return;
            }
        }
        else if (grenadeAmmo.TryGetValue(shot.ShotType, out var grenadeCount))
        {
            if (grenadeCount <= 0 ||
                !TryGetGrenadeInventoryItemId(
                    shot.ShotType,
                    out var inventoryItemId) ||
                !state.TryConsumeInventoryItem(
                    session.UserId,
                    inventoryItemId,
                    amount: 1))
            {
                logger.LogDebug(
                    "Rejected empty grenade type {ShotType} from {Name}",
                    shot.ShotType,
                    session.DisplayName);
                return;
            }

            grenadeAmmo[shot.ShotType] = (short)(grenadeCount - 1);
        }
        else if (SceneThrowableCatalog.IsSceneThrowable(shot.ShotType))
        {
            if (!SceneThrowableCatalog.TryGet(
                    shot.ShotType,
                    session.LevelId,
                    out _))
            {
                RecordShotAdmission(
                    session,
                    ShotRejectionReason.SceneThrowableOffLevel);
                logger.LogWarning(
                    "Rejected scene throwable {ShotType} from {Name} on " +
                    "level {LevelId}, where it does not exist",
                    shot.ShotType,
                    session.DisplayName,
                    session.LevelId);
                return;
            }
        }
        else
        {
            RecordShotAdmission(session, ShotRejectionReason.UnknownShotType);
            logger.LogDebug(
                "Rejected unknown shot type {ShotType} from {Name}",
                shot.ShotType,
                session.DisplayName);
            return;
        }

        var cadenceStates = new Dictionary<byte, ShotCadenceState>(session.ShotCadenceStates)
        {
            [shot.ShotType] = nextCadence
        };
        if (!string.IsNullOrWhiteSpace(shot.UniqueId))
        {
            recentShotIds[shot.UniqueId] = now;
        }

        session = session with
        {
            ShotCadenceStates = cadenceStates,
            WeaponAmmo = weaponAmmo,
            GrenadeAmmo = grenadeAmmo,
            RecentShotIds = recentShotIds
        };
        _sessions[message.SenderConnection] = session;

        if (usesDelayedImpact)
        {
            session.ActiveShots[shot.UniqueId] = new ActiveShot(
                shot.ShotType,
                session.RobotClass,
                now,
                now,
                shot.ShotTime,
                shot.Origin,
                shot.Direction,
                selectedProfile,
                CombatProtocol.ExpectedDelayedImpactReports(
                    session.RobotClass,
                    shot.ShotType,
                    selectedProfile),
                checked((byte)Math.Max(
                    selectedProfile.RicochetCount,
                    options.Gameplay.Tuning.MaximumUndeclaredRicochets)));
        }

        RecordShotAdmission(
            session,
            originReason == ShotRejectionReason.OriginRecoveredFromLatestPose
                ? originReason
                : ShotRejectionReason.Accepted);
        RelayShootEventToOtherPlayers(server, message.SenderConnection, session, shot);
        ApplySceneThrowableDamage(server, message.SenderConnection, session, shot);
        ApplyCocktailIgnition(server, message.SenderConnection, session, shot);
        ApplyDirectShotDamage(server, message.SenderConnection, session, shot);
        TryInterceptEliumProjectile(
            server,
            message.SenderConnection,
            session,
            shot,
            now);

        if (!string.IsNullOrEmpty(shot.UniqueId))
        {
            logger.LogInformation(
                "UDP shot {Name}: class {RobotClass}, type {ShotType}, id {ShotId}, hits {HitCount}",
                session.DisplayName,
                session.RobotClass,
                shot.ShotType,
                shot.UniqueId,
                shot.Hits.Count);
        }
    }

    private void HandleDelayedShootRicochet(NetIncomingMessage message)
    {
        if (!_sessions.TryGetValue(message.SenderConnection, out var session))
        {
            return;
        }

        var ricochet = CombatProtocol.ReadDelayedRicochet(message);
        if (session.ActiveShots.TryGetValue(ricochet.UniqueId, out var activeShot) &&
            activeShot.RemainingRicochets > 0)
        {
            session.ActiveShots[ricochet.UniqueId] = activeShot with
            {
                SegmentStartedAtServerSeconds = _gameClock.Elapsed.TotalSeconds,
                ClientShotTime = ricochet.Time,
                Origin = ricochet.Position,
                Direction = ricochet.Direction,
                RemainingRicochets = activeShot.RemainingRicochets - 1
            };
        }
    }

    private void HandleDelayedShootDamage(
        NetServer server,
        NetIncomingMessage message,
        bool hasExactImpactPosition)
    {
        if (!_sessions.TryGetValue(message.SenderConnection, out var session))
        {
            return;
        }

        var damage = hasExactImpactPosition
            ? CombatProtocol.ReadExactDelayedDamageV1(message)
            : CombatProtocol.ReadDelayedDamage(message);
        if (!session.ActiveShots.TryGetValue(damage.UniqueId, out var activeShot))
        {
            logger.LogDebug(
                "Ignored delayed impact for unknown shot {ShotId} from {Name}",
                damage.UniqueId,
                session.DisplayName);
            return;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        if (activeShot.ShotType != 13 &&
            now - activeShot.ReceivedAtServerSeconds > 30d)
        {
            session.ActiveShots.Remove(damage.UniqueId);
            logger.LogDebug(
                "Ignored expired delayed impact for shot {ShotId} from {Name}",
                damage.UniqueId,
                session.DisplayName);
            return;
        }

        if (activeShot.ShotType == 13)
        {
            logger.LogDebug(
                "Ignored client-authored impact for server-owned mine {MineId} from {Name}",
                damage.UniqueId,
                session.DisplayName);
            return;
        }

        if (!TryValidateDelayedImpact(
                activeShot,
                damage,
                now,
                out var impactSegment))
        {
            logger.LogDebug(
                "Ignored invalid delayed impact timing/trajectory for shot {ShotId} from {Name}",
                damage.UniqueId,
                session.DisplayName);
            return;
        }

        var validatedImpactPosition =
            damage.ImpactPosition ??
            ResolveDelayedImpactPosition(activeShot, impactSegment);
        if (impactSegment.HasRay &&
            (validatedImpactPosition is not { } validatedRayImpact ||
             !HasAuthoritativeLineOfSight(
                 session.LevelId,
                 activeShot.Origin,
                 validatedRayImpact)))
        {
            logger.LogDebug(
                "Ignored delayed impact through recovered map geometry for shot {ShotId} from {Name}",
                damage.UniqueId,
                session.DisplayName);
            return;
        }

        if (activeShot.RemainingImpactReports <= 1)
        {
            session.ActiveShots.Remove(damage.UniqueId);
        }
        else
        {
            session.ActiveShots[damage.UniqueId] = activeShot with
            {
                RemainingImpactReports = activeShot.RemainingImpactReports - 1
            };
        }

        BroadcastDelayedShootExplosion(
            server,
            session.RoomId,
            damage.UniqueId,
            message.SenderConnection,
            activeShot.ShotType == 14
                ? NetFlag.GRDel
                : NetFlag.DelayedShootExp);

        TryDetonateMinesAtDelayedImpact(
            server,
            session,
            activeShot,
            impactSegment,
            damage.ImpactPosition);

        if (impactSegment.HasRay &&
            damage.Targets.Count == 0 &&
            TryResolveDamage(
                activeShot.Profile,
                activeShot.ShotType,
                hasTargetRecord: true,
                isHeadshot: false,
                out var droidDamage,
                out _))
        {
            TryApplyRayDamageToCombatDroid(
                server,
                session,
                activeShot.Origin,
                activeShot.Direction,
                droidDamage);
        }

        var resolvedImpactPosition = validatedImpactPosition;
        ApplyDelayedShotDamage(
            server,
            message.SenderConnection,
            session,
            activeShot,
            damage,
            resolvedImpactPosition,
            impactSegment);
        RegisterPassiveUpgradeDelayedImpact(
            message.SenderConnection,
            session,
            activeShot,
            damage.UniqueId,
            resolvedImpactPosition);

        logger.LogDebug(
            "Accepted impact for shot {ShotId} type {ShotType} from {Name}; targets {TargetCount}",
            damage.UniqueId,
            activeShot.ShotType,
            session.DisplayName,
            damage.Targets.Count);
    }

    private static bool TryValidateDelayedImpact(
        ActiveShot shot,
        DelayedDamageMessage impact,
        double receivedAtServerSeconds,
        out DelayedImpactSegment segment)
    {
        segment = default;
        if (!float.IsFinite(impact.CollisionTime) ||
            !float.IsFinite(shot.ClientShotTime) ||
            !float.IsFinite(shot.Profile.BulletSpeed) ||
            shot.Profile.BulletSpeed < 0f ||
            !IsFiniteVector(shot.Origin) ||
            !IsFiniteVector(shot.Direction))
        {
            return false;
        }

        var serverAge = receivedAtServerSeconds - shot.SegmentStartedAtServerSeconds;
        if (!double.IsFinite(serverAge) || serverAge < 0d)
        {
            return false;
        }

        if (shot.Profile.BulletSpeed == 0f)
        {
            if (!CombatProtocol.IsValidPhysicalImpactAge(
                shot.ShotType,
                impact.CollisionTime,
                serverAge,
                DelayedImpactNetworkTimingToleranceSeconds))
            {
                return false;
            }

            return impact.ImpactPosition is not { } physicalPosition ||
                   IsExactPhysicalImpactPositionPlausible(
                       shot.Origin,
                       physicalPosition);
        }

        var elapsed = impact.CollisionTime - shot.ClientShotTime;
        if (!float.IsFinite(elapsed) ||
            elapsed < 0f ||
            Math.Abs(elapsed - serverAge) > DelayedImpactNetworkTimingToleranceSeconds)
        {
            return false;
        }

        var directionLengthSquared =
            shot.Direction.X * shot.Direction.X +
            shot.Direction.Y * shot.Direction.Y +
            shot.Direction.Z * shot.Direction.Z;
        if (!float.IsFinite(directionLengthSquared) ||
            directionLengthSquared < 0.0001f)
        {
            return false;
        }

        var segmentStart = MathF.Max(
            0f,
            (elapsed - DelayedProjectileSimulationStepSeconds) * shot.Profile.BulletSpeed);
        var segmentEnd = elapsed * shot.Profile.BulletSpeed;
        var maximumReportedTravel =
            DelayedProjectileMaximumRayDistance +
            DelayedProjectileSimulationStepSeconds * shot.Profile.BulletSpeed;
        if (!float.IsFinite(segmentStart) ||
            !float.IsFinite(segmentEnd) ||
            segmentEnd > maximumReportedTravel + 0.001f)
        {
            return false;
        }

        segment = new DelayedImpactSegment(
            HasRay: true,
            MathF.Min(segmentStart, DelayedProjectileMaximumRayDistance),
            MathF.Min(segmentEnd, DelayedProjectileMaximumRayDistance));
        return segment.EndDistance >= segment.StartDistance &&
               (impact.ImpactPosition is not { } exactPosition ||
                IsExactRayImpactPositionPlausible(
                    shot,
                    segment,
                    exactPosition));
    }

    private static bool IsExactPhysicalImpactPositionPlausible(
        WireVector3 origin,
        WireVector3 impactPosition)
    {
        if (!IsFiniteVector(origin) || !IsFiniteVector(impactPosition))
        {
            return false;
        }

        var offsetX = impactPosition.X - origin.X;
        var offsetY = impactPosition.Y - origin.Y;
        var offsetZ = impactPosition.Z - origin.Z;
        var distanceSquared =
            offsetX * offsetX +
            offsetY * offsetY +
            offsetZ * offsetZ;
        return float.IsFinite(distanceSquared) &&
               distanceSquared <=
               DelayedProjectileMaximumRayDistance *
               DelayedProjectileMaximumRayDistance;
    }

    private static bool IsExactRayImpactPositionPlausible(
        ActiveShot shot,
        DelayedImpactSegment segment,
        WireVector3 impactPosition)
    {
        if (!segment.HasRay ||
            !IsFiniteVector(impactPosition))
        {
            return false;
        }

        var direction = NormalizeDirection(shot.Direction, default);
        var directionLengthSquared =
            direction.X * direction.X +
            direction.Y * direction.Y +
            direction.Z * direction.Z;
        if (!float.IsFinite(directionLengthSquared) ||
            directionLengthSquared < 0.5f)
        {
            return false;
        }

        var offsetX = impactPosition.X - shot.Origin.X;
        var offsetY = impactPosition.Y - shot.Origin.Y;
        var offsetZ = impactPosition.Z - shot.Origin.Z;
        var along =
            offsetX * direction.X +
            offsetY * direction.Y +
            offsetZ * direction.Z;
        if (!float.IsFinite(along) ||
            along < segment.StartDistance - ExactImpactRayToleranceMeters ||
            along > segment.EndDistance + ExactImpactRayToleranceMeters)
        {
            return false;
        }

        var perpendicularX = offsetX - direction.X * along;
        var perpendicularY = offsetY - direction.Y * along;
        var perpendicularZ = offsetZ - direction.Z * along;
        var perpendicularSquared =
            perpendicularX * perpendicularX +
            perpendicularY * perpendicularY +
            perpendicularZ * perpendicularZ;
        return float.IsFinite(perpendicularSquared) &&
               perpendicularSquared <=
               ExactImpactRayToleranceMeters *
               ExactImpactRayToleranceMeters;
    }

    private static WireVector3? ResolveDelayedImpactPosition(
        ActiveShot shot,
        DelayedImpactSegment segment)
    {
        if (!segment.HasRay)
        {
            return null;
        }

        var directionLength = MathF.Sqrt(
            shot.Direction.X * shot.Direction.X +
            shot.Direction.Y * shot.Direction.Y +
            shot.Direction.Z * shot.Direction.Z);
        if (!float.IsFinite(directionLength) || directionLength < 0.0001f)
        {
            return null;
        }

        var scale = segment.EndDistance / directionLength;
        var position = new WireVector3(
            shot.Origin.X + shot.Direction.X * scale,
            shot.Origin.Y + shot.Direction.Y * scale,
            shot.Origin.Z + shot.Direction.Z * scale);
        return IsFiniteVector(position) ? position : null;
    }

}
