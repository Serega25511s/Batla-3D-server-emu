namespace Batla.Server;

public sealed class KothOptions
{
    public double ActivationDelaySeconds { get; set; } = 5d;

    public float CaptureRadius { get; set; } = 8f;

    public float VerticalTolerance { get; set; } = 4f;

    public double PoseFreshnessSeconds { get; set; } = 1.5d;

    public double CaptureSeconds { get; set; } = 5d;

    public double ExtraPlayerCaptureMultiplier { get; set; } = 0.5d;

    public double MaximumCaptureMultiplier { get; set; } = 2d;

    public double EmptyDecayDelaySeconds { get; set; } = 2d;

    public double EmptyDecayMultiplier { get; set; } = 0.5d;

    public double TickIntervalSeconds { get; set; } = 0.05d;

    public double StateBroadcastIntervalSeconds { get; set; } = 0.2d;

    public double ScoreIntervalSeconds { get; set; } = 1d;

    public short ScoreLimit { get; set; } = 100;

    public float ControlValue { get; set; } = 1.01f;

    internal void Validate()
    {
        ValidateFiniteRange(
            ActivationDelaySeconds,
            0d,
            60d,
            nameof(ActivationDelaySeconds));
        ValidateFiniteRange(
            CaptureRadius,
            0.5f,
            100f,
            nameof(CaptureRadius));
        ValidateFiniteRange(
            VerticalTolerance,
            0.5f,
            100f,
            nameof(VerticalTolerance));
        ValidateFiniteRange(
            PoseFreshnessSeconds,
            0.1d,
            10d,
            nameof(PoseFreshnessSeconds));
        ValidateFiniteRange(
            CaptureSeconds,
            0.25d,
            120d,
            nameof(CaptureSeconds));
        ValidateFiniteRange(
            ExtraPlayerCaptureMultiplier,
            0d,
            5d,
            nameof(ExtraPlayerCaptureMultiplier));
        ValidateFiniteRange(
            MaximumCaptureMultiplier,
            1d,
            10d,
            nameof(MaximumCaptureMultiplier));
        ValidateFiniteRange(
            EmptyDecayDelaySeconds,
            0d,
            120d,
            nameof(EmptyDecayDelaySeconds));
        ValidateFiniteRange(
            EmptyDecayMultiplier,
            0d,
            10d,
            nameof(EmptyDecayMultiplier));
        ValidateFiniteRange(
            TickIntervalSeconds,
            0.01d,
            1d,
            nameof(TickIntervalSeconds));
        ValidateFiniteRange(
            StateBroadcastIntervalSeconds,
            0.05d,
            5d,
            nameof(StateBroadcastIntervalSeconds));
        ValidateFiniteRange(
            ScoreIntervalSeconds,
            0.1d,
            60d,
            nameof(ScoreIntervalSeconds));
        ValidateFiniteRange(
            ControlValue,
            1.0001f,
            2f,
            nameof(ControlValue));

        if (ScoreLimit is < 1)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Koth:ScoreLimit must be greater than zero.");
        }
    }

    private static void ValidateFiniteRange(
        double value,
        double minimum,
        double maximum,
        string propertyName)
    {
        if (!double.IsFinite(value) || value < minimum || value > maximum)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:Koth:{propertyName} must be between " +
                $"{minimum} and {maximum}.");
        }
    }

    private static void ValidateFiniteRange(
        float value,
        float minimum,
        float maximum,
        string propertyName)
    {
        if (!float.IsFinite(value) || value < minimum || value > maximum)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:Koth:{propertyName} must be between " +
                $"{minimum} and {maximum}.");
        }
    }
}
