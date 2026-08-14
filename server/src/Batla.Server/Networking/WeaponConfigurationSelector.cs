namespace Batla.Server.Networking;

internal static class WeaponConfigurationSelector
{
    private static readonly int[] SlotSuffixes =
        [1, 3, 2, 4, 6, 7, 9, 13, 14, 15];

    private static readonly byte[] RuntimeShotTypes =
        [1, 3, 5, 7, 10, 11, 12, 13, 14, 15];

    public static IReadOnlyList<int> Select(
        byte robotClass,
        IReadOnlySet<int> ownedWeapons)
    {
        ArgumentNullException.ThrowIfNull(ownedWeapons);
        var classBase = robotClass switch
        {
            2 => 1_000,
            3 => 2_000,
            _ => 0
        };
        var selected = new int[SlotSuffixes.Length];

        for (var index = 0; index < SlotSuffixes.Length; index++)
        {
            var suffix = SlotSuffixes[index];
            var fallback = suffix == 15
                ? 15
                : classBase + suffix;
            selected[index] = ownedWeapons
                .Where(id =>
                    id > 0 &&
                    id % 100 == suffix &&
                    IsClassFamily(id, classBase, suffix))
                .DefaultIfEmpty(fallback)
                .Max();
        }

        return selected;
    }

    public static IReadOnlyDictionary<byte, WeaponDamageProfile> SelectProfiles(
        byte robotClass,
        IReadOnlySet<int> ownedWeapons,
        IReadOnlySet<int>? activeUpgradeIds = null)
    {
        var selectedIds = Select(robotClass, ownedWeapons);
        var profiles = new Dictionary<byte, WeaponDamageProfile>(
            RuntimeShotTypes.Length);
        for (var index = 0; index < RuntimeShotTypes.Length; index++)
        {
            var runtimeShotType = RuntimeShotTypes[index];
            var configurationId = selectedIds[index];
            if (!WeaponDamageCatalog.TryGetConfiguration(
                    configurationId,
                    out var profile))
            {
                throw new InvalidOperationException(
                    $"Weapon configuration {configurationId} was not found.");
            }

            var classBoundProfile = profile with
            {
                RobotClass = robotClass,
                ArmorPenetrationPercent =
                    WeaponDamageCatalog.TryGetProfile(
                        robotClass,
                        runtimeShotType,
                        out var baseProfile)
                        ? baseProfile.ArmorPenetrationPercent
                        : profile.ArmorPenetrationPercent
            };
            profiles.Add(
                runtimeShotType,
                WeaponUpgradeRules.ApplyToProfile(
                    robotClass,
                    runtimeShotType,
                    classBoundProfile,
                    activeUpgradeIds));
        }

        return profiles;
    }

    private static bool IsClassFamily(
        int configurationId,
        int classBase,
        int suffix) =>
        suffix == 15
            ? configurationId < 1_000
            : configurationId >= classBase &&
              configurationId < classBase + 1_000;
}
