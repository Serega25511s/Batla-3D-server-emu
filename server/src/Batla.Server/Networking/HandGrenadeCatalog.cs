namespace Batla.Server.Networking;

internal static class HandGrenadeCatalog
{
    private static readonly HandGrenadeProfile[] Profiles =
    [
        new(
            RuntimeId: 50,
            InventoryItemId: 10_000,
            PackQuantity: 30,
            Name: "grenade_00",
            Effect: HandGrenadeEffect.Fragmentation,
            CooldownSeconds: 2d,
            ReportsDelayedImpact: true,
            EffectRadius: 6f,
            BaseDamage: 50,
            ArmorPenetrationPercent: 34),
        new(
            RuntimeId: 51,
            InventoryItemId: 10_001,
            PackQuantity: 25,
            Name: "grenade_01",
            Effect: HandGrenadeEffect.Flash,
            CooldownSeconds: 2d,
            ReportsDelayedImpact: false,
            EffectRadius: 0f,
            BaseDamage: 0,
            ArmorPenetrationPercent: 0),
        new(
            RuntimeId: 52,
            InventoryItemId: 10_002,
            PackQuantity: 20,
            Name: "grenade_02",
            Effect: HandGrenadeEffect.Smoke,
            CooldownSeconds: 2d,
            ReportsDelayedImpact: false,
            EffectRadius: 0f,
            BaseDamage: 0,
            ArmorPenetrationPercent: 0),
        new(
            RuntimeId: 55,
            InventoryItemId: 10_003,
            PackQuantity: 15,
            Name: "grenade_03",
            Effect: HandGrenadeEffect.Cocktail,
            CooldownSeconds: 2d,
            ReportsDelayedImpact: false,
            EffectRadius: 0f,
            BaseDamage: 0,
            ArmorPenetrationPercent: 0)
    ];

    private static readonly IReadOnlyDictionary<byte, HandGrenadeProfile> ByRuntimeId =
        Profiles.ToDictionary(profile => profile.RuntimeId);

    public static IReadOnlyList<HandGrenadeProfile> All => Profiles;

    public static bool TryGet(
        byte runtimeId,
        out HandGrenadeProfile profile) =>
        ByRuntimeId.TryGetValue(runtimeId, out profile);
}

internal enum HandGrenadeEffect : byte
{
    Fragmentation,
    Flash,
    Smoke,
    Cocktail
}

internal readonly record struct HandGrenadeProfile(
    byte RuntimeId,
    int InventoryItemId,
    short PackQuantity,
    string Name,
    HandGrenadeEffect Effect,
    double CooldownSeconds,
    bool ReportsDelayedImpact,
    float EffectRadius,
    short BaseDamage,
    byte ArmorPenetrationPercent);
