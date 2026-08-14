namespace Batla.Server;

public sealed class CombatEffectsOptions
{
    public ClusterDamageOptions ClusterDamage { get; set; } = new();

    internal void Validate()
    {
        if (ClusterDamage is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:CombatEffects:ClusterDamage configuration is required.");
        }

        ClusterDamage.Validate();
    }
}

public sealed class ClusterDamageOptions
{
    public bool Enabled { get; set; } = true;

    public float RadiusMeters { get; set; } = 12f;

    public short MaximumDamage { get; set; } = 80;

    public short MinimumDamage { get; set; } = 25;

    public byte ArmorPenetrationPercent { get; set; } = 34;

    public bool AffectsAllies { get; set; }

    internal void Validate()
    {
        if (!float.IsFinite(RadiusMeters) ||
            RadiusMeters is < 0.5f or > 100f)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:CombatEffects:ClusterDamage:" +
                "RadiusMeters must be between 0.5 and 100.");
        }

        if (MinimumDamage is < 1 or > 10_000)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:CombatEffects:ClusterDamage:" +
                "MinimumDamage must be between 1 and 10000.");
        }

        if (MaximumDamage is < 1 or > 10_000 ||
            MaximumDamage < MinimumDamage)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:CombatEffects:ClusterDamage:" +
                "MaximumDamage must be between MinimumDamage and 10000.");
        }

        if (ArmorPenetrationPercent > 100)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:CombatEffects:ClusterDamage:" +
                "ArmorPenetrationPercent must be between 0 and 100.");
        }
    }
}
