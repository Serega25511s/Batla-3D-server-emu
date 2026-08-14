using System.Globalization;
using System.Xml.Linq;
using Batla.Server.Contracts;
using Batla.Server.Models;

namespace Batla.Server.Api;

internal static class LegacyWire
{
    public const int StatsFieldCount = 120;
    public const int PunishmentsSlot = 54;
    public const int SendPresentsCountSlot = 92;

    public static string SteamLogin(PlayerProfile profile) =>
        JoinTrailing(profile.Id, profile.UserId, profile.Name, profile.Settings, profile.Language);

    public static string DirectLogin(PlayerProfile profile) =>
        JoinTrailing("1", profile.UserId, profile.Name);

    public static string RoomOperation(
        RoomSnapshot room,
        GameEndpoint endpoint,
        string signature) =>
        JoinTrailing(
            "1",
            room.Id,
            room.RoundId,
            room.Name,
            endpoint.Host,
            room.LevelId,
            room.GameMode,
            signature);

    public static string GameHostJoin(GameEndpoint endpoint, string gameToken) =>
        JoinTrailing("1", endpoint.UdpPort, gameToken);

    public static string Failure() => "3|";

    public static string RoomList(IReadOnlyList<RoomSnapshot> rooms)
    {
        var values = new List<object?>
        {
            rooms.Count
        };

        foreach (var room in rooms)
        {
            values.Add(room.Id);
            values.Add(room.Name);
            values.Add(room.HasPassword ? 1 : 0);
            values.Add(room.LevelId);
            values.Add(room.GameMode);
            values.Add(room.PlayerIds.Count);
            values.Add(room.MaxPlayers);
            values.AddRange(room.PlayerIds);
        }

        values.Add(0);
        values.Add(rooms.SelectMany(room => room.PlayerIds).Distinct(StringComparer.Ordinal).Count());
        return JoinTrailing(values);
    }

    public static string EmptyList() => "0|";

    public static string CombatResults(CombatResultSnapshot result)
    {
        object?[] values =
        [
            Math.Max(1, result.Placement),
            Math.Max(0, result.ExperienceEarned),
            Math.Max(0, (int)result.Deaths),
            Math.Max(0, (int)result.Frags),
            0,
            0,
            string.Empty,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            Math.Max(0, result.QuestPaperclips),
            Math.Max(0, result.AchievementPaperclips),
            Math.Max(0, result.LevelPaperclips),
            Math.Max(0, result.CombatPaperclips)
        ];
        return string.Join('|', values.Select(ToField));
    }

    public static string UserEnergy() => JoinTrailing(100, 100);

    public static string EmptyNewsXml() => "<NewsList />";

    public static string EmptyUsersInfo() =>
        "<Users><MaxRate val=\"0\" user_place=\"0\" /></Users>";

    public static string CheatReportsCount() => "0";

    public static string ServersOnline(string pingHost) =>
        JoinTrailing(0, pingHost, 2, pingHost);

    public static string GameDataXml()
    {
        var levelThresholds = string.Join(
            ';',
            Enumerable.Range(0, 101).Select(level => Math.Max(0, level - 1) * 1_000)) + ";";
        var root = new XElement(
            "GameData",
            new XElement(
                "Data",
                new XAttribute("id", "arrayExpToLevel"),
                new XAttribute("data", levelThresholds)),
            new XElement(
                "Data",
                new XAttribute("id", "arrayLang_str"),
                new XAttribute("data", "ru;en;")));

        return root.ToString(SaveOptions.DisableFormatting);
    }

    public static string LevelsXml(string publicHost)
    {
        var root = new XElement(
            "Levels",
            LobbyRoomCatalog.Levels().Select(level =>
            {
                var sceneName = level.SceneName ??
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"level_{level.Id:D3}");

                var element = new XElement(
                    "Level",
                    new XAttribute("id", level.Id),
                    new XAttribute("e_name", sceneName),
                    new XAttribute("max_players", level.MaxPlayers),
                    new XAttribute("dm", level.SupportsDeathmatch ? 1 : 0),
                    new XAttribute("tdm", level.SupportsTeamDeathmatch ? 1 : 0),
                    new XAttribute("ctf", level.SupportsCaptureTheFlag ? 1 : 0),
                    new XAttribute("koh", level.SupportsKingOfTheHill ? 1 : 0),
                    new XAttribute("game_mode", FirstMode(level)),
                    new XAttribute("icon", sceneName + ".png"),
                    new XAttribute("price", 0));

                element.Add(new XAttribute(
                    "url",
                    string.IsNullOrWhiteSpace(level.BundleUrl)
                        ? string.Empty
                        : $"http://{publicHost}{level.BundleUrl}"));

                return element;
            }));

        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static int FirstMode(LobbyRoomCatalog.LevelDefinition level) =>
        level.SupportsDeathmatch ? 1
        : level.SupportsTeamDeathmatch ? 2
        : level.SupportsCaptureTheFlag ? 3
        : level.SupportsKingOfTheHill ? 4
        : 1;

