namespace Batla.Server;

public sealed class GameplayTuningOptions
{
    public MineTuningOptions Mines { get; set; } = new();

    public ScoutShieldTuningOptions ScoutShield { get; set; } = new();

    public CombatDroidTuningOptions CombatDroids { get; set; } = new();

    public WeaponDropTuningOptions WeaponDrops { get; set; } = new();

    public double UsersStatsBroadcastIntervalSeconds { get; set; } = 1d;

    public SceneThrowableTuningOptions SceneThrowables { get; set; } = new();

    public CocktailTuningOptions Cocktail { get; set; } = new();

    public int MaximumUndeclaredRicochets { get; set; } = 2;

    public int DodgeDamageReductionPercent { get; set; } = 40;

    public int TargetTicksPerSecond { get; set; } = 128;

    public bool LoopTelemetryEnabled { get; set; } = true;

    public double LoopTelemetryIntervalSeconds { get; set; } = 60d;

    internal void Validate()
    {
        if (TargetTicksPerSecond is < 20 or > 1000)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:TargetTicksPerSecond " +
                "must be between 20 and 1000.");
        }

        if (MaximumUndeclaredRicochets is < 0 or > 16)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:MaximumUndeclaredRicochets " +
                "must be between 0 and 16.");
        }

        if (DodgeDamageReductionPercent is < 0 or > 100)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:DodgeDamageReductionPercent " +
                "must be between 0 and 100.");
        }

        if (!double.IsFinite(LoopTelemetryIntervalSeconds) ||
            LoopTelemetryIntervalSeconds is < 1d or > 3600d)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:LoopTelemetryIntervalSeconds " +
                "must be between 1 and 3600.");
        }

        if (Mines is null ||
            ScoutShield is null ||
            CombatDroids is null ||
            WeaponDrops is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning requires Mines, ScoutShield, " +
                "CombatDroids, and WeaponDrops.");
        }

        Mines.Validate();
        ScoutShield.Validate();
        CombatDroids.Validate();
        WeaponDrops.Validate();
    }
}

public sealed class WeaponDropTuningOptions
{
    public double TimeToLiveSeconds { get; set; } = 60d;

    public int MaximumPerRoom { get; set; } = 16;

    internal void Validate()
    {
        GameplayTuningValidation.ValidatePositiveDouble(
            TimeToLiveSeconds,
            3_600d,
            "WeaponDrops:TimeToLiveSeconds");
        if (MaximumPerRoom is < 1 or > 1_000)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:WeaponDrops:" +
                "MaximumPerRoom must be between 1 and 1000.");
        }
    }
}

public sealed class MineTuningOptions
{
    public double TriggerSweepIntervalSeconds { get; set; } = 0.025d;

    public float TankTriggerRadiusMeters { get; set; } = 3f;

    public float TripBeamLengthMeters { get; set; } = 10f;

    public float TripBeamActorRadiusMeters { get; set; } = 1f;

    public float ScoutPelletActorRadiusMeters { get; set; } = 1f;

    public float ScoutPelletMaximumDistanceMeters { get; set; } = 300f;

    public float DirectHitRadiusMeters { get; set; } = 0.75f;

    public double TriggerPoseFreshnessSeconds { get; set; } = 1.5d;

    public bool OwnerTriggers { get; set; }

    public bool AlliesTrigger { get; set; }

    public bool OwnerTakesDamage { get; set; } = true;

    public bool AlliesTakeDamage { get; set; } = true;

    internal void Validate()
    {
        GameplayTuningValidation.ValidatePositiveDouble(
            TriggerSweepIntervalSeconds,
            60d,
            "Mines:TriggerSweepIntervalSeconds");
        GameplayTuningValidation.ValidatePositiveDouble(
            TriggerPoseFreshnessSeconds,
            10d,
            "Mines:TriggerPoseFreshnessSeconds");
        GameplayTuningValidation.ValidatePositiveFloat(
            TankTriggerRadiusMeters,
            100f,
            "Mines:TankTriggerRadiusMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            TripBeamLengthMeters,
            100f,
            "Mines:TripBeamLengthMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            TripBeamActorRadiusMeters,
            10f,
            "Mines:TripBeamActorRadiusMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            ScoutPelletActorRadiusMeters,
            10f,
            "Mines:ScoutPelletActorRadiusMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            ScoutPelletMaximumDistanceMeters,
            1_000f,
            "Mines:ScoutPelletMaximumDistanceMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            DirectHitRadiusMeters,
            10f,
            "Mines:DirectHitRadiusMeters");
    }
}

public sealed class ScoutShieldTuningOptions
{
    public float MinimumFacingDot { get; set; }

    public int DamageAbsorbedPerEnergy { get; set; } = 1;

    public double RecoveryDelaySeconds { get; set; } = 2d;

    public double RecoveryTickIntervalSeconds { get; set; } = 0.2d;

    public short RecoveryAmountPerTick { get; set; } = 1;

    internal void Validate()
    {
        if (!float.IsFinite(MinimumFacingDot) ||
            MinimumFacingDot is < -1f or >= 1f)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:ScoutShield:" +
                "MinimumFacingDot must be finite and between -1 (inclusive) and 1 (exclusive).");
        }

        if (DamageAbsorbedPerEnergy is < 1 or > 10_000)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:ScoutShield:" +
                "DamageAbsorbedPerEnergy must be between 1 and 10000.");
        }

        GameplayTuningValidation.ValidateNonNegativeDouble(
            RecoveryDelaySeconds,
            300d,
            "ScoutShield:RecoveryDelaySeconds");
        GameplayTuningValidation.ValidatePositiveDouble(
            RecoveryTickIntervalSeconds,
            60d,
            "ScoutShield:RecoveryTickIntervalSeconds");
        if (RecoveryAmountPerTick < 1)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:ScoutShield:" +
                "RecoveryAmountPerTick must be greater than zero.");
        }
    }
}

