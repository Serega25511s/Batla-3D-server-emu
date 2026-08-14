namespace Batla.Server.Models;

public readonly record struct RobotDeviceStats(
    int Defence,
    int DamagePercent,
    int SpeedPercent,
    int CriticalPercent,
    int DodgePercent,
    int Zoom,
    int AmmoPercent,
    int ShieldEnergy)
{
    public static RobotDeviceStats Zero => default;

    private static IReadOnlyDictionary<int, RobotDeviceStatOverride> _overrides =
        new Dictionary<int, RobotDeviceStatOverride>();

    public static void UseOverrides(
        IReadOnlyDictionary<int, RobotDeviceStatOverride> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        _overrides = overrides;
    }

    public static RobotDeviceStats ForDevice(int deviceId) =>
        _overrides.TryGetValue(deviceId, out var configured)
            ? configured.ApplyTo(CatalogueDevice(deviceId))
            : CatalogueDevice(deviceId);

    private static RobotDeviceStats CatalogueDevice(int deviceId) => deviceId switch
    {
        100001 => S(zoom: 25),
        100002 => S(zoom: 30),
        100003 => S(zoom: 35),
        100005 => S(zoom: 40),
        100007 => S(zoom: 45),
        100009 => S(zoom: 50),
        100011 => S(defence: 1, zoom: 50),
        100013 => S(defence: 3, zoom: 50),
        100015 => S(defence: 5, zoom: 50),
        100017 => S(defence: 7, zoom: 50),
        100020 => S(defence: 7, critical: 1, dodge: 1, zoom: 50),

        200001 => Zero,
        200002 => S(defence: 2),
        200003 => S(defence: 4),
        200005 => S(defence: 6),
        200007 => S(defence: 8),
        200009 => S(defence: 10),
        200011 => S(defence: 11, damage: 1),
        200013 => S(defence: 12, damage: 2),
        200015 => S(defence: 13, damage: 3),
        200017 => S(defence: 14, damage: 4),
        200020 => S(defence: 15, damage: 4, critical: 1, dodge: 1),

        300001 => Zero,
        300004 => S(damage: 3),
        300006 => S(damage: 5),
        300008 => S(damage: 8),
        300009 => S(damage: 10),
        300010 => S(damage: 12),
        300011 => S(damage: 14),
        300013 => S(damage: 16),
        300015 => S(damage: 18),
        300017 => S(damage: 20),
        300020 => S(damage: 20, critical: 1, dodge: 1),

        400001 => SoldierLegs(0),
        400004 => SoldierLegs(3),
        400006 => SoldierLegs(5),
        400008 => SoldierLegs(8),
        400009 => SoldierLegs(10),
        400010 => SoldierLegs(12),
        400011 => SoldierLegs(14),
        400013 => SoldierLegs(16),
        400015 => SoldierLegs(18),
        400017 => SoldierLegs(20),
        400020 => SoldierLegs(20) + S(critical: 1, dodge: 1),

        900001 => Zero,
        900006 => S(defence: 1),
        900007 => S(defence: 2),
        900008 => S(defence: 3),
        900009 => S(defence: 4),
        900010 => S(defence: 5),
        900011 => S(defence: 5, damage: 1, speed: 1),
        900013 => S(defence: 5, damage: 3, speed: 3),
        900015 => S(defence: 5, damage: 5, speed: 5),
        900020 => S(defence: 5, damage: 5, speed: 5, critical: 2),

        700001 => S(ammo: 1),
        700003 => S(ammo: 5),
        700005 => S(ammo: 10),
        700007 => S(ammo: 15),
        700009 => S(ammo: 20),
        700011 => S(ammo: 25),
        700013 => S(ammo: 30),
        700015 => S(ammo: 35),
        700017 => S(ammo: 40),
        700020 => S(critical: 1, dodge: 1, ammo: 45),

        >= 110000 and <= 110010 => ScoutHead(deviceId - 110000),
        >= 210001 and <= 210010 => ScoutBody(deviceId - 210001),
        >= 310000 and <= 310010 => ScoutArms(deviceId - 310000),
        >= 410000 and <= 410010 => ScoutLegs(deviceId - 410000),
        >= 510000 and <= 510010 => ScoutLeftArm(deviceId - 510000),
        >= 910000 and <= 910010 => ScoutAccumulator(deviceId - 910000),

        >= 120001 and <= 120010 => TankHead(deviceId - 120000),
        >= 220001 and <= 220010 => S(defence: 2 * (deviceId - 220001)),
        >= 320001 and <= 320010 => TankArms(deviceId),
        >= 420001 and <= 420010 => TankMobility(deviceId - 420001),
        >= 620001 and <= 620010 => TankMobility(deviceId - 620001),

        >= 9920000 and <= 9920006 => Zero,

        _ => Zero
    };

    public static RobotDeviceStats Aggregate(RobotLoadout loadout)
    {
        ArgumentNullException.ThrowIfNull(loadout);

        var total = RobotStyleStats.ForPallet(loadout.Pallet);
        for (var slot = 0; slot < 6; slot++)
        {
            total += ForDevice(loadout.GetDeviceId(slot));
        }

        return total;
    }

    public static RobotDeviceStats operator +(
        RobotDeviceStats left,
        RobotDeviceStats right) => new(
        left.Defence + right.Defence,
        left.DamagePercent + right.DamagePercent,
        left.SpeedPercent + right.SpeedPercent,
        left.CriticalPercent + right.CriticalPercent,
        left.DodgePercent + right.DodgePercent,
        left.Zoom + right.Zoom,
        left.AmmoPercent + right.AmmoPercent,
        left.ShieldEnergy + right.ShieldEnergy);

    private static RobotDeviceStats ScoutHead(int tier) => S(
        dodge: tier,
        zoom: tier switch
        {
            0 or 1 => 25,
            <= 5 => 20 + 5 * tier,
            _ => 50
        });

    private static RobotDeviceStats ScoutBody(int tier) =>
        S(defence: tier, dodge: tier);

    private static RobotDeviceStats ScoutArms(int tier) =>
        S(damage: tier, critical: tier);

    private const int LegSpeedBonus = 15;

    private static RobotDeviceStats SoldierLegs(int recoveredSpeed) =>
        S(speed: recoveredSpeed + LegSpeedBonus);

    private static RobotDeviceStats ScoutLegs(int tier) =>
        S(speed: 15 + 2 * tier + LegSpeedBonus);

    private static RobotDeviceStats ScoutLeftArm(int tier) => tier switch
    {
        0 => S(shield: 50),
        <= 5 => S(critical: tier, shield: 50 + 10 * tier),
        _ => S(
            damage: tier - 5,
            speed: Math.Max(0, tier - 7),
            critical: tier,
            shield: 100)
    };

    private static RobotDeviceStats ScoutAccumulator(int tier) =>
        S(speed: tier, shield: 2 * tier);

    private static RobotDeviceStats TankHead(int tier) =>
        S(dodge: tier, zoom: Math.Min(50, 20 + 5 * tier));

    private static RobotDeviceStats TankArms(int deviceId)
    {
        var bonus = deviceId == 320010 ? 10 : deviceId - 320001;
        return S(defence: bonus, damage: bonus);
    }

    private static RobotDeviceStats TankMobility(int tier)
    {
        var bonus = tier == 9 ? 10 : tier;
        return S(speed: bonus, dodge: bonus);
    }

    private static RobotDeviceStats S(
        int defence = 0,
        int damage = 0,
        int speed = 0,
        int critical = 0,
        int dodge = 0,
        int zoom = 0,
        int ammo = 0,
        int shield = 0) => new(
        defence,
        damage,
        speed,
        critical,
        dodge,
        zoom,
        ammo,
        shield);
}