    public static string UserStats(PlayerProfile profile)
    {
        var fields = Enumerable.Repeat("0", StatsFieldCount).ToArray();

        fields[0] = ToField(Math.Max(1, profile.Level));
        fields[1] = ToField(Math.Max(0, profile.Experience));
        fields[2] = ToField(Math.Max(0, profile.Gold));
        fields[3] = ToField(Math.Max(0, profile.Diamonds));
        fields[4] = "100";
        fields[5] = "100";
        fields[20] = string.Join(
            ':',
            LobbyRoomCatalog.Levels().Select(level => level.Id));

        fields[PunishmentsSlot] = "1;0;x";
        fields[SendPresentsCountSlot] = "0";

        fields[97] = string.Empty;
        fields[101] = string.Empty;
        fields[105] = string.Empty;

        return JoinTrailing(fields);
    }

    public static string UserDevices(
        RobotInventorySnapshot inventory,
        IReadOnlyDictionary<int, long>? premiumSeconds = null)
    {
        var unlockedLoadouts = inventory.Loadouts
            .Where(loadout => inventory.IsClassUnlocked(loadout.RobotClass))
            .OrderBy(loadout => loadout.RobotClass)
            .ToArray();
        var selectedClass = inventory.IsClassUnlocked(inventory.SelectedClass)
            ? inventory.SelectedClass
            : unlockedLoadouts.FirstOrDefault()?.RobotClass ?? 1;

        var root = new XElement(
            "UserDevices",
            new XElement("MoneyDiamond", Math.Max(0, inventory.Diamonds)),
            new XElement("MoneyGold", Math.Max(0, inventory.Gold)),
            Enumerable.Range(1, 14).Select(index => new XElement(
                $"Premium{index}Sec",
                premiumSeconds is not null &&
                premiumSeconds.TryGetValue(index, out var remaining)
                    ? remaining
                    : 0)),
            unlockedLoadouts.Select(loadout =>
                new XElement(
                    "UserRobot",
                    new XAttribute("class", loadout.RobotClass),
                    new XAttribute("config", loadout.Configuration),
                    new XAttribute("pallet", loadout.Pallet),
                    new XAttribute("pallet_color", loadout.PalletColor),
                    new XAttribute("pallet_scheme", loadout.PalletScheme),
                    new XAttribute("smile", loadout.Smile))),
            new XElement("RobotClass", selectedClass),
            new XElement("ClanIcon", string.Empty),
            new XElement(
                "Weapons",
                string.Join('|', inventory.OwnedWeapons.OrderBy(id => id))),
            inventory.WeaponUpgrades
                .OrderBy(upgrade => upgrade.Id)
                .Select(upgrade =>
                new XElement(
                    "WeaponUpgrade",
                    new XAttribute("id", upgrade.Id),
                    new XAttribute("active", upgrade.Active ? 1 : 0))),
            inventory.OwnedDevices.OrderBy(id => id).Select(deviceId =>
                new XElement(
                    "Device",
                    new XAttribute("id", deviceId),
                    new XAttribute("type", 0))),
            inventory.OwnedGoods
                .Select(ToGoodsElement)
                .Where(element => element is not null),
            inventory.InventoryItems.OrderBy(item => item.Key).Select(item =>
                new XElement(
                    "Inv",
                    new XAttribute("item_id", item.Key),
                    new XAttribute("cnt", Math.Max(0, item.Value)))));

        return root.ToString(SaveOptions.DisableFormatting);
    }

