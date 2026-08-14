using System.IO.Compression;
using System.Text;

namespace Batla.Server.Networking;

internal static partial class LevelCollisionCatalog
{
    private const float CellSize = 2f;
    private static readonly IReadOnlyDictionary<int, LevelCollisionGrid> Grids =
        Load();

    public static int LevelCount => Grids.Count;

    public static IReadOnlyCollection<int> LevelIds => Grids.Keys.ToArray();

    public static bool TryGetGridInfo(
        int levelId,
        out LevelCollisionGridInfo info)
    {
        if (Grids.TryGetValue(levelId, out var grid))
        {
            info = new LevelCollisionGridInfo(
                grid.StartX,
                grid.StartY,
                grid.StartZ,
                grid.SizeX,
                grid.SizeY,
                grid.SizeZ);
            return true;
        }

        info = default;
        return false;
    }

    public static bool TryIsPositionFree(
        int levelId,
        WireVector3 position,
        out bool isFree)
    {
        if (!Grids.TryGetValue(levelId, out var grid) ||
            !grid.TryGetCell(position, out var cellIndex))
        {
            isFree = false;
            return false;
        }

        isFree = grid.Cells[cellIndex] == 1;
        return true;
    }

    public static bool IsSegmentClear(
        int levelId,
        WireVector3 start,
        WireVector3 end,
        float sampleStepMeters,
        float endpointPaddingMeters = 0f)
    {
        if (!Grids.ContainsKey(levelId) ||
            !IsFinite(start) ||
            !IsFinite(end) ||
            !float.IsFinite(sampleStepMeters) ||
            sampleStepMeters <= 0f)
        {
            return true;
        }

        var deltaX = end.X - start.X;
        var deltaY = end.Y - start.Y;
        var deltaZ = end.Z - start.Z;
        var distance = MathF.Sqrt(
            deltaX * deltaX +
            deltaY * deltaY +
            deltaZ * deltaZ);
        if (!float.IsFinite(distance) || distance <= 0.0001f)
        {
            return !TryIsPositionFree(levelId, start, out var free) || free;
        }

        var padding = Math.Clamp(
            endpointPaddingMeters,
            0f,
            MathF.Max(0f, distance * 0.49f));
        var firstDistance = padding;
        var lastDistance = distance - padding;
        var steps = Math.Max(
            1,
            (int)MathF.Ceiling(
                MathF.Max(0f, lastDistance - firstDistance) /
                sampleStepMeters));
        for (var index = 0; index <= steps; index++)
        {
            var along = steps == 0
                ? firstDistance
                : firstDistance +
                  (lastDistance - firstDistance) * index / steps;
            var interpolation = along / distance;
            var sample = new WireVector3(
                start.X + deltaX * interpolation,
                start.Y + deltaY * interpolation,
                start.Z + deltaZ * interpolation);
            if (!TryIsPositionFree(levelId, sample, out var isFree))
            {
                continue;
            }

            if (!isFree)
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyDictionary<int, LevelCollisionGrid> Load()
    {
        var compressed = Convert.FromBase64String(EncodedCatalog);
        using var input = new MemoryStream(compressed, writable: false);
        using var inflater = new ZLibStream(
            input,
            CompressionMode.Decompress,
            leaveOpen: false);
        using var reader = new BinaryReader(
            inflater,
            Encoding.UTF8,
            leaveOpen: false);

        var magic = reader.ReadBytes(8);
        if (!magic.AsSpan().SequenceEqual("BTLWALK1"u8))
        {
            throw new InvalidDataException(
                "Embedded Batla collision catalog has an invalid signature.");
        }

        var count = reader.ReadInt32();
        if (count != 21)
        {
            throw new InvalidDataException(
                $"Embedded Batla collision catalog has {count} levels, expected 21.");
        }

        var grids = new Dictionary<int, LevelCollisionGrid>(count);
        for (var index = 0; index < count; index++)
        {
            var levelId = reader.ReadInt32();
            var startX = reader.ReadSingle();
            var startY = reader.ReadSingle();
            var startZ = reader.ReadSingle();
            var sizeX = reader.ReadInt32();
            var sizeY = reader.ReadInt32();
            var sizeZ = reader.ReadInt32();
            var length = reader.ReadInt32();
            var expectedLength = checked(sizeX * sizeY * sizeZ);
            if (levelId <= 0 ||
                sizeX <= 0 ||
                sizeY <= 0 ||
                sizeZ <= 0 ||
                length != expectedLength)
            {
                throw new InvalidDataException(
                    $"Embedded Batla collision grid {levelId} has invalid dimensions.");
            }

            var cells = reader.ReadBytes(length);
            if (cells.Length != length ||
                cells.Any(value => value is not (0 or 1)))
            {
                throw new InvalidDataException(
                    $"Embedded Batla collision grid {levelId} is truncated or invalid.");
            }

            grids.Add(
                levelId,
                new LevelCollisionGrid(
                    startX,
                    startY,
                    startZ,
                    sizeX,
                    sizeY,
                    sizeZ,
                    cells));
        }

        if (inflater.ReadByte() != -1)
        {
            throw new InvalidDataException(
                "Embedded Batla collision catalog contains trailing data.");
        }

        return grids;
    }

    private static bool IsFinite(WireVector3 value) =>
        float.IsFinite(value.X) &&
        float.IsFinite(value.Y) &&
        float.IsFinite(value.Z);

    private sealed record LevelCollisionGrid(
        float StartX,
        float StartY,
        float StartZ,
        int SizeX,
        int SizeY,
        int SizeZ,
        byte[] Cells)
    {
        public bool TryGetCell(
            WireVector3 position,
            out int cellIndex)
        {
            var x = (int)((position.X - StartX) / CellSize);
            var y = (int)((position.Y - StartY) / CellSize);
            var z = (int)((position.Z - StartZ) / CellSize);
            if (x < 0 || x >= SizeX ||
                y < 0 || y >= SizeY ||
                z < 0 || z >= SizeZ)
            {
                cellIndex = -1;
                return false;
            }

            cellIndex = checked((y * SizeX + x) * SizeZ + z);
            return true;
        }
    }
}

internal readonly record struct LevelCollisionGridInfo(
    float StartX,
    float StartY,
    float StartZ,
    int SizeX,
    int SizeY,
    int SizeZ);
