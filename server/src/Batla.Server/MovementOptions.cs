namespace Batla.Server;

public sealed class MovementOptions
{
    public bool Enabled { get; set; } = true;

    public double NormalHorizontalSpeed { get; set; } = 40d;

    public double InstantAllowance { get; set; } = 40d;

    public double HardViolationDistance { get; set; } = 120d;

    public double NormalVerticalSpeed { get; set; } = 45d;

    public double VerticalInstantAllowance { get; set; } = 20d;

    public double VerticalHardViolationDistance { get; set; } = 60d;

    public double MaxElapsed { get; set; } = 2.5d;

    public int ConsecutiveViolations { get; set; } = 3;

    public double OwnerResyncCooldown { get; set; } = 2d;

    internal void Validate()
    {
        ValidateFiniteRange(
            NormalHorizontalSpeed,
            0d,
            1_000d,
            nameof(NormalHorizontalSpeed));
        ValidateFiniteRange(
            InstantAllowance,
            0d,
            10_000d,
            nameof(InstantAllowance));
        ValidateFiniteRange(
            HardViolationDistance,
            1d,
            100_000d,
            nameof(HardViolationDistance));
        ValidateFiniteRange(
            NormalVerticalSpeed,
            0d,
            1_000d,
            nameof(NormalVerticalSpeed));
        ValidateFiniteRange(
            VerticalInstantAllowance,
            0d,
            10_000d,
            nameof(VerticalInstantAllowance));
        ValidateFiniteRange(
            VerticalHardViolationDistance,
            1d,
            100_000d,
            nameof(VerticalHardViolationDistance));
        ValidateFiniteRange(
            MaxElapsed,
            0.01d,
            60d,
            nameof(MaxElapsed));
        if (ConsecutiveViolations is < 1 or > 100)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Movement:ConsecutiveViolations " +
                "must be between 1 and 100.");
        }

        ValidateFiniteRange(
            OwnerResyncCooldown,
            0d,
            60d,
            nameof(OwnerResyncCooldown));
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
                $"BatlaServer:Gameplay:Movement:{propertyName} must be " +
                $"finite and between {minimum} and {maximum}.");
        }
    }
}
