namespace Batla.Server;

public sealed class PassiveUpgradeOptions
{
    public bool Enabled { get; set; } = true;

    public ChainLightningUpgradeOptions Polarizer { get; set; } = new();

    public FireArrowsUpgradeOptions FireArrows { get; set; } = new();

    public GasCloudUpgradeOptions Sprayer { get; set; } = new();

    public ExplosiveTracersUpgradeOptions Tracers { get; set; } = new();

    public MagnetPullUpgradeOptions AmplifiedMagnet { get; set; } = new();

    public InstabilityGeneratorUpgradeOptions InstabilityGenerator { get; set; } = new();

    internal void Validate()
    {
        if (Polarizer is null ||
            FireArrows is null ||
            Sprayer is null ||
            Tracers is null ||
            AmplifiedMagnet is null ||
            InstabilityGenerator is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:PassiveUpgrades requires all six upgrade policies.");
        }

        Polarizer.Validate();
        FireArrows.Validate();
        Sprayer.Validate();
        Tracers.Validate();
        AmplifiedMagnet.Validate();
        InstabilityGenerator.Validate();
    }
}

public sealed class ChainLightningUpgradeOptions
{
    public float RadiusMeters { get; set; } = 6f;

    public double DamageMultiplier { get; set; } = 0.5d;

    public int MaximumAdditionalTargets { get; set; } = 2;

    internal void Validate()
    {
        ValidateRadius(RadiusMeters, "Polarizer:RadiusMeters");
        ValidateMultiplier(DamageMultiplier, "Polarizer:DamageMultiplier");
        ValidateTargetCount(
            MaximumAdditionalTargets,
            "Polarizer:MaximumAdditionalTargets");
    }

    internal static void ValidateRadius(float value, string name)
    {
        if (!float.IsFinite(value) || value is <= 0f or > 100f)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:PassiveUpgrades:{name} must be greater than zero and at most 100.");
        }
    }

    internal static void ValidateMultiplier(double value, string name)
    {
        if (!double.IsFinite(value) || value is <= 0d or > 10d)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:PassiveUpgrades:{name} must be greater than zero and at most 10.");
        }
    }

    internal static void ValidateTargetCount(int value, string name)
    {
        if (value is < 1 or > 32)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:PassiveUpgrades:{name} must be between 1 and 32.");
        }
    }
}

public sealed class FireArrowsUpgradeOptions
{
    public double DurationSeconds { get; set; } = 4d;

    public double TickIntervalSeconds { get; set; } = 1d;

    public short DamagePerTick { get; set; } = 5;

    public byte ArmorPenetrationPercent { get; set; } = 65;

    internal void Validate()
    {
        PassiveUpgradeValidation.ValidateDuration(
            DurationSeconds,
            "FireArrows:DurationSeconds");
        PassiveUpgradeValidation.ValidateInterval(
            TickIntervalSeconds,
            "FireArrows:TickIntervalSeconds");
        PassiveUpgradeValidation.ValidateDamage(
            DamagePerTick,
            "FireArrows:DamagePerTick");
        PassiveUpgradeValidation.ValidatePenetration(
            ArmorPenetrationPercent,
            "FireArrows:ArmorPenetrationPercent");
    }
}

public sealed class GasCloudUpgradeOptions
{
    public float RadiusMeters { get; set; } = 4f;

    public double DurationSeconds { get; set; } = 6d;

    public double TickIntervalSeconds { get; set; } = 1d;

    public short DamagePerTick { get; set; } = 4;

    public byte ArmorPenetrationPercent { get; set; } = 34;

    public int MaximumTargetsPerTick { get; set; } = 8;

