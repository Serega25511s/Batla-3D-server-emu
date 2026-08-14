namespace Batla.Server.Models;

public enum PremiumSlot
{
    DoubleExperience = 1,
    AttackPercent = 2,
    DefencePercent = 3,
    MaximumHealth = 4,
    HealthRegeneration = 5,
    MaximumArmor = 6,
    ArmorRegeneration = 7,
    ArmorOnSpawn = 8,
    CriticalPercent = 9,
    DodgePercent = 10,
    AmmoPercent = 11,

    InstantRespawn = 12,

    AirControl = 13,

    SpeedPercent = 14
}

public sealed class PremiumEffects
{
    public static PremiumEffects None { get; } = new([]);

    private readonly HashSet<int> _active;

    public PremiumEffects(IEnumerable<int> activeSlots)
    {
        ArgumentNullException.ThrowIfNull(activeSlots);
        _active = [.. activeSlots];
    }

    public bool Has(PremiumSlot slot) => _active.Contains((int)slot);

    public bool Any => _active.Count > 0;

    public double ExperienceMultiplier =>
        Has(PremiumSlot.DoubleExperience) ? 2d : 1d;

    public int AttackPercent => Has(PremiumSlot.AttackPercent) ? 10 : 0;

    public int DefencePercent => Has(PremiumSlot.DefencePercent) ? 10 : 0;

    public short BonusMaximumHealth =>
        Has(PremiumSlot.MaximumHealth) ? (short)25 : (short)0;

    public short BonusMaximumArmor =>
        Has(PremiumSlot.MaximumArmor) ? (short)25 : (short)0;

    public short BonusArmorOnSpawn =>
        Has(PremiumSlot.ArmorOnSpawn) ? (short)25 : (short)0;

    public short HealthRegenerationPerSecond =>
        Has(PremiumSlot.HealthRegeneration) ? (short)1 : (short)0;

    public short ArmorRegenerationPerSecond =>
        Has(PremiumSlot.ArmorRegeneration) ? (short)1 : (short)0;

    public int BonusCriticalPercent =>
        Has(PremiumSlot.CriticalPercent) ? 10 : 0;

    public int BonusDodgePercent => Has(PremiumSlot.DodgePercent) ? 10 : 0;

    public int BonusAmmoPercent => Has(PremiumSlot.AmmoPercent) ? 10 : 0;

    public int BonusSpeedPercent => Has(PremiumSlot.SpeedPercent) ? 5 : 0;

    public bool RespawnsInstantly => Has(PremiumSlot.InstantRespawn);
}