    public static string UsersInfo(PlayerProfile profile, string? requestedIds, int selectedRobotClass)
    {
        var ids = ParseUserIds(requestedIds, profile.Id);
        var root = new XElement(
            "Users",
            new XElement(
                "MaxRate",
                new XAttribute("val", "1"),
                new XAttribute("user_place", "1")),
            ids.Select(id => new XElement(
                "User",
                new XAttribute("id", id),
                new XAttribute("class", selectedRobotClass),
                new XAttribute("user_name", IsCurrentUser(id, profile) ? profile.Name : $"Player {id}"),
                new XAttribute("avatar", string.Empty),
                new XAttribute("level", IsCurrentUser(id, profile) ? Math.Max(1, profile.Level) : 1),
                new XAttribute("country", "0"),
                new XAttribute("clan_id", string.Empty),
                new XAttribute("clan_name", string.Empty),
                new XAttribute("clan_icon", string.Empty),
                new XAttribute("avv_score", "0"))));

        return root.ToString(SaveOptions.DisableFormatting);
    }

    public static string UserInfo(
        PlayerProfile profile,
        RobotInventorySnapshot inventory,
        int requestedRobotClass)
    {
        var robotClass = requestedRobotClass is >= 1 and <= 3 &&
                         inventory.IsClassUnlocked(requestedRobotClass)
            ? requestedRobotClass
            : inventory.SelectedClass;
        var loadout = inventory.GetLoadout(robotClass);
        var stats = RobotDeviceStats.Aggregate(loadout);
        var user = new XElement(
            "User",
            new XAttribute("id", profile.Id),
            new XAttribute("class", robotClass),
            new XAttribute("pallet", loadout.Pallet),
            new XAttribute("config", loadout.Configuration),
            new XAttribute("clan_id", string.Empty),
            new XAttribute("clan_icon", string.Empty),
            new XAttribute("clan_name", string.Empty),
            new XAttribute("login_type", string.Empty),
            new XAttribute("login", profile.Name),
            new XAttribute("steam_viewer_id", profile.SteamId),
            new XAttribute("user_name", profile.Name),
            new XAttribute("level", Math.Max(1, profile.Level)),
            new XAttribute("energy_cur", 100),
            new XAttribute("energy_max", 100),
            new XAttribute("defence", stats.Defence),
            new XAttribute("damage", stats.DamagePercent),
            new XAttribute("speed", stats.SpeedPercent),
            new XAttribute("crit", stats.CriticalPercent),
            new XAttribute("dodge", stats.DodgePercent),
            new XAttribute("fov", stats.Zoom),
            new XAttribute("games_played", 0),
            new XAttribute("avv_score", "0"),
            Enumerable.Range(1, 13).Select(index => new XAttribute($"premium{index}", 0)),
            new XAttribute("useCheat", 0),
            new XAttribute("ach", string.Empty));

        return new XElement("UserInfo", user).ToString(SaveOptions.DisableFormatting);
    }

    public static string JoinTrailing(params object?[] values) => JoinTrailing((IEnumerable<object?>)values);

    public static string JoinTrailing(IEnumerable<object?> values) =>
        string.Join('|', values.Select(ToField)) + "|";

    private static string ToField(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };

        return text.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ');
    }

    private static IReadOnlyList<string> ParseUserIds(string? requestedIds, string fallbackId)
    {
        var requested = (requestedIds ?? string.Empty)
            .Split([',', ';', ':', '|', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(id => long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            .ToArray();

        var internalId = long.TryParse(fallbackId, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            ? fallbackId
            : "1";

        return new[] { internalId }
            .Concat(requested)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsCurrentUser(string id, PlayerProfile profile) =>
        string.Equals(id, profile.Id, StringComparison.Ordinal) ||
        string.Equals(id, profile.UserId, StringComparison.Ordinal) ||
        string.Equals(id, profile.SteamId, StringComparison.Ordinal);

    private static XElement? ToGoodsElement(OwnedGood ownedGood)
    {
        var type = ownedGood.Good.ToLowerInvariant() switch
        {
            "skin" => 0,
            "smile" => 1,
            "generator" => 4,
            _ => -1
        };

        return type < 0 || string.IsNullOrWhiteSpace(ownedGood.Name)
            ? null
            : new XElement(
                "Goods",
                new XAttribute("type", type),
                new XAttribute("good", ownedGood.Name));
    }
}
