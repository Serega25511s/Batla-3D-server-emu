using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private enum HitRegistrationOutcome
    {
        Accepted,
        NoVictim,
        PoseUnavailable,
        PoseOutsideRewindWindow,
        GeometryMiss,
        OccludedByNearerActor,
        BlockedByScene,
        DamageResolutionFailed,

        BeyondWeaponReach
    }

    private enum ShotRejectionReason
    {
        Accepted,

        OriginNonFinite,
        OriginNoPoseHistory,
        OriginPoseUnresolved,
        OriginOutsideRewindWindow,
        OriginTooFar,

        OriginRecoveredFromLatestPose,

        MissingOrReplayedId,
        OverCadence,
        UnownedOrEmptyWeapon,
        UnknownShotType,

        SceneThrowableOffLevel
    }

    private sealed class HitRegistrationCounters
    {
        private const int OutcomeCount = 9;
        private const int ShotReasonCount = 12;

        private readonly long[] _outcomes = new long[OutcomeCount];

        private readonly long[] _shotReasons = new long[ShotReasonCount];

        public long ShotTotal { get; private set; }

        public long Shots(ShotRejectionReason reason) =>
            _shotReasons[(int)reason];

        public void RecordShot(ShotRejectionReason reason)
        {
            _shotReasons[(int)reason]++;
            ShotTotal++;
        }

        public long GeometryMissSamples { get; private set; }

        public double GeometryMissMarginSum { get; private set; }

        public double GeometryMissMarginMaximum { get; private set; }

        public long GeometryMissWithinDoubleTolerance { get; private set; }

        public long Total { get; private set; }

        public long this[HitRegistrationOutcome outcome] =>
            _outcomes[(int)outcome];

        public void Record(
            HitRegistrationOutcome outcome,
            float? missMarginMeters,
            double toleranceMeters)
        {
            _outcomes[(int)outcome]++;
            Total++;
            if (missMarginMeters is not { } margin ||
                !float.IsFinite(margin) ||
                margin < 0f)
            {
                return;
            }

            GeometryMissSamples++;
            GeometryMissMarginSum += margin;
            GeometryMissMarginMaximum = Math.Max(
                GeometryMissMarginMaximum,
                margin);
            if (margin <= toleranceMeters)
            {
                GeometryMissWithinDoubleTolerance++;
            }
        }

        public void Reset()
        {
            Array.Clear(_outcomes);
            Array.Clear(_shotReasons);
            ShotTotal = 0;
            Total = 0;
            GeometryMissSamples = 0;
            GeometryMissMarginSum = 0d;
            GeometryMissMarginMaximum = 0d;
            GeometryMissWithinDoubleTolerance = 0;
        }
    }

    private void RecordShotAdmission(
        PlayerSession shooter,
        ShotRejectionReason reason)
    {
        if (!options.Gameplay.CombatValidation.HitTelemetryEnabled ||
            !TryGetRoomRuntime(shooter.RoomId, out var runtime))
        {
            return;
        }

        runtime.HitRegistration.RecordShot(reason);
    }

    private void RecordHitRegistrationOutcome(
        PlayerSession shooter,
        HitRegistrationOutcome outcome,
        float? missMarginMeters)
    {
        var validation = options.Gameplay.CombatValidation;
        if (!validation.HitTelemetryEnabled ||
            !TryGetRoomRuntime(shooter.RoomId, out var runtime))
        {
            return;
        }

        runtime.HitRegistration.Record(
            outcome,
            missMarginMeters,
            validation.LagCompensationToleranceMeters);
    }

    private static float? MeasureDirectActorMissMarginMeters(
        WireVector3 origin,
        WireVector3 direction,
        WireVector3 actorPosition,
        byte robotClass,
        double toleranceMeters)
    {
        if (!TryNormalize(direction, out var normalizedDirection))
        {
            return null;
        }

        var geometry = GetDirectActorGeometry(robotClass);
        var tolerance = (float)Math.Max(0d, toleranceMeters);
        var headMargin = MeasureSphereMissMarginMeters(
            origin,
            normalizedDirection,
            actorPosition with
            {
                Y = actorPosition.Y + geometry.HeadCenterOffsetY
            },
            geometry.HeadRadius + tolerance);
        var bodyMargin = MeasureSphereMissMarginMeters(
            origin,
            normalizedDirection,
            actorPosition with
            {
                Y = actorPosition.Y + geometry.BodyCenterOffsetY
            },
            geometry.BodyRadius + tolerance);
        return (headMargin, bodyMargin) switch
        {
            (null, null) => null,
            (null, { } body) => body,
            ({ } head, null) => head,
            ({ } head, { } body) => MathF.Min(head, body)
        };
    }

    private static float? MeasureSphereMissMarginMeters(
        WireVector3 origin,
        WireVector3 normalizedDirection,
        WireVector3 center,
        float radius)
    {
        var offsetX = center.X - origin.X;
        var offsetY = center.Y - origin.Y;
        var offsetZ = center.Z - origin.Z;
        var projected =
            offsetX * normalizedDirection.X +
            offsetY * normalizedDirection.Y +
            offsetZ * normalizedDirection.Z;
        if (!float.IsFinite(projected) || projected < 0f)
        {
            return null;
        }

        var centerDistanceSquared =
            offsetX * offsetX +
            offsetY * offsetY +
            offsetZ * offsetZ;
        var perpendicularSquared =
            centerDistanceSquared - projected * projected;
        if (!float.IsFinite(perpendicularSquared) ||
            perpendicularSquared < 0f)
        {
            return null;
        }

        var margin = MathF.Sqrt(perpendicularSquared) - radius;
        return float.IsFinite(margin) && margin >= 0f ? margin : null;
    }

    private void TickHitRegistrationTelemetry(NetServer server)
    {
        _ = server;
        var validation = options.Gameplay.CombatValidation;
        if (!validation.HitTelemetryEnabled)
        {
            return;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            if (runtime.LastHitRegistrationSummaryAtServerSeconds <= 0d)
            {
                runtime.LastHitRegistrationSummaryAtServerSeconds = now;
                continue;
            }

            if (now - runtime.LastHitRegistrationSummaryAtServerSeconds <
                validation.HitTelemetrySummaryIntervalSeconds)
            {
                continue;
            }

            runtime.LastHitRegistrationSummaryAtServerSeconds = now;
            FlushHitRegistrationSummary(runtime, "interval");
        }
    }

    private void FlushHitRegistrationSummary(
        RoomRuntime runtime,
        string reason)
    {
        var counters = runtime.HitRegistration;
        if (counters.Total == 0 && counters.ShotTotal == 0)
        {
            return;
        }

        if (counters.ShotTotal > 0)
        {
            logger.LogInformation(
                "Shot admission for room {RoomId} ({Reason}): {Total} shots, " +
                "{Accepted} accepted, {NoHistory} no pose timeline, " +
                "{WindowMiss} shot-time outside rewind window, " +
                "{Unresolved} pose gap, {TooFar} origin too far, " +
                "{NonFinite} non-finite, {Recovered} recovered from newest " +
                "pose, {Replay} missing/replayed id, {Cadence} over cadence, " +
                "{Ammo} unowned or empty weapon, {Unknown} unknown type",
                runtime.RoomId,
                reason,
                counters.ShotTotal,
                counters.Shots(ShotRejectionReason.Accepted),
                counters.Shots(ShotRejectionReason.OriginNoPoseHistory),
                counters.Shots(ShotRejectionReason.OriginOutsideRewindWindow),
                counters.Shots(ShotRejectionReason.OriginPoseUnresolved),
                counters.Shots(ShotRejectionReason.OriginTooFar),
                counters.Shots(ShotRejectionReason.OriginNonFinite),
                counters.Shots(
                    ShotRejectionReason.OriginRecoveredFromLatestPose),
                counters.Shots(ShotRejectionReason.MissingOrReplayedId),
                counters.Shots(ShotRejectionReason.OverCadence),
                counters.Shots(ShotRejectionReason.UnownedOrEmptyWeapon),
                counters.Shots(ShotRejectionReason.UnknownShotType));
        }

        if (counters.Total == 0)
        {
            counters.Reset();
            return;
        }

        var averageMargin = counters.GeometryMissSamples > 0
            ? counters.GeometryMissMarginSum / counters.GeometryMissSamples
            : 0d;
        logger.LogInformation(
            "Hit registration for room {RoomId} ({Reason}): {Total} claims, " +
            "{Accepted} accepted, {GeometryMiss} geometry misses " +
            "(avg {AverageMargin:F3} m, max {MaximumMargin:F3} m beyond the " +
            "{Tolerance:F2} m envelope, {WithinDouble} within one more " +
            "tolerance), {PoseUnavailable} no pose, {PoseWindow} outside " +
            "rewind window, {Occluded} behind an actor, {Scene} blocked by " +
            "scene, {NoVictim} no victim, {DamageFailed} damage unresolved, " +
            "{BeyondReach} beyond weapon reach",
            runtime.RoomId,
            reason,
            counters.Total,
            counters[HitRegistrationOutcome.Accepted],
            counters[HitRegistrationOutcome.GeometryMiss],
            averageMargin,
            counters.GeometryMissMarginMaximum,
            options.Gameplay.CombatValidation.LagCompensationToleranceMeters,
            counters.GeometryMissWithinDoubleTolerance,
            counters[HitRegistrationOutcome.PoseUnavailable],
            counters[HitRegistrationOutcome.PoseOutsideRewindWindow],
            counters[HitRegistrationOutcome.OccludedByNearerActor],
            counters[HitRegistrationOutcome.BlockedByScene],
            counters[HitRegistrationOutcome.NoVictim],
            counters[HitRegistrationOutcome.DamageResolutionFailed],
            counters[HitRegistrationOutcome.BeyondWeaponReach]);
        counters.Reset();
    }
}