public sealed class CombatDroidTuningOptions
{
    public int MaximumHealth { get; set; } = 100;

    public double StateTickIntervalSeconds { get; set; } = 0.05d;

    public double InitialShotDelaySeconds { get; set; } = 0.75d;

    public float FollowRightOffsetMeters { get; set; } = 1.4f;

    public float FollowHeightMeters { get; set; } = 1.2f;

    public float TargetAimHeightMeters { get; set; } = 1f;

    public float GunnerTargetRangeMeters { get; set; } = 45f;

    public float RocketTargetRangeMeters { get; set; } = 55f;

    public float TargetActorRadiusMeters { get; set; } = 1f;

    public double TargetPoseFreshnessSeconds { get; set; } = 1.5d;

    public float HitSphereRadiusMeters { get; set; } = 0.4f;

    public float IncomingRayMaximumDistanceMeters { get; set; } = 300f;

    public short RepairMaximumHealth { get; set; } = 100;

    public short RepairMaximumArmor { get; set; } = 100;

    internal void Validate()
    {
        if (MaximumHealth is < 1 or > 1_000_000)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:CombatDroids:" +
                "MaximumHealth must be between 1 and 1000000.");
        }

        GameplayTuningValidation.ValidatePositiveDouble(
            StateTickIntervalSeconds,
            60d,
            "CombatDroids:StateTickIntervalSeconds");
        GameplayTuningValidation.ValidateNonNegativeDouble(
            InitialShotDelaySeconds,
            60d,
            "CombatDroids:InitialShotDelaySeconds");
        GameplayTuningValidation.ValidateFiniteFloat(
            FollowRightOffsetMeters,
            100f,
            "CombatDroids:FollowRightOffsetMeters");
        GameplayTuningValidation.ValidateFiniteFloat(
            FollowHeightMeters,
            100f,
            "CombatDroids:FollowHeightMeters");
        GameplayTuningValidation.ValidatePositiveDouble(
            TargetPoseFreshnessSeconds,
            10d,
            "CombatDroids:TargetPoseFreshnessSeconds");
        GameplayTuningValidation.ValidateFiniteFloat(
            TargetAimHeightMeters,
            100f,
            "CombatDroids:TargetAimHeightMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            GunnerTargetRangeMeters,
            1_000f,
            "CombatDroids:GunnerTargetRangeMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            RocketTargetRangeMeters,
            1_000f,
            "CombatDroids:RocketTargetRangeMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            TargetActorRadiusMeters,
            10f,
            "CombatDroids:TargetActorRadiusMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            HitSphereRadiusMeters,
            10f,
            "CombatDroids:HitSphereRadiusMeters");
        GameplayTuningValidation.ValidatePositiveFloat(
            IncomingRayMaximumDistanceMeters,
            10_000f,
            "CombatDroids:IncomingRayMaximumDistanceMeters");

        if (RepairMaximumHealth < 1 || RepairMaximumArmor < 1)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning:CombatDroids:" +
                "RepairMaximumHealth and RepairMaximumArmor must be greater than zero.");
        }
    }
}

internal static class GameplayTuningValidation
{
    public static void ValidatePositiveFloat(
        float value,
        float maximum,
        string name)
    {
        if (!float.IsFinite(value) || value <= 0f || value > maximum)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:Tuning:{name} must be greater than zero and at most {maximum}.");
        }
    }

    public static void ValidateFiniteFloat(
        float value,
        float maximumAbsoluteValue,
        string name)
    {
        if (!float.IsFinite(value) || MathF.Abs(value) > maximumAbsoluteValue)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:Tuning:{name} must be finite and between " +
                $"{-maximumAbsoluteValue} and {maximumAbsoluteValue}.");
        }
    }

    public static void ValidatePositiveDouble(
        double value,
        double maximum,
        string name)
    {
        if (!double.IsFinite(value) || value <= 0d || value > maximum)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:Tuning:{name} must be greater than zero and at most {maximum}.");
        }
    }

    public static void ValidateNonNegativeDouble(
        double value,
        double maximum,
        string name)
    {
        if (!double.IsFinite(value) || value < 0d || value > maximum)
        {
            throw new InvalidOperationException(
                $"BatlaServer:Gameplay:Tuning:{name} must be between zero and {maximum}.");
        }
    }
}

public sealed class SceneThrowableTuningOptions
{
    public bool Enabled { get; set; } = true;

    public short DamagePerHit { get; set; } = 55;

    public double RestingLingerSeconds { get; set; } = 0.5d;
}

public sealed class CocktailTuningOptions
{
    public bool Enabled { get; set; } = true;

    public float IgnitionRadiusMeters { get; set; } = 1.5f;

    public double DurationSeconds { get; set; } = 4d;

    public double TickIntervalSeconds { get; set; } = 1d;

    public short DamagePerTick { get; set; } = 5;

    public byte ArmorPenetrationPercent { get; set; } = 65;

    public int MaximumTargets { get; set; } = 8;
}