    internal void Validate()
    {
        ChainLightningUpgradeOptions.ValidateRadius(
            RadiusMeters,
            "Sprayer:RadiusMeters");
        PassiveUpgradeValidation.ValidateDuration(
            DurationSeconds,
            "Sprayer:DurationSeconds");
        PassiveUpgradeValidation.ValidateInterval(
            TickIntervalSeconds,
            "Sprayer:TickIntervalSeconds");
        PassiveUpgradeValidation.ValidateDamage(
            DamagePerTick,
            "Sprayer:DamagePerTick");
        PassiveUpgradeValidation.ValidatePenetration(
            ArmorPenetrationPercent,
            "Sprayer:ArmorPenetrationPercent");
        ChainLightningUpgradeOptions.ValidateTargetCount(
            MaximumTargetsPerTick,
            "Sprayer:MaximumTargetsPerTick");
    }
}

public sealed class ExplosiveTracersUpgradeOptions
{
    public float RadiusMeters { get; set; } = 3f;

    public double DamageMultiplier { get; set; } = 0.35d;

    public int MaximumAdditionalTargets { get; set; } = 4;

    internal void Validate()
    {
        ChainLightningUpgradeOptions.ValidateRadius(
            RadiusMeters,
            "Tracers:RadiusMeters");
        ChainLightningUpgradeOptions.ValidateMultiplier(
            DamageMultiplier,
            "Tracers:DamageMultiplier");
        ChainLightningUpgradeOptions.ValidateTargetCount(
            MaximumAdditionalTargets,
            "Tracers:MaximumAdditionalTargets");
    }
}

public sealed class MagnetPullUpgradeOptions
{
    public float PullDistanceMeters { get; set; } = 2f;

    public float MinimumSeparationMeters { get; set; } = 2.5f;

    public double TargetCooldownSeconds { get; set; } = 0.2d;

    internal void Validate()
    {
        ChainLightningUpgradeOptions.ValidateRadius(
            PullDistanceMeters,
            "AmplifiedMagnet:PullDistanceMeters");
        if (!float.IsFinite(MinimumSeparationMeters) ||
            MinimumSeparationMeters is < 0f or > 100f)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:PassiveUpgrades:AmplifiedMagnet:" +
                "MinimumSeparationMeters must be between zero and 100.");
        }

        PassiveUpgradeValidation.ValidateInterval(
            TargetCooldownSeconds,
            "AmplifiedMagnet:TargetCooldownSeconds");
    }
}

public sealed class InstabilityGeneratorUpgradeOptions
{
    public float RadiusMeters { get; set; } = 6f;

    public double TickIntervalSeconds { get; set; } = 0.5d;

    public short DamagePerTick { get; set; } = 5;

    public byte ArmorPenetrationPercent { get; set; } = 65;

    public int MaximumTargetsPerTick { get; set; } = 8;

    internal void Validate()
    {
        ChainLightningUpgradeOptions.ValidateRadius(
            RadiusMeters,
            "InstabilityGenerator:RadiusMeters");
        PassiveUpgradeValidation.ValidateInterval(
            TickIntervalSeconds,
            "InstabilityGenerator:TickIntervalSeconds");
        PassiveUpgradeValidation.ValidateDamage(
            DamagePerTick,
            "InstabilityGenerator:DamagePerTick");
        PassiveUpgradeValidation.ValidatePenetration(
            ArmorPenetrationPercent,
            "InstabilityGenerator:ArmorPenetrationPercent");
        ChainLightningUpgradeOptions.ValidateTargetCount(
            MaximumTargetsPerTick,
            "InstabilityGenerator:MaximumTargetsPerTick");
    }
}

internal static class PassiveUpgradeValidation
{
    public static void ValidateDuration(double value, string name)
    {
        if (!double.IsFinite(value) || value is <= 0d or > 300d)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:PassiveUpgrades:{name} must be greater than zero and at most 300.");
        }
    }

    public static void ValidateInterval(double value, string name)
    {
        if (!double.IsFinite(value) || value is < 0.05d or > 60d)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:PassiveUpgrades:{name} must be between 0.05 and 60.");
        }
    }

    public static void ValidateDamage(short value, string name)
    {
        if (value <= 0)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:PassiveUpgrades:{name} must be greater than zero.");
        }
    }

    public static void ValidatePenetration(byte value, string name)
    {
        if (value > 100)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:PassiveUpgrades:{name} must be between zero and 100.");
        }
    }
}
