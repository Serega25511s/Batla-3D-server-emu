using System.Globalization;

namespace Batla.Server.Models;

internal static class LobbyRoomCatalog
{
    private static readonly MapDefinition[] Maps =
    [
        new(5, "Box", 4, false, [1]),
        new(6, "The Pit", 4, false, [1]),
        new(7, "City on the Table", 12, false, [1, 2]),
        new(8, "U.F.O.", 8, false, [3]),
        new(11, "Gateway", 4, false, [1]),
        new(12, "Platform 13", 10, false, [3]),
        new(13, "Platform ZERO", 8, false, [1, 2]),
        new(14, "Dump", 8, false, [4]),
        new(15, "Unlisted Scene", 12, true, [3]),
        new(17, "The Two Towers", 16, false, [3]),
        new(18, "Platform 18", 12, false, [3]),
        new(23, "City on the Table 2", 14, false, [1, 2]),
        new(25, "Platform 17.2", 6, false, [1, 2]),
        new(26, "Cristmas Tree", 12, true, [3]),
        new(27, "Two Boxes", 6, false, [1, 2]),
        new(29, "Platform 16", 4, false, [1, 2]),
        new(30, "The Beach", 20, false, [4]),
        new(31, "Portal", 14, false, [4]),
        new(34, "Platform 17.3", 12, true, [1, 2]),
        new(40, "Castle", 8, false, [1, 2]),
        new(45, "Fray", 8, false, [1, 2]),

        new(50, "Test Box", 8, false, [1, 2],
            SceneName: "level_050",
            BundleUrl: "/test/levels/level_050_rev001.unity3d")
    ];

    private static readonly (int Id, string Name)[] Modes =
    [
        (1, "DM"),
        (2, "TDM"),
        (3, "CTF"),
        (4, "KOTH")
    ];

    public static IReadOnlyList<RoomSnapshot> CreateMatrix()
    {
        var rooms = new List<RoomSnapshot>(30);
        foreach (var map in Maps)
        {
            foreach (var modeId in map.ModeIds)
            {
                var mode = Modes.Single(item => item.Id == modeId);
                var hiddenSuffix = map.Hidden ? " [hidden]" : string.Empty;
                rooms.Add(new RoomSnapshot(
                    MatrixRoomId(map.Id, mode.Id),
                    $"L{map.Id:D2} {map.Name} - {mode.Name}{hiddenSuffix}",
                    HasPassword: false,
                    map.Id,
                    mode.Id,
                    map.MaxPlayers,
                    Array.Empty<string>()));
            }
        }

        return rooms;
    }

    public static string MatrixRoomId(int levelId, int gameMode) =>
        (1024 + levelId * 10 + gameMode).ToString(CultureInfo.InvariantCulture);

    public static bool TryGetDefinition(
        int levelId,
        int gameMode,
        out int maximumPlayers)
    {
        var map = Maps.FirstOrDefault(candidate =>
            candidate.Id == levelId &&
            candidate.ModeIds.Contains(gameMode));
        if (map is null)
        {
            maximumPlayers = 0;
            return false;
        }

        maximumPlayers = map.MaxPlayers;
        return true;
    }

    private sealed record MapDefinition(
        int Id,
        string Name,
        int MaxPlayers,
        bool Hidden,
        int[] ModeIds,
        string? SceneName = null,
        string? BundleUrl = null);

    public readonly record struct LevelDefinition(
        int Id,
        string Name,
        int MaxPlayers,
        bool SupportsDeathmatch,
        bool SupportsTeamDeathmatch,
        bool SupportsCaptureTheFlag,
        bool SupportsKingOfTheHill,
        string? SceneName,
        string? BundleUrl);

    public static IReadOnlyList<LevelDefinition> Levels() =>
        Maps.Select(map => new LevelDefinition(
                map.Id,
                map.Name,
                map.MaxPlayers,
                map.ModeIds.Contains(1),
                map.ModeIds.Contains(2),
                map.ModeIds.Contains(3),
                map.ModeIds.Contains(4),
                map.SceneName,
                map.BundleUrl))
            .ToArray();
}
