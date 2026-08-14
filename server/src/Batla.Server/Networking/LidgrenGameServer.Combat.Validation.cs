namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private enum HistoricalPoseResult
    {
        Unavailable,
        Valid,
        Invalid
    }

    private bool IsShotOriginPlausible(
        PlayerSession shooter,
        ShootEventMessage shot,
        out ShotRejectionReason reason)
    {
        reason = ShotRejectionReason.Accepted;
        var validation = options.Gameplay.CombatValidation;
        if (!float.IsFinite(shot.ShotTime) ||
            !IsFiniteVector(shot.Origin) ||
            !IsFiniteVector(shot.Direction))
        {
            reason = ShotRejectionReason.OriginNonFinite;
            return false;
        }

        if (!validation.Enabled)
        {
            return true;
        }

        var poseResult = TryResolveHistoricalPose(
            shooter,
            shooter,
            shot.ShotTime,
            GetSessionTime(shooter),
            out var shooterPosition);
        if (poseResult != HistoricalPoseResult.Valid)
        {
            if (shooter.PoseHistory.Count < 3)
            {
                reason = ShotRejectionReason.OriginNoPoseHistory;
                return false;
            }

            if (poseResult != HistoricalPoseResult.Invalid)
            {
                reason = ShotRejectionReason.OriginPoseUnresolved;
                return false;
            }

            var shooterOffset = shooter.MovementTickOffsetSeconds ?? 0d;
            var shotTimeErrorSeconds = double.IsFinite(shooterOffset)
                ? shot.ShotTime - (GetSessionTime(shooter) + shooterOffset)
                : double.NaN;
            if (!validation.AllowLatestPoseShotOriginFallback ||
                shot.ShotType == 13 ||
                !double.IsFinite(shotTimeErrorSeconds) ||
                Math.Abs(shotTimeErrorSeconds) >
                    validation.ShotOriginFallbackMaximumTimeErrorSeconds ||
                _gameClock.Elapsed.TotalSeconds -
                    shooter.LastAcceptedPoseAtServerSeconds >
                    validation.ShotOriginFallbackPoseFreshnessSeconds ||
                !shooter.PoseHistory.TryGetLatest(out shooterPosition))
            {
                reason = ShotRejectionReason.OriginOutsideRewindWindow;
                return false;
            }

            reason = ShotRejectionReason.OriginRecoveredFromLatestPose;
        }

        var distanceSquared = ValidationSquaredDistance(
            shooterPosition,
            shot.Origin);

        var maximumOffset = shot.ShotType == 13
            ? validation.MaximumMinePlacementOffsetMeters
            : validation.MaximumShotOriginOffsetMeters;
        if (float.IsFinite(distanceSquared) &&
            distanceSquared <= maximumOffset * maximumOffset)
        {
            return true;
        }

        reason = ShotRejectionReason.OriginTooFar;
        return false;
    }

    private bool TryValidateDirectActorHit(
        PlayerSession shooter,
        ShootHit hit,
        ShootEventMessage shot,
        WeaponDamageProfile profile,
        out bool serverConfirmedHeadshot,
        out HitRegistrationOutcome outcome,
        out float? missMarginMeters)
    {
        serverConfirmedHeadshot = false;
        outcome = HitRegistrationOutcome.Accepted;
        missMarginMeters = null;
        var victim = FindActiveVictim(shooter, hit.TargetNetworkId);
        if (victim is null)
        {
            outcome = HitRegistrationOutcome.NoVictim;
            return false;
        }

        var validation = options.Gameplay.CombatValidation;
        if (!validation.Enabled)
        {
            return true;
        }

        var poseResult = TryResolveHistoricalPose(
            victim,
            victim,
            hit.TargetSnapshotTime,
            GetSessionTime(shooter),
            out var targetPosition);
        if (poseResult == HistoricalPoseResult.Invalid ||
            (poseResult == HistoricalPoseResult.Unavailable &&
             !TryGetKnownActorPosition(victim, out targetPosition)))
        {
            outcome = poseResult == HistoricalPoseResult.Invalid
                ? HitRegistrationOutcome.PoseOutsideRewindWindow
                : HitRegistrationOutcome.PoseUnavailable;
            return false;
        }

        var pelletDirection =
            shot.RandomSeed is { } reportedSeed
                ? ClientSpreadRandom.ApplyReportedPelletSpread(
                    shot.Direction,
                    profile.Scatter,
                    reportedSeed,
                    hit.HitNumber)
                : shot.Direction;
        var unresolvedScatterFraction =
            shot.RandomSeed is null && profile.Scatter > 0f
                ? MathF.Sqrt(2f) * profile.Scatter * 0.01f
                : 0f;
        var rayOrigin = shot.Origin;
        var rayDirection = pelletDirection;
        var segments = WeaponUpgradeRules.GetHitscanRaySegments(
            shooter.RobotClass,
            shot.ShotType,
            shooter.ActiveUpgradeIds);
        DirectActorIntersection intersectionKind;
        WireVector3 impactPosition;
        float claimedCenterDistance;
        bool exactHeadHit;
        bool resolved;
        while (true)
        {
            resolved = TryResolveDirectActorIntersection(
                rayOrigin,
                rayDirection,
                targetPosition,
                victim.RobotClass,
                validation.MaximumRayDistanceMeters,
                unresolvedScatterFraction,
                validation.LagCompensationToleranceMeters,
                requiredKind: null,
                out intersectionKind,
                out impactPosition,
                out claimedCenterDistance,
                out exactHeadHit);

            if (resolved ||
                --segments < 1 ||
                !LevelSceneColliderCatalog.TryRaycast(
                    shooter.LevelId,
                    rayOrigin,
                    rayDirection,
                    WeaponUpgradeRules.HitscanLevelTraceMeters,
                    out var wall) ||
                !TryNormalize(wall.Normal, out var surfaceNormal))
            {
                break;
            }

            rayOrigin = wall.Position;
            if (!TryNormalize(
                    WeaponUpgradeRules.Reflect(rayDirection, surfaceNormal),
                    out rayDirection))
            {
                break;
            }
        }

        if (!resolved)
        {
            outcome = HitRegistrationOutcome.GeometryMiss;
            missMarginMeters = MeasureDirectActorMissMarginMeters(
                rayOrigin,
                rayDirection,
                targetPosition,
                victim.RobotClass,
                validation.LagCompensationToleranceMeters);
            return false;
        }

        serverConfirmedHeadshot = exactHeadHit;

        var hitGeometry = GetDirectActorGeometry(victim.RobotClass);

        if (validation.EnforceWeaponReach &&
            CombatProtocol.TryGetDirectReachMeters(
                shot.ShotType,
                profile,
                out var reachMeters))
        {
            var sphereRadius =
                intersectionKind == DirectActorIntersection.Head
                    ? hitGeometry.HeadRadius
                    : hitGeometry.BodyRadius;
            var surfaceDistance =
                claimedCenterDistance -
                (sphereRadius + validation.LagCompensationToleranceMeters);
            if (surfaceDistance >
                reachMeters + validation.WeaponReachToleranceMeters)
            {
                outcome = HitRegistrationOutcome.BeyondWeaponReach;
                return false;
            }
        }

        foreach (var candidate in
                 unresolvedScatterFraction > 0f
                     ? []
                     : _sessions.Values)
        {
            if (!candidate.IsInGame ||
                candidate.IsDead ||
                candidate.NetworkId == shooter.NetworkId ||
                candidate.NetworkId == victim.NetworkId ||
                !string.Equals(
                    candidate.RoomId,
                    shooter.RoomId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            var candidatePoseResult = TryResolveHistoricalPose(
                candidate,
                victim,
                hit.TargetSnapshotTime,
                GetSessionTime(shooter),
                out var candidatePosition);
            if (candidatePoseResult == HistoricalPoseResult.Unavailable)
            {
                if (candidate.PositionX is not { } candidateX ||
                    candidate.PositionY is not { } candidateY ||
                    candidate.PositionZ is not { } candidateZ)
                {
                    continue;
                }

                candidatePosition =
                    new WireVector3(candidateX, candidateY, candidateZ);
            }
            else if (candidatePoseResult == HistoricalPoseResult.Invalid)
            {
                continue;
            }

            if (TryResolveDirectActorIntersection(
                    shot.Origin,
                    pelletDirection,
                    candidatePosition,
                    candidate.RobotClass,
                    validation.MaximumRayDistanceMeters,
                    unresolvedScatterFraction,
                    validation.LagCompensationToleranceMeters,
                    requiredKind: null,
                    out _,
                    out _,
                    out var candidateCenterDistance,
                    out _) &&
                candidateCenterDistance + 0.001f < claimedCenterDistance)
            {
                outcome = HitRegistrationOutcome.OccludedByNearerActor;
                return false;
            }
        }

        var lineOfSightEndpoint = targetPosition with
        {
            Y = targetPosition.Y +
                (intersectionKind == DirectActorIntersection.Head
                    ? hitGeometry.HeadCenterOffsetY
                    : hitGeometry.BodyCenterOffsetY)
        };
        if (!HasAuthoritativeLineOfSight(
                shooter.LevelId,
                shot.Origin,
                lineOfSightEndpoint))
        {
            outcome = HitRegistrationOutcome.BlockedByScene;
            return false;
        }

        _ = impactPosition;
        return true;
    }

    private bool TryResolveReportedRadialTarget(
        PlayerSession shooter,
        int targetNetworkId,
        float targetSnapshotTime,
        WireVector3 impactPosition,
        float radius,
        out PlayerSession? victim,
        out WireVector3 targetPosition)
    {
        victim = FindActiveVictim(shooter, targetNetworkId);
        targetPosition = default;
        if (victim is null ||
            !float.IsFinite(radius) ||
            radius <= 0f)
        {
            return false;
        }

        var validation = options.Gameplay.CombatValidation;
        var poseResult = validation.Enabled
            ? TryResolveHistoricalPose(
                victim,
                victim,
                targetSnapshotTime,
                GetSessionTime(shooter),
                out targetPosition)
            : HistoricalPoseResult.Unavailable;
        if (poseResult == HistoricalPoseResult.Invalid)
        {
            return false;
        }

        if (poseResult == HistoricalPoseResult.Unavailable)
        {
            if (!TryGetKnownActorPosition(victim, out targetPosition))
            {
                return !validation.Enabled;
            }
        }

        var distanceSquared = ValidationSquaredDistance(
            targetPosition,
            impactPosition);
        if (!float.IsFinite(distanceSquared) ||
            distanceSquared > radius * radius)
        {
            return false;
        }

        var radialGeometry = GetDirectActorGeometry(victim.RobotClass);
        return HasAuthoritativeLineOfSight(
            shooter.LevelId,
            impactPosition,
            targetPosition with
            {
                Y = targetPosition.Y + radialGeometry.BodyCenterOffsetY
            });
    }

    private bool TryValidateDirectMineHit(
        PlayerSession shooter,
        string mineId,
        byte hitNumber,
        ShootEventMessage shot,
        WeaponDamageProfile profile)
    {
        if (!TryGetRoomRuntime(shooter.RoomId, out var runtime) ||
            !runtime.ActiveMines.TryGetValue(mineId, out var claimedMine))
        {
            return false;
        }

        var validation = options.Gameplay.CombatValidation;
        if (!validation.Enabled)
        {
            return true;
        }

        var direction =
            shot.RandomSeed is { } reportedSeed
                ? ClientSpreadRandom.ApplyReportedPelletSpread(
                    shot.Direction,
                    profile.Scatter,
                    reportedSeed,
                    hitNumber)
                : shot.Direction;
        if (!TryNormalize(direction, out var normalizedDirection))
        {
            return false;
        }

        var unresolvedScatterFraction =
            shot.RandomSeed is null && profile.Scatter > 0f
                ? MathF.Sqrt(2f) * profile.Scatter * 0.01f
                : 0f;
        if (!TryRaySphere(
                shot.Origin,
                normalizedDirection,
                claimedMine.Position,
                options.Gameplay.Tuning.Mines.DirectHitRadiusMeters,
                validation.MaximumRayDistanceMeters,
                unresolvedScatterFraction,
                out var impactPosition,
                out var claimedDistance))
        {
            return false;
        }

        foreach (var otherMine in
                 unresolvedScatterFraction > 0f
                     ? []
                     : runtime.ActiveMines)
        {
            if (string.Equals(
                    otherMine.Key,
                    mineId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            if (TryRaySphere(
                    shot.Origin,
                    normalizedDirection,
                    otherMine.Value.Position,
                    options.Gameplay.Tuning.Mines.DirectHitRadiusMeters,
                    validation.MaximumRayDistanceMeters,
                    unresolvedScatterFraction,
                    out _,
                    out var otherDistance) &&
                otherDistance + 0.001f < claimedDistance)
            {
                return false;
            }
        }

        foreach (var candidate in
                 unresolvedScatterFraction > 0f
                     ? []
                     : _sessions.Values)
        {
            if (!candidate.IsInGame ||
                candidate.IsDead ||
                candidate.NetworkId == shooter.NetworkId ||
                !string.Equals(
                    candidate.RoomId,
                    shooter.RoomId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            var poseResult = TryResolveHistoricalPose(
                candidate,
                shooter,
                shot.ShotTime,
                GetSessionTime(shooter),
                out var candidatePosition);
            if (poseResult == HistoricalPoseResult.Unavailable)
            {
                if (candidate.PositionX is not { } candidateX ||
                    candidate.PositionY is not { } candidateY ||
                    candidate.PositionZ is not { } candidateZ)
                {
                    continue;
                }

                candidatePosition =
                    new WireVector3(candidateX, candidateY, candidateZ);
            }
            else if (poseResult == HistoricalPoseResult.Invalid)
            {
                continue;
            }

            if (TryResolveDirectActorIntersection(
                    shot.Origin,
                    direction,
                    candidatePosition,
                    candidate.RobotClass,
                    validation.MaximumRayDistanceMeters,
                    unresolvedScatterFraction,
                    validation.LagCompensationToleranceMeters,
                    requiredKind: null,
                    out _,
                    out _,
                    out var actorDistance,
                    out _) &&
                actorDistance + 0.001f < claimedDistance)
            {
                return false;
            }
        }

        return HasAuthoritativeLineOfSight(
            shooter.LevelId,
            shot.Origin,
            impactPosition);
    }

    private bool TryValidateDelayedDirectTarget(
        PlayerSession shooter,
        ActiveShot activeShot,
        DelayedDamageTarget target,
        DelayedImpactSegment impactSegment)
    {
        var victim = FindActiveVictim(shooter, target.NetworkId);
        if (victim is null)
        {
            return false;
        }

        var validation = options.Gameplay.CombatValidation;
        if (!validation.Enabled)
        {
            return true;
        }

        var poseResult = TryResolveHistoricalPose(
            victim,
            victim,
            target.SnapshotTime,
            GetSessionTime(shooter),
            out var targetPosition);
        if (poseResult == HistoricalPoseResult.Invalid ||
            (poseResult == HistoricalPoseResult.Unavailable &&
             !TryGetKnownActorPosition(victim, out targetPosition)))
        {
            return false;
        }

        if (!impactSegment.HasRay ||
            !TryNormalize(
                activeShot.Direction,
                out var normalizedDirection))
        {
            return false;
        }

        var lagTolerance = MathF.Max(
            0f,
            options.Gameplay.CombatValidation.LagCompensationToleranceMeters);
        var delayedGeometry = GetDelayedActorGeometry(victim.RobotClass);
        var actorCenter = targetPosition with
        {
            Y = targetPosition.Y + delayedGeometry.CenterOffsetY
        };
        if (!TryIntersectSphereSegment(
                activeShot.Origin,
                normalizedDirection,
                actorCenter,
                delayedGeometry.Radius + lagTolerance,
                impactSegment.StartDistance -
                ExactImpactRayToleranceMeters,
                impactSegment.EndDistance +
                ExactImpactRayToleranceMeters,
                out var impactPosition,
                out var claimedEntryDistance))
        {
            return false;
        }

        if (target.IsHeadshot)
        {
            if (impactPosition.Y <=
                targetPosition.Y +
                delayedGeometry.HeadMinimumY)
            {
                return false;
            }
        }

        foreach (var candidate in _sessions.Values)
        {
            if (!candidate.IsInGame ||
                candidate.IsDead ||
                candidate.NetworkId == shooter.NetworkId ||
                candidate.NetworkId == victim.NetworkId ||
                !string.Equals(
                    candidate.RoomId,
                    shooter.RoomId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            var candidatePoseResult = TryResolveHistoricalPose(
                candidate,
                victim,
                target.SnapshotTime,
                GetSessionTime(shooter),
                out var candidatePosition);
            if (candidatePoseResult == HistoricalPoseResult.Unavailable)
            {
                if (candidate.PositionX is not { } candidateX ||
                    candidate.PositionY is not { } candidateY ||
                    candidate.PositionZ is not { } candidateZ)
                {
                    continue;
                }

                candidatePosition =
                    new WireVector3(candidateX, candidateY, candidateZ);
            }
            else if (candidatePoseResult == HistoricalPoseResult.Invalid)
            {
                continue;
            }

            var candidateGeometry =
                GetDelayedActorGeometry(candidate.RobotClass);
            var candidateCenter = candidatePosition with
            {
                Y = candidatePosition.Y +
                    candidateGeometry.CenterOffsetY
            };
            if (TryIntersectSphereSegment(
                    activeShot.Origin,
                    normalizedDirection,
                    candidateCenter,
                    candidateGeometry.Radius + lagTolerance,
                    impactSegment.StartDistance -
                    ExactImpactRayToleranceMeters,
                    impactSegment.EndDistance +
                    ExactImpactRayToleranceMeters,
                    out _,
                    out var candidateEntryDistance) &&
                candidateEntryDistance + 0.001f <
                claimedEntryDistance)
            {
                return false;
            }
        }

        var segmentStart = new WireVector3(
            activeShot.Origin.X +
            normalizedDirection.X * impactSegment.StartDistance,
            activeShot.Origin.Y +
            normalizedDirection.Y * impactSegment.StartDistance,
            activeShot.Origin.Z +
            normalizedDirection.Z * impactSegment.StartDistance);
        return HasAuthoritativeLineOfSight(
            shooter.LevelId,
            segmentStart,
            impactPosition);
    }

    private PlayerSession? FindActiveVictim(
        PlayerSession shooter,
        int targetNetworkId) =>
        _sessions.Values.FirstOrDefault(candidate =>
            candidate.IsInGame &&
            !candidate.IsDead &&
            candidate.NetworkId == targetNetworkId &&
            string.Equals(
                candidate.RoomId,
                shooter.RoomId,
                StringComparison.Ordinal));

    private static bool TryGetKnownActorPosition(
        PlayerSession actor,
        out WireVector3 position)
    {
        if (actor.PositionX is { } x &&
            actor.PositionY is { } y &&
            actor.PositionZ is { } z &&
            float.IsFinite(x) &&
            float.IsFinite(y) &&
            float.IsFinite(z))
        {
            position = new WireVector3(x, y, z);
            return true;
        }

        position = default;
        return false;
    }

    private bool HasAuthoritativeLineOfSight(
        int levelId,
        WireVector3 origin,
        WireVector3 target,
        float? endpointPaddingMeters = null)
    {
        var validation = options.Gameplay.CombatValidation;
        var padding = endpointPaddingMeters ??
                      validation.SceneColliderEndpointPaddingMeters;
        return !validation.Enabled ||
               ((!validation.EnforceSceneColliderLineOfSight ||
                 LevelSceneColliderCatalog.IsSegmentClear(
                     levelId,
                     origin,
                     target,
                     padding,
                     layerMask: 1,
                     hitBackfaces: false)) &&
                (!validation.EnforceRecoveredWalkMapLineOfSight ||
                 LevelCollisionCatalog.IsSegmentClear(
                     levelId,
                     origin,
                     target,
                     validation.LineOfSightSampleStepMeters,
                     padding)));
    }

    private HistoricalPoseResult TryResolveHistoricalPose(
        PlayerSession actor,
        PlayerSession timelineSource,
        float snapshotTime,
        float currentMatchTime,
        out WireVector3 position)
    {
        var validation = options.Gameplay.CombatValidation;
        if (!float.IsFinite(snapshotTime) ||
            !float.IsFinite(currentMatchTime))
        {
            position = default;
            return HistoricalPoseResult.Invalid;
        }

        var actorOffset = actor.MovementTickOffsetSeconds ?? 0d;
        var sourceOffset =
            timelineSource.MovementTickOffsetSeconds ?? 0d;
        if (!double.IsFinite(actorOffset) ||
            !double.IsFinite(sourceOffset))
        {
            position = default;
            return HistoricalPoseResult.Invalid;
        }

        var actorSnapshotTime =
            snapshotTime -
            (float)sourceOffset +
            (float)actorOffset;
        var actorCurrentTime =
            currentMatchTime +
            (float)actorOffset;
        if (!float.IsFinite(actorSnapshotTime) ||
            !float.IsFinite(actorCurrentTime))
        {
            position = default;
            return HistoricalPoseResult.Invalid;
        }

        if (actorSnapshotTime <
            actorCurrentTime - validation.MaximumRewindSeconds ||
            actorSnapshotTime >
            actorCurrentTime +
            validation.SnapshotEndpointToleranceSeconds)
        {
            position = default;
            return HistoricalPoseResult.Invalid;
        }

        if (actor.PoseHistory.Count < 3)
        {
            position = default;
            return HistoricalPoseResult.Unavailable;
        }

        return actor.PoseHistory.TryResolve(
            actorSnapshotTime,
            (float)validation.SnapshotEndpointToleranceSeconds,
            out position)
            ? HistoricalPoseResult.Valid
            : HistoricalPoseResult.Unavailable;
    }

    private static bool TryResolveDirectActorIntersection(
        WireVector3 origin,
        WireVector3 direction,
        WireVector3 actorPosition,
        byte robotClass,
        float maximumDistance,
        float unresolvedScatterFraction,
        float radiusToleranceMeters,
        DirectActorIntersection? requiredKind,
        out DirectActorIntersection kind,
        out WireVector3 impactPosition,
        out float centerDistance,
        out bool exactHeadHit)
    {
        kind = DirectActorIntersection.None;
        impactPosition = default;
        centerDistance = 0f;
        exactHeadHit = false;
        if (!TryNormalize(direction, out var normalizedDirection))
        {
            return false;
        }

        var tolerance = MathF.Max(0f, radiusToleranceMeters);
        var geometry = GetDirectActorGeometry(robotClass);
        var headCenter = actorPosition with
        {
            Y = actorPosition.Y + geometry.HeadCenterOffsetY
        };

        exactHeadHit =
            requiredKind is not DirectActorIntersection.Body &&
            TryRaySphere(
                origin,
                normalizedDirection,
                headCenter,
                geometry.HeadRadius,
                maximumDistance,
                unresolvedScatterFraction,
                out _,
                out _);
        if (requiredKind is not DirectActorIntersection.Body &&
            TryRaySphere(
                origin,
                normalizedDirection,
                headCenter,
                geometry.HeadRadius + tolerance,
                maximumDistance,
                unresolvedScatterFraction,
                out impactPosition,
                out centerDistance))
        {
            kind = DirectActorIntersection.Head;
            return true;
        }

        var bodyCenter = actorPosition with
        {
            Y = actorPosition.Y + geometry.BodyCenterOffsetY
        };
        if (requiredKind is DirectActorIntersection.Head ||
            !TryRaySphere(
                origin,
                normalizedDirection,
                bodyCenter,
                geometry.BodyRadius + tolerance,
                maximumDistance,
                unresolvedScatterFraction,
                out impactPosition,
                out centerDistance))
        {
            return false;
        }

        kind = DirectActorIntersection.Body;
        return true;
    }

    private static bool TryRaySphere(
        WireVector3 origin,
        WireVector3 normalizedDirection,
        WireVector3 center,
        float radius,
        float maximumCenterDistance,
        float unresolvedScatterFraction,
        out WireVector3 closestPoint,
        out float centerDistance)
    {
        closestPoint = default;
        var offsetX = center.X - origin.X;
        var offsetY = center.Y - origin.Y;
        var offsetZ = center.Z - origin.Z;
        var projected =
            offsetX * normalizedDirection.X +
            offsetY * normalizedDirection.Y +
            offsetZ * normalizedDirection.Z;
        var centerDistanceSquared =
            offsetX * offsetX +
            offsetY * offsetY +
            offsetZ * offsetZ;
        centerDistance = MathF.Sqrt(centerDistanceSquared);
        var effectiveRadius =
            radius +
            MathF.Max(0f, unresolvedScatterFraction) *
            centerDistance;
        var perpendicularDistanceSquared =
            centerDistanceSquared - projected * projected;
        if (!float.IsFinite(projected) ||
            projected < 0f ||
            !float.IsFinite(centerDistance) ||
            centerDistance > maximumCenterDistance ||
            !float.IsFinite(perpendicularDistanceSquared) ||
            perpendicularDistanceSquared >
            effectiveRadius * effectiveRadius)
        {
            return false;
        }

        closestPoint = new WireVector3(
            origin.X + normalizedDirection.X * projected,
            origin.Y + normalizedDirection.Y * projected,
            origin.Z + normalizedDirection.Z * projected);
        return true;
    }

    private static bool TryNormalize(
        WireVector3 value,
        out WireVector3 normalized)
    {
        var lengthSquared =
            value.X * value.X +
            value.Y * value.Y +
            value.Z * value.Z;
        if (!float.IsFinite(lengthSquared) ||
            lengthSquared < 0.0001f)
        {
            normalized = default;
            return false;
        }

        var inverseLength = 1f / MathF.Sqrt(lengthSquared);
        normalized = new WireVector3(
            value.X * inverseLength,
            value.Y * inverseLength,
            value.Z * inverseLength);
        return true;
    }

    private static bool TryIntersectSphereSegment(
        WireVector3 origin,
        WireVector3 normalizedDirection,
        WireVector3 center,
        float radius,
        float segmentStart,
        float segmentEnd,
        out WireVector3 impactPosition,
        out float entryDistance)
    {
        impactPosition = default;
        entryDistance = 0f;
        if (!float.IsFinite(segmentStart) ||
            !float.IsFinite(segmentEnd) ||
            segmentEnd < segmentStart ||
            !float.IsFinite(radius) ||
            radius <= 0f)
        {
            return false;
        }

        segmentStart = MathF.Max(0f, segmentStart);
        var toCenterX = center.X - origin.X;
        var toCenterY = center.Y - origin.Y;
        var toCenterZ = center.Z - origin.Z;
        var projected =
            toCenterX * normalizedDirection.X +
            toCenterY * normalizedDirection.Y +
            toCenterZ * normalizedDirection.Z;
        var centerDistanceSquared =
            toCenterX * toCenterX +
            toCenterY * toCenterY +
            toCenterZ * toCenterZ;
        var perpendicularDistanceSquared =
            centerDistanceSquared - projected * projected;
        var radiusSquared = radius * radius;
        if (!float.IsFinite(perpendicularDistanceSquared) ||
            perpendicularDistanceSquared > radiusSquared)
        {
            return false;
        }

        var halfChord = MathF.Sqrt(
            MathF.Max(0f, radiusSquared - perpendicularDistanceSquared));
        var firstRoot = projected - halfChord;
        var secondRoot = projected + halfChord;
        var firstValid =
            firstRoot >= segmentStart &&
            firstRoot <= segmentEnd;
        var secondValid =
            secondRoot >= segmentStart &&
            secondRoot <= segmentEnd;
        if (!firstValid && !secondValid)
        {
            return false;
        }

        entryDistance = firstValid && secondValid
            ? MathF.Min(firstRoot, secondRoot)
            : firstValid
                ? firstRoot
                : secondRoot;
        var midpoint = (segmentStart + segmentEnd) * 0.5f;
        var impactDistance = firstValid && secondValid
            ? MathF.Abs(firstRoot - midpoint) <=
              MathF.Abs(secondRoot - midpoint)
                ? firstRoot
                : secondRoot
            : firstValid
                ? firstRoot
                : secondRoot;

        impactPosition = new WireVector3(
            origin.X + normalizedDirection.X * impactDistance,
            origin.Y + normalizedDirection.Y * impactDistance,
            origin.Z + normalizedDirection.Z * impactDistance);
        return true;
    }

    private static DelayedActorGeometry GetDelayedActorGeometry(
        byte robotClass) =>
        robotClass switch
        {
            2 => new DelayedActorGeometry(
                CenterOffsetY: 0.34f,
                Radius: 1f,
                HeadMinimumY: 0.757f),
            3 => new DelayedActorGeometry(
                CenterOffsetY: 0.6f,
                Radius: 1.341f,
                HeadMinimumY: 1.12f),
            _ => new DelayedActorGeometry(
                CenterOffsetY: 0.43f,
                Radius: 1.1f,
                HeadMinimumY: 0.94f)
        };

    private static DirectActorGeometry GetDirectActorGeometry(
        byte robotClass) =>
        robotClass switch
        {
            2 => new DirectActorGeometry(
                HeadCenterOffsetY: 1f,
                HeadRadius: 0.28f,
                BodyCenterOffsetY: 0.205f,
                BodyRadius: 0.7f),
            3 => new DirectActorGeometry(
                HeadCenterOffsetY: 1.24f,
                HeadRadius: 0.6f,
                BodyCenterOffsetY: 0.42f,
                BodyRadius: 1.1f),
            _ => new DirectActorGeometry(
                HeadCenterOffsetY: 1f,
                HeadRadius: 0.32f,
                BodyCenterOffsetY: 0.205f,
                BodyRadius: 0.8f)
        };

    private static float ValidationSquaredDistance(
        WireVector3 left,
        WireVector3 right)
    {
        var deltaX = left.X - right.X;
        var deltaY = left.Y - right.Y;
        var deltaZ = left.Z - right.Z;
        return deltaX * deltaX +
               deltaY * deltaY +
               deltaZ * deltaZ;
    }

    private readonly record struct DelayedActorGeometry(
        float CenterOffsetY,
        float Radius,
        float HeadMinimumY);

    private enum DirectActorIntersection
    {
        None,
        Head,
        Body
    }

    private readonly record struct DirectActorGeometry(
        float HeadCenterOffsetY,
        float HeadRadius,
        float BodyCenterOffsetY,
        float BodyRadius);

    private readonly record struct PoseSample(
        int Tick,
        float Time,
        WireVector3 Position);

    private sealed class PoseHistoryBuffer
    {
        private readonly List<PoseSample> _samples = [];

        public int Count => _samples.Count;

        public void Clear() => _samples.Clear();

        public void Add(
            int tick,
            WireVector3 position,
            double historySeconds)
        {
            if (tick < 0 ||
                !float.IsFinite(position.X) ||
                !float.IsFinite(position.Y) ||
                !float.IsFinite(position.Z))
            {
                return;
            }

            var time = tick / 20f;
            if (_samples.Count > 0)
            {
                var last = _samples[^1];
                if (tick < last.Tick)
                {
                    return;
                }

                if (tick == last.Tick)
                {
                    _samples[^1] = new PoseSample(tick, time, position);
                    return;
                }
            }

            _samples.Add(new PoseSample(tick, time, position));
            var minimumTime = time - (float)historySeconds;
            var removeCount = 0;
            while (removeCount < _samples.Count - 2 &&
                   _samples[removeCount + 1].Time < minimumTime)
            {
                removeCount++;
            }

            if (removeCount > 0)
            {
                _samples.RemoveRange(0, removeCount);
            }
        }

        public bool TryGetLatest(out WireVector3 position)
        {
            if (_samples.Count == 0)
            {
                position = default;
                return false;
            }

            position = _samples[^1].Position;
            return true;
        }

        public bool TryResolve(
            float time,
            float endpointTolerance,
            out WireVector3 position)
        {
            position = default;
            if (_samples.Count == 0 ||
                time < _samples[0].Time - endpointTolerance ||
                time > _samples[^1].Time + endpointTolerance)
            {
                return false;
            }

            if (time <= _samples[0].Time)
            {
                position = _samples[0].Position;
                return true;
            }

            if (time >= _samples[^1].Time)
            {
                position = _samples[^1].Position;
                return true;
            }

            for (var index = 0; index < _samples.Count - 1; index++)
            {
                var before = _samples[index];
                var after = _samples[index + 1];
                if (time > after.Time)
                {
                    continue;
                }

                var interval = after.Time - before.Time;
                var interpolation = interval <= 0f
                    ? 0f
                    : Math.Clamp(
                        (time - before.Time) / interval,
                        0f,
                        1f);
                position = new WireVector3(
                    before.Position.X +
                    (after.Position.X - before.Position.X) * interpolation,
                    before.Position.Y +
                    (after.Position.Y - before.Position.Y) * interpolation,
                    before.Position.Z +
                    (after.Position.Z - before.Position.Z) * interpolation);
                return true;
            }

            return false;
        }
    }
}
