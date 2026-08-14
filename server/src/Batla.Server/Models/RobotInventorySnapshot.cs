using System.Globalization;

namespace Batla.Server.Models;

public sealed record RobotLoadout(
    int RobotClass,
    string Configuration,
    string Pallet,
    int PalletColor,
    int PalletScheme,
    string Smile)
{
    public int GetDeviceId(int slot)
    {
        var fields = Configuration.Split('|');
        return slot >= 0 && slot < fields.Length &&
               int.TryParse(fields[slot], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : 0;
    }
}

public sealed record RobotInventorySnapshot(
    int SelectedClass,
    IReadOnlyList<RobotLoadout> Loadouts,
    IReadOnlySet<int> UnlockedClasses,
    IReadOnlySet<int> OwnedDevices,
    IReadOnlySet<int> OwnedWeapons,
    IReadOnlyList<WeaponUpgradeOwnership> WeaponUpgrades,
    IReadOnlyDictionary<int, int> InventoryItems,
    IReadOnlyList<OwnedGood> OwnedGoods,
    long Gold,
    long Diamonds)
{
    public bool IsClassUnlocked(int robotClass) =>
        UnlockedClasses.Contains(robotClass);

    public RobotLoadout GetLoadout(int robotClass) =>
        Loadouts.FirstOrDefault(loadout => loadout.RobotClass == robotClass)
        ?? Loadouts.First(loadout => loadout.RobotClass == 1);
}

public sealed record WeaponUpgradeOwnership(int Id, bool Active);

public sealed record OwnedGood(string Good, string Name);
