namespace Batla.Server.Networking;

internal static class WeaponAmmoCatalog
{
    private static readonly IReadOnlyDictionary<byte, short> StandardAmmoBoxAmounts =
        new Dictionary<byte, short>
        {
            [3] = 10,
            [5] = 10,
            [7] = 5,
            [10] = 25,
            [11] = 35,
            [12] = 25,
            [14] = 10
        };

    private static readonly IReadOnlyDictionary<WeaponAmmoKey, WeaponAmmoProfile> Profiles =
        new Dictionary<WeaponAmmoKey, WeaponAmmoProfile>
        {
            [K(1, 1)] = P(0, 0),
            [K(1, 3)] = P(20, 50),
            [K(1, 5)] = P(15, 50),
            [K(1, 7)] = P(15, 50),
            [K(1, 10)] = P(50, 150),
            [K(1, 11)] = P(75, 150),
            [K(1, 12)] = P(50, 200),
            [K(1, 13)] = P(5, 15),
            [K(1, 14)] = P(15, 50),
            [K(1, 15)] = P(3, 5),

            [K(2, 1)] = P(0, 0),
            [K(2, 3)] = P(30, 60),
            [K(2, 5)] = P(50, 100),
            [K(2, 7)] = P(10, 30),
            [K(2, 10)] = P(25, 50),
            [K(2, 11)] = P(10, 40),
            [K(2, 12)] = P(50, 200),
            [K(2, 13)] = P(5, 15),
            [K(2, 14)] = P(20, 60),
            [K(2, 15)] = P(3, 5),

            [K(3, 1)] = P(0, 0),
            [K(3, 3)] = P(10, 20),
            [K(3, 5)] = P(30, 50),
            [K(3, 7)] = P(30, 80),
            [K(3, 10)] = P(80, 240),
            [K(3, 11)] = P(50, 100),
            [K(3, 12)] = P(50, 150),
            [K(3, 13)] = P(5, 15),
            [K(3, 14)] = P(2, 4),
            [K(3, 15)] = P(3, 5)
        };

    public static bool TryGetProfile(
        byte robotClass,
        byte weaponId,
        out WeaponAmmoProfile profile) =>
        Profiles.TryGetValue(K(robotClass, weaponId), out profile);

    public static bool TryGetRepeatPickupAmmo(
        byte robotClass,
        byte weaponId,
        out short amount)
    {
        amount = 0;
        if (!TryGetProfile(robotClass, weaponId, out var profile) ||
            profile.IsAmmunitionFree)
        {
            return false;
        }

        var referenceAmount = StandardAmmoBoxAmounts.GetValueOrDefault(
            weaponId,
            profile.InitialAmmo);
        amount = checked((short)(referenceAmount * 9 / 10));
        return amount > 0;
    }

    public static Dictionary<byte, short> CreateStarterAmmo() => new()
    {
        [1] = 0
    };

    private static WeaponAmmoKey K(byte robotClass, byte weaponId) =>
        new(robotClass, weaponId);

    private static WeaponAmmoProfile P(short initialAmmo, short maximumAmmo) =>
        new(initialAmmo, maximumAmmo);

    private readonly record struct WeaponAmmoKey(byte RobotClass, byte WeaponId);
}

internal readonly record struct WeaponAmmoProfile(short InitialAmmo, short MaximumAmmo)
{
    public bool IsAmmunitionFree => MaximumAmmo == 0;
}

internal static class WeaponInventoryRules
{
    public static bool TryResolvePickup(
        byte robotClass,
        IReadOnlySet<byte> ownedWeapons,
        IReadOnlyDictionary<byte, short> ammunition,
        byte weaponId,
        int sceneAmount,
        out WeaponPickupGrant grant)
        => TryResolvePickup(
            robotClass,
            ownedWeapons,
            ammunition,
            weaponId,
            sceneAmount,
            ammoCapacityBonusPercent: 0,
            selectedProfile: null,
            out grant);

    public static bool TryResolvePickup(
        byte robotClass,
        IReadOnlySet<byte> ownedWeapons,
        IReadOnlyDictionary<byte, short> ammunition,
        byte weaponId,
        int sceneAmount,
        int ammoCapacityBonusPercent,
        out WeaponPickupGrant grant) =>
        TryResolvePickup(
            robotClass,
            ownedWeapons,
            ammunition,
            weaponId,
            sceneAmount,
            ammoCapacityBonusPercent,
            selectedProfile: null,
            out grant);

