namespace Batla.Server.Networking;

internal static class LevelFlagCatalog
{
    private static readonly IReadOnlyList<LevelFlagSpawn> Empty =
        Array.Empty<LevelFlagSpawn>();

    private static readonly IReadOnlyList<LevelFlagSpawn> Level8 = ReadOnly(
        new(1, 0f, 9.513855f, 90.591843f),
        new(2, 0f, 9.513855f, -90.591843f));

    private static readonly IReadOnlyList<LevelFlagSpawn> Level12 = ReadOnly(
        new(1, -107f, 7.827022f, 0f),
        new(2, 107f, 7.827022f, 0f));

    private static readonly IReadOnlyList<LevelFlagSpawn> Level15 = ReadOnly(
        new(1, -66f, 0.738017f, 76f),
        new(2, 66f, 0.738017f, -76f));

    private static readonly IReadOnlyList<LevelFlagSpawn> Level17 = ReadOnly(
        new(1, 122f, 88.866661f, 0f),
        new(2, -122f, 88.866669f, 0f));

    private static readonly IReadOnlyList<LevelFlagSpawn> Level18 = ReadOnly(
        new(1, -90f, 69.094368f, 0f),
        new(2, 90f, 69.094376f, 0f));

    private static readonly IReadOnlyList<LevelFlagSpawn> Level26 = ReadOnly(
        new(1, 125f, 2.53f, 0f),
        new(2, -125f, -3.745f, 0f));

    public static IReadOnlyList<LevelFlagSpawn> Get(int levelId) => levelId switch
    {
        8 => Level8,
        12 => Level12,
        15 => Level15,
        17 => Level17,
        18 => Level18,
        26 => Level26,
        _ => Empty
    };

    private static IReadOnlyList<LevelFlagSpawn> ReadOnly(params LevelFlagSpawn[] points) =>
        Array.AsReadOnly(points);
}

internal readonly record struct LevelFlagSpawn(byte Team, float X, float Y, float Z);
