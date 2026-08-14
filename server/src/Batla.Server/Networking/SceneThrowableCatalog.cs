namespace Batla.Server.Networking;

internal static class SceneThrowableCatalog
{
    private static readonly SceneThrowableProfile[] Profiles =
    [
        new(RuntimeId: 53, LevelId: 26, ThrowPower: 40f),

        new(RuntimeId: 54, LevelId: 30, ThrowPower: 45f)
    ];

    public static bool TryGet(
        byte runtimeId,
        int levelId,
        out SceneThrowableProfile profile)
    {
        foreach (var candidate in Profiles)
        {
            if (candidate.RuntimeId == runtimeId &&
                candidate.LevelId == levelId)
            {
                profile = candidate;
                return true;
            }
        }

        profile = default;
        return false;
    }

    public static bool IsSceneThrowable(byte runtimeId) =>
        runtimeId is 53 or 54;
}

internal readonly record struct SceneThrowableProfile(
    byte RuntimeId,
    int LevelId,
    float ThrowPower);