    public static bool TryResolvePickup(
        byte robotClass,
        IReadOnlySet<byte> ownedWeapons,
        IReadOnlyDictionary<byte, short> ammunition,
        byte weaponId,
        int sceneAmount,
        int ammoCapacityBonusPercent,
        WeaponDamageProfile? selectedProfile,
        out WeaponPickupGrant grant)
    {
        grant = default;
        if (sceneAmount < 0 ||
            !TryGetEffectiveProfile(
                robotClass,
                weaponId,
                selectedProfile,
                out var profile))
        {
            return false;
        }

        var maximumAmmo = checked((short)Math.Clamp(
            (int)Math.Round(
                profile.MaximumAmmo * (1d + Math.Max(0, ammoCapacityBonusPercent) / 100d),
                MidpointRounding.AwayFromZero),
            0,
            short.MaxValue));

        if (sceneAmount == 0)
        {
            if (profile.InitialAmmo <= 0)
            {
                return false;
            }

            if (ownedWeapons.Contains(weaponId))
            {
                var repeatCurrentAmmo = ammunition.GetValueOrDefault(weaponId);
                if (repeatCurrentAmmo < 0 ||
                    repeatCurrentAmmo >= maximumAmmo ||
                    !WeaponAmmoCatalog.TryGetRepeatPickupAmmo(
                        robotClass,
                        weaponId,
                        out var repeatAmount))
                {
                    return false;
                }

                var repeatDelta = Math.Min(
                    repeatAmount,
                    maximumAmmo - repeatCurrentAmmo);
                if (repeatDelta <= 0)
                {
                    return false;
                }

                grant = new WeaponPickupGrant(
                    UnlockWeapon: false,
                    AmmoDelta: checked((short)repeatDelta),
                    ResultingAmmo: checked((short)(repeatCurrentAmmo + repeatDelta)),
                    MaximumAmmo: maximumAmmo);
                return true;
            }

            grant = new WeaponPickupGrant(
                UnlockWeapon: true,
                AmmoDelta: profile.InitialAmmo,
                ResultingAmmo: profile.InitialAmmo,
                MaximumAmmo: maximumAmmo);
            return true;
        }

        if (!ownedWeapons.Contains(weaponId) || profile.IsAmmunitionFree)
        {
            return false;
        }

        var currentAmmo = ammunition.GetValueOrDefault(weaponId);
        if (currentAmmo < 0 || currentAmmo >= maximumAmmo)
        {
            return false;
        }

        var delta = Math.Min(sceneAmount, maximumAmmo - currentAmmo);
        if (delta <= 0)
        {
            return false;
        }

        grant = new WeaponPickupGrant(
            UnlockWeapon: false,
            AmmoDelta: checked((short)delta),
            ResultingAmmo: checked((short)(currentAmmo + delta)),
            MaximumAmmo: maximumAmmo);
        return true;
    }

    public static bool TryConsumeTrigger(
        byte robotClass,
        IReadOnlySet<byte> ownedWeapons,
        IDictionary<byte, short> ammunition,
        byte weaponId,
        short amount,
        out short remainingAmmo) =>
        TryConsumeTrigger(
            robotClass,
            ownedWeapons,
            ammunition,
            weaponId,
            amount,
            selectedProfile: null,
            out remainingAmmo);

    public static bool TryConsumeTrigger(
        byte robotClass,
        IReadOnlySet<byte> ownedWeapons,
        IDictionary<byte, short> ammunition,
        byte weaponId,
        short amount,
        WeaponDamageProfile? selectedProfile,
        out short remainingAmmo)
    {
        remainingAmmo = 0;
        if (amount <= 0 ||
            !ownedWeapons.Contains(weaponId) ||
            !TryGetEffectiveProfile(
                robotClass,
                weaponId,
                selectedProfile,
                out var profile))
        {
            return false;
        }

        if (profile.IsAmmunitionFree)
        {
            return true;
        }

        if (!ammunition.TryGetValue(weaponId, out var currentAmmo) || currentAmmo < amount)
        {
            return false;
        }

        remainingAmmo = checked((short)(currentAmmo - amount));
        ammunition[weaponId] = remainingAmmo;
        return true;
    }

    private static bool TryGetEffectiveProfile(
        byte robotClass,
        byte weaponId,
        WeaponDamageProfile? selectedProfile,
        out WeaponAmmoProfile profile)
    {
        if (selectedProfile is { } selected &&
            selected.RobotClass == robotClass &&
            selected.RuntimeShotType == weaponId)
        {
            profile = new WeaponAmmoProfile(
                selected.InitialAmmo,
                selected.MaximumAmmo);
            return true;
        }

        return WeaponAmmoCatalog.TryGetProfile(
            robotClass,
            weaponId,
            out profile);
    }
}

internal readonly record struct WeaponPickupGrant(
    bool UnlockWeapon,
    short AmmoDelta,
    short ResultingAmmo,
    short MaximumAmmo);
