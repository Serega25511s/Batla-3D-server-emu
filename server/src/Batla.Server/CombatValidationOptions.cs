namespace Batla.Server;

public sealed class CombatValidationOptions
{
    public bool Enabled { get; set; } = true;

    public double PoseHistorySeconds { get; set; } = 2d;

    public double MaximumRewindSeconds { get; set; } = 1.5d;

    public double SnapshotEndpointToleranceSeconds { get; set; } = 0.15d;

    public double MaximumSnapshotAgeSeconds { get; set; } = 2d;

    public double MaximumSnapshotFutureLeadSeconds { get; set; } = 0.5d;

    public float MaximumRayDistanceMeters { get; set; } = 300f;

    public float MaximumShotOriginOffsetMeters { get; set; } = 6f;

    public float MaximumMinePlacementOffsetMeters { get; set; } = 12f;

    public bool EnforceWeaponReach { get; set; } = true;

    public float WeaponReachToleranceMeters { get; set; } = 0.5f;

    public float LagCompensationToleranceMeters { get; set; } = 0.1f;

    public bool AllowLatestPoseShotOriginFallback { get; set; } = true;

    public double ShotOriginFallbackPoseFreshnessSeconds { get; set; } = 0.3d;

    public double ShotOriginFallbackMaximumTimeErrorSeconds { get; set; } = 3d;

    public bool EnforceSceneColliderLineOfSight { get; set; } = true;

    public bool EnforceSceneColliderMovement { get; set; } = true;

    public float SceneColliderEndpointPaddingMeters { get; set; } = 0.08f;

    public bool EnforceRecoveredWalkMapLineOfSight { get; set; }

    public bool EnforceRecoveredWalkMapMovement { get; set; }

    public float LineOfSightSampleStepMeters { get; set; } = 0.5f;

    public double ClockReanchorErrorThresholdSeconds { get; set; } = 1d;

    public double ClockReanchorFutureErrorThresholdSeconds { get; set; } = 0.1d;

    public int ClockPauseReanchorConsecutivePoses { get; set; } = 10;

    public bool HitTelemetryEnabled { get; set; } = true;

    public double HitTelemetrySummaryIntervalSeconds { get; set; } = 60d;

    public double ClockPauseReanchorMaximumStepSeconds { get; set; } = 0.15d;

    internal void Validate()
    {
        ValidateFiniteRange(
            PoseHistorySeconds,
            0.25d,
            10d,
            nameof(PoseHistorySeconds));
        ValidateFiniteRange(
            MaximumRewindSeconds,
            0.05d,
            PoseHistorySeconds,
            nameof(MaximumRewindSeconds));
        ValidateFiniteRange(
            SnapshotEndpointToleranceSeconds,
            0d,
            1d,
            nameof(SnapshotEndpointToleranceSeconds));
        ValidateFiniteRange(
            MaximumSnapshotAgeSeconds,
            0.1d,
            10d,
            nameof(MaximumSnapshotAgeSeconds));
        ValidateFiniteRange(
            MaximumSnapshotFutureLeadSeconds,
            0d,
            2d,
            nameof(MaximumSnapshotFutureLeadSeconds));
        ValidateFiniteRange(
            MaximumRayDistanceMeters,
            1f,
            2_000f,
            nameof(MaximumRayDistanceMeters));
        ValidateFiniteRange(
            MaximumShotOriginOffsetMeters,
            0.5f,
            100f,
            nameof(MaximumShotOriginOffsetMeters));
        ValidateFiniteRange(
            MaximumMinePlacementOffsetMeters,
            0.5f,
            100f,
            nameof(MaximumMinePlacementOffsetMeters));
        ValidateFiniteRange(
            ShotOriginFallbackPoseFreshnessSeconds,
            0d,
            MaximumSnapshotAgeSeconds,
            nameof(ShotOriginFallbackPoseFreshnessSeconds));
        ValidateFiniteRange(
            ShotOriginFallbackMaximumTimeErrorSeconds,
            0d,
            30d,
            nameof(ShotOriginFallbackMaximumTimeErrorSeconds));
        ValidateFiniteRange(
            WeaponReachToleranceMeters,
            0f,
            25f,
            nameof(WeaponReachToleranceMeters));
        ValidateFiniteRange(
            LagCompensationToleranceMeters,
            0f,
            2f,
            nameof(LagCompensationToleranceMeters));
        ValidateFiniteRange(
            SceneColliderEndpointPaddingMeters,
            0f,
            1f,
            nameof(SceneColliderEndpointPaddingMeters));
        ValidateFiniteRange(
            LineOfSightSampleStepMeters,
            0.1f,
            2f,
            nameof(LineOfSightSampleStepMeters));
        ValidateFiniteRange(
            ClockReanchorErrorThresholdSeconds,
            0.1d,
            10d,
            nameof(ClockReanchorErrorThresholdSeconds));
        if (ClockPauseReanchorConsecutivePoses is < 0 or > 200)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:CombatValidation:" +
                $"{nameof(ClockPauseReanchorConsecutivePoses)} must be " +
                "between 0 and 200.");
        }

        ValidateFiniteRange(
            HitTelemetrySummaryIntervalSeconds,
            5d,
            3_600d,
            nameof(HitTelemetrySummaryIntervalSeconds));
        ValidateFiniteRange(
            ClockPauseReanchorMaximumStepSeconds,
            0.01d,
            1d,
            nameof(ClockPauseReanchorMaximumStepSeconds));
        ValidateFiniteRange(
            ClockReanchorFutureErrorThresholdSeconds,
            0.01d,
            SnapshotEndpointToleranceSeconds,
            nameof(ClockReanchorFutureErrorThresholdSeconds));
    }

    private static void ValidateFiniteRange(
        double value,
        double minimum,
        double maximum,
        string propertyName)
    {
        if (!double.IsFinite(value) ||
            value < minimum ||
            value > maximum)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:CombatValidation:{propertyName} must " +
                $"be finite and between {minimum} and {maximum}.");
        }
    }
}
