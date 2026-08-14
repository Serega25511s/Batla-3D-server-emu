using System.Collections.ObjectModel;

namespace Batla.Server.Networking;

internal static class LevelOutOfBoundsCatalog
{
    private static readonly IReadOnlyDictionary<int, float> DeathPlaneByLevel =
        new ReadOnlyDictionary<int, float>(
            new Dictionary<int, float>
            {
                [5] = FromBits(0x40837710),
                [6] = FromBits(0x3FEA1800),
                [7] = FromBits(0xC14D1160),
                [8] = FromBits(0xC0D11E50),
                [11] = FromBits(0xC1CEC7B2),
                [12] = FromBits(0xC1B1BBB8),
                [13] = FromBits(0xC0CE6F48),
                [14] = FromBits(0xC09B7F80),
                [15] = FromBits(0xFFF0BDC1),
                [17] = FromBits(0xC31E39E6),
                [18] = FromBits(0xC2800000),
                [23] = FromBits(0xC1458420),
                [25] = FromBits(0xC1B16AF4),
                [26] = FromBits(0xC1C80000),
                [27] = FromBits(0xC21C7810),
                [29] = FromBits(0xC2960000),
                [30] = FromBits(0x40C00000),
                [31] = FromBits(0xC1C80000),
                [34] = FromBits(0xC1FCCCCD),
                [40] = FromBits(0x41791BB8),
                [45] = FromBits(0xC154CCCD)
            });

    internal static IReadOnlyDictionary<int, float> All => DeathPlaneByLevel;

    internal static bool TryGetDeathPlaneY(int levelId, out float deathPlaneY) =>
        DeathPlaneByLevel.TryGetValue(levelId, out deathPlaneY);

    internal static bool IsOutOfBounds(int levelId, float playerY) =>
        float.IsFinite(playerY) &&
        TryGetDeathPlaneY(levelId, out var deathPlaneY) &&
        float.IsFinite(deathPlaneY) &&
        playerY < deathPlaneY;

    private static float FromBits(uint bits) =>
        BitConverter.Int32BitsToSingle(unchecked((int)bits));
}
