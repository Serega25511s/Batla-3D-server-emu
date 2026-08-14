namespace Batla.Server.Models;

public static class RobotStyleStats
{
    public static RobotDeviceStats ForPallet(string? pallet) => pallet switch
    {
        "gansta" => Stats(damage: 2),
        "glamur" => Stats(speed: 2),
        "silver" => Stats(defence: 2),
        "violet" => Stats(defence: 2, damage: 2, speed: 1),
        "ninja" => Stats(defence: 5),
        "military" => Stats(damage: 5),
        "tan" => Stats(speed: 5),
        "metalic" => Stats(critical: 5, ammo: 1),
        "matovaya" => Stats(dodge: 5, ammo: 1),
        _ => RobotDeviceStats.Zero
    };

    public static bool TryParseProceduralPallet(
        string? pallet,
        out int color,
        out int scheme)
    {
        color = 0;
        scheme = 0;
        if (pallet is null ||
            pallet.Length != 7 ||
            pallet[1] != '_' ||
            !pallet.AsSpan(3).SequenceEqual(".png") ||
            pallet[0] is < '0' or > '4' ||
            pallet[2] is < '0' or > '4')
        {
            return false;
        }

        color = pallet[0] - '0';
        scheme = pallet[2] - '0';
        return true;
    }

    public static string ProceduralPalletName(int color, int scheme)
    {
        if (!IsProceduralIndex(color))
        {
            throw new ArgumentOutOfRangeException(nameof(color));
        }

        if (!IsProceduralIndex(scheme))
        {
            throw new ArgumentOutOfRangeException(nameof(scheme));
        }

        return $"{color}_{scheme}.png";
    }

    public static bool IsProceduralIndex(int value) =>
        value is >= 0 and <= 4;

    private static RobotDeviceStats Stats(
        int defence = 0,
        int damage = 0,
        int speed = 0,
        int critical = 0,
        int dodge = 0,
        int ammo = 0) => new(
        defence,
        damage,
        speed,
        critical,
        dodge,
        Zoom: 0,
        ammo,
        ShieldEnergy: 0);
}
