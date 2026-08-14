namespace Batla.Server.Networking;

internal static class LevelKothCatalog
{
    public static bool TryGet(int levelId, out KothControlPoint controlPoint)
    {
        controlPoint = levelId switch
        {
            14 => new KothControlPoint(
                0f,
                11.566383361816406f,
                0f),
            30 => new KothControlPoint(
                77.32200622558594f,
                13.723604202270508f,
                -72.29146575927734f),
            31 => new KothControlPoint(
                0f,
                27.88222885131836f,
                -1.8933091041617445e-06f),
            _ => default
        };

        return levelId is 14 or 30 or 31;
    }
}

internal readonly record struct KothControlPoint(
    float X,
    float Y,
    float Z);
