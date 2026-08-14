using System.IO.Compression;
using System.Text;

namespace Batla.Server.Networking;

internal static partial class LevelSceneColliderCatalog
{
    private const int DefaultWorldLayerMask = 1;
    private const float IntersectionEpsilon = 0.0000001f;
    private static readonly Lazy<CatalogData> CatalogLoader = new(Load);
    private static CatalogData Catalog => CatalogLoader.Value;

    public static int LevelCount => Catalog.Levels.Count;

    public static int MeshCount => Catalog.Meshes.Length;

    public static IReadOnlyCollection<int> LevelIds =>
        Catalog.Levels.Keys.ToArray();

    public static bool TryGetLevelInfo(
        int levelId,
        out LevelSceneColliderInfo info)
    {
        if (Catalog.Levels.TryGetValue(levelId, out var level))
        {
            var bounds = level.Nodes[0].Bounds;
            info = new LevelSceneColliderInfo(
                level.Instances.Length,
                new WireVector3(
                    bounds.MinimumX,
                    bounds.MinimumY,
                    bounds.MinimumZ),
                new WireVector3(
                    bounds.MaximumX,
                    bounds.MaximumY,
                    bounds.MaximumZ));
            return true;
        }

        info = default;
        return false;
    }

    public static bool IsSegmentClear(
        int levelId,
        WireVector3 start,
        WireVector3 end,
        float endpointPaddingMeters = 0f,
        int layerMask = DefaultWorldLayerMask,
        bool hitBackfaces = true) =>
        !TrySegmentHit(
            levelId,
            start,
            end,
            out _,
            endpointPaddingMeters,
            layerMask,
            hitBackfaces);

    public static bool TrySegmentHit(
        int levelId,
        WireVector3 start,
        WireVector3 end,
        out LevelSceneRaycastHit hit,
        float endpointPaddingMeters = 0f,
        int layerMask = DefaultWorldLayerMask,
        bool hitBackfaces = true)
    {
        hit = default;
        if (!Catalog.Levels.TryGetValue(levelId, out var level) ||
            !IsFinite(start) ||
            !IsFinite(end) ||
            !float.IsFinite(endpointPaddingMeters) ||
            endpointPaddingMeters < 0f ||
            layerMask == 0)
        {
            return false;
        }

        var delta = Subtract(end, start);
        var fullDistance = Length(delta);
        if (!float.IsFinite(fullDistance) || fullDistance <= 0.000001f)
        {
            return false;
        }

        var padding = Math.Clamp(
            endpointPaddingMeters,
            0f,
            fullDistance * 0.499f);
        var paddingFraction = padding / fullDistance;
        var trimmedStart = Add(start, Multiply(delta, paddingFraction));
        var trimmedEnd = Subtract(end, Multiply(delta, paddingFraction));
        var trimmedDelta = Subtract(trimmedEnd, trimmedStart);
        var trimmedDistance = Length(trimmedDelta);

        var bestFraction = 1f;
        var bestInstance = -1;
        var bestTriangle = -1;
        TraverseLevel(
            level,
            nodeIndex: 0,
            trimmedStart,
            trimmedDelta,
            unchecked((uint)layerMask),
            hitBackfaces,
            ref bestFraction,
            ref bestInstance,
            ref bestTriangle);
        if (bestInstance < 0)
        {
            return false;
        }

        var instance = level.Instances[bestInstance];
        hit = new LevelSceneRaycastHit(
            Add(trimmedStart, Multiply(trimmedDelta, bestFraction)),
            padding + trimmedDistance * bestFraction,
            instance.ColliderPathId,
            instance.Layer,
            bestTriangle,
            ResolveWorldNormal(instance, bestTriangle, trimmedDelta));
        return true;
    }

    public static bool TryRaycast(
        int levelId,
        WireVector3 origin,
        WireVector3 direction,
        float maximumDistance,
        out LevelSceneRaycastHit hit,
        int layerMask = DefaultWorldLayerMask,
        bool hitBackfaces = false)
    {
        hit = default;
        if (!IsFinite(direction) ||
            !float.IsFinite(maximumDistance) ||
            maximumDistance <= 0f)
        {
            return false;
        }

        var directionLength = Length(direction);
        if (!float.IsFinite(directionLength) ||
            directionLength <= 0.000001f)
        {
            return false;
        }

        var normalized = Multiply(direction, 1f / directionLength);
        return TrySegmentHit(
            levelId,
            origin,
            Add(origin, Multiply(normalized, maximumDistance)),
            out hit,
            endpointPaddingMeters: 0f,
            layerMask,
            hitBackfaces);
    }

    private static void TraverseLevel(
        SceneLevel level,
        int nodeIndex,
        WireVector3 origin,
        WireVector3 delta,
        uint layerMask,
        bool hitBackfaces,
        ref float bestFraction,
        ref int bestInstance,
        ref int bestTriangle)
    {
        var node = level.Nodes[nodeIndex];
        if (!IntersectsBounds(
                node.Bounds,
                origin,
                delta,
                bestFraction,
                out _))
        {
            return;
        }

        if (!node.IsLeaf)
        {
            var left = level.Nodes[node.Left];
            var right = level.Nodes[node.Right];
            var leftHit = IntersectsBounds(
                left.Bounds,
                origin,
                delta,
                bestFraction,
                out var leftEntry);
            var rightHit = IntersectsBounds(
                right.Bounds,
                origin,
                delta,
                bestFraction,
                out var rightEntry);
            if (leftHit && rightHit)
            {
                if (leftEntry <= rightEntry)
                {
                    TraverseLevel(
                        level,
                        node.Left,
                        origin,
                        delta,
                        layerMask,
                        hitBackfaces,
                        ref bestFraction,
                        ref bestInstance,
                        ref bestTriangle);
                    TraverseLevel(
                        level,
                        node.Right,
                        origin,
                        delta,
                        layerMask,
                        hitBackfaces,
                        ref bestFraction,
                        ref bestInstance,
                        ref bestTriangle);
                }
                else
                {
                    TraverseLevel(
                        level,
                        node.Right,
                        origin,
                        delta,
                        layerMask,
                        hitBackfaces,
                        ref bestFraction,
                        ref bestInstance,
                        ref bestTriangle);
                    TraverseLevel(
                        level,
                        node.Left,
                        origin,
                        delta,
                        layerMask,
                        hitBackfaces,
                        ref bestFraction,
                        ref bestInstance,
                        ref bestTriangle);
                }
            }
            else if (leftHit)
            {
                TraverseLevel(
                    level,
                    node.Left,
                    origin,
                    delta,
                    layerMask,
                    hitBackfaces,
                    ref bestFraction,
                    ref bestInstance,
                    ref bestTriangle);
            }
            else if (rightHit)
            {
                TraverseLevel(
                    level,
                    node.Right,
                    origin,
                    delta,
                    layerMask,
                    hitBackfaces,
                    ref bestFraction,
                    ref bestInstance,
                    ref bestTriangle);
            }

            return;
        }

        var end = node.Start + node.Count;
        for (var instanceIndex = node.Start;
             instanceIndex < end;
             instanceIndex++)
        {
            var instance = level.Instances[instanceIndex];
            if ((layerMask & (1u << instance.Layer)) == 0)
            {
                continue;
            }

            var localOrigin = instance.Inverse.TransformPoint(origin);
            var localDelta = instance.Inverse.TransformVector(delta);
            var mesh = Catalog.Meshes[instance.MeshIndex];
            var candidateTriangle = -1;
            TraverseMesh(
                mesh,
                nodeIndex: 0,
                localOrigin,
                localDelta,
                instance.DeterminantSign,
                hitBackfaces,
                ref bestFraction,
                ref candidateTriangle);
            if (candidateTriangle >= 0)
            {
                bestInstance = instanceIndex;
                bestTriangle = candidateTriangle;
            }
        }
    }

    private static void TraverseMesh(
        SceneMesh mesh,
        int nodeIndex,
        WireVector3 origin,
        WireVector3 delta,
        float determinantSign,
        bool hitBackfaces,
        ref float bestFraction,
        ref int bestTriangle)
    {
        var node = mesh.Nodes[nodeIndex];
        if (!IntersectsBounds(
                node.Bounds,
                origin,
                delta,
                bestFraction,
                out _))
        {
            return;
        }

        if (!node.IsLeaf)
        {
            var left = mesh.Nodes[node.Left];
            var right = mesh.Nodes[node.Right];
            var leftHit = IntersectsBounds(
                left.Bounds,
                origin,
                delta,
                bestFraction,
                out var leftEntry);
            var rightHit = IntersectsBounds(
                right.Bounds,
                origin,
                delta,
                bestFraction,
                out var rightEntry);
            if (leftHit && rightHit)
            {
                if (leftEntry <= rightEntry)
                {
                    TraverseMesh(
                        mesh,
                        node.Left,
                        origin,
                        delta,
                        determinantSign,
                        hitBackfaces,
                        ref bestFraction,
                        ref bestTriangle);
                    TraverseMesh(
                        mesh,
                        node.Right,
                        origin,
                        delta,
                        determinantSign,
                        hitBackfaces,
                        ref bestFraction,
                        ref bestTriangle);
                }
                else
                {
                    TraverseMesh(
                        mesh,
                        node.Right,
                        origin,
                        delta,
                        determinantSign,
                        hitBackfaces,
                        ref bestFraction,
                        ref bestTriangle);
                    TraverseMesh(
                        mesh,
                        node.Left,
                        origin,
                        delta,
                        determinantSign,
                        hitBackfaces,
                        ref bestFraction,
                        ref bestTriangle);
                }
            }
            else if (leftHit)
            {
                TraverseMesh(
                    mesh,
                    node.Left,
                    origin,
                    delta,
                    determinantSign,
                    hitBackfaces,
                    ref bestFraction,
                    ref bestTriangle);
            }
            else if (rightHit)
            {
                TraverseMesh(
                    mesh,
                    node.Right,
                    origin,
                    delta,
                    determinantSign,
                    hitBackfaces,
                    ref bestFraction,
                    ref bestTriangle);
            }

            return;
        }

        var end = node.Start + node.Count;
        for (var triangleIndex = node.Start;
             triangleIndex < end;
             triangleIndex++)
        {
            var triangle = mesh.Triangles[triangleIndex];
            if (!TryIntersectTriangle(
                    origin,
                    delta,
                    mesh.Vertices[triangle.A],
                    mesh.Vertices[triangle.B],
                    mesh.Vertices[triangle.C],
                    determinantSign,
                    hitBackfaces,
                    bestFraction,
                    out var fraction))
            {
                continue;
            }

            bestFraction = fraction;
            bestTriangle = triangleIndex;
        }
    }

    private static WireVector3 ResolveWorldNormal(
        SceneInstance instance,
        int triangleIndex,
        WireVector3 delta)
    {
        var mesh = Catalog.Meshes[instance.MeshIndex];
        if (triangleIndex < 0 || triangleIndex >= mesh.Triangles.Length)
        {
            return default;
        }

        var triangle = mesh.Triangles[triangleIndex];
        var localNormal = Cross(
            Subtract(mesh.Vertices[triangle.B], mesh.Vertices[triangle.A]),
            Subtract(mesh.Vertices[triangle.C], mesh.Vertices[triangle.A]));
        var worldNormal = instance.Inverse.TransformNormal(localNormal);
        var length = Length(worldNormal);
        if (!float.IsFinite(length) || length <= 0.000001f)
        {
            return default;
        }

        worldNormal = new WireVector3(
            worldNormal.X / length,
            worldNormal.Y / length,
            worldNormal.Z / length);
        var facing =
            worldNormal.X * delta.X +
            worldNormal.Y * delta.Y +
            worldNormal.Z * delta.Z;
        return facing > 0f
            ? new WireVector3(-worldNormal.X, -worldNormal.Y, -worldNormal.Z)
            : worldNormal;
    }

    private static bool TryIntersectTriangle(
        WireVector3 origin,
        WireVector3 delta,
        WireVector3 vertexA,
        WireVector3 vertexB,
        WireVector3 vertexC,
        float determinantSign,
        bool hitBackfaces,
        float maximumFraction,
        out float fraction)
    {
        var edge1 = Subtract(vertexB, vertexA);
        var edge2 = Subtract(vertexC, vertexA);
        var p = Cross(delta, edge2);
        var determinant = Dot(edge1, p);
        if (hitBackfaces)
        {
            if (MathF.Abs(determinant) <= IntersectionEpsilon)
            {
                fraction = 0f;
                return false;
            }
        }
        else if (determinant * determinantSign <= IntersectionEpsilon)
        {
            fraction = 0f;
            return false;
        }

        var inverseDeterminant = 1f / determinant;
        var fromA = Subtract(origin, vertexA);
        var u = Dot(fromA, p) * inverseDeterminant;
        if (u < -IntersectionEpsilon || u > 1f + IntersectionEpsilon)
        {
            fraction = 0f;
            return false;
        }

        var q = Cross(fromA, edge1);
        var v = Dot(delta, q) * inverseDeterminant;
        if (v < -IntersectionEpsilon ||
            u + v > 1f + IntersectionEpsilon)
        {
            fraction = 0f;
            return false;
        }

        fraction = Dot(edge2, q) * inverseDeterminant;
        return fraction >= 0f &&
               fraction <= maximumFraction &&
               fraction <= 1f;
    }

    private static bool IntersectsBounds(
        SceneBounds bounds,
        WireVector3 origin,
        WireVector3 delta,
        float maximumFraction,
        out float entryFraction)
    {
        var minimum = 0f;
        var maximum = MathF.Min(1f, maximumFraction);
        if (!IntersectAxis(
                bounds.MinimumX,
                bounds.MaximumX,
                origin.X,
                delta.X,
                ref minimum,
                ref maximum) ||
            !IntersectAxis(
                bounds.MinimumY,
                bounds.MaximumY,
                origin.Y,
                delta.Y,
                ref minimum,
                ref maximum) ||
            !IntersectAxis(
                bounds.MinimumZ,
                bounds.MaximumZ,
                origin.Z,
                delta.Z,
                ref minimum,
                ref maximum))
        {
            entryFraction = 0f;
            return false;
        }

        entryFraction = minimum;
        return maximum >= minimum;
    }

    private static bool IntersectAxis(
        float minimumValue,
        float maximumValue,
        float origin,
        float delta,
        ref float minimumFraction,
        ref float maximumFraction)
    {
        if (MathF.Abs(delta) <= IntersectionEpsilon)
        {
            return origin >= minimumValue - IntersectionEpsilon &&
                   origin <= maximumValue + IntersectionEpsilon;
        }

        var inverse = 1f / delta;
        var first = (minimumValue - origin) * inverse;
        var second = (maximumValue - origin) * inverse;
        if (first > second)
        {
            (first, second) = (second, first);
        }

        minimumFraction = MathF.Max(minimumFraction, first);
        maximumFraction = MathF.Min(maximumFraction, second);
        return maximumFraction >= minimumFraction;
    }

    private static CatalogData Load()
    {
        var encoded = string.Concat(EncodedCatalogChunks);
        var compressed = Convert.FromBase64String(encoded);
        using var input = new MemoryStream(compressed, writable: false);
        using var inflater = new ZLibStream(
            input,
            CompressionMode.Decompress,
            leaveOpen: false);
        using var reader = new BinaryReader(
            inflater,
            Encoding.UTF8,
            leaveOpen: true);

        var magic = reader.ReadBytes(8);
        if (!magic.AsSpan().SequenceEqual("BTLSCEN1"u8))
        {
            throw new InvalidDataException(
                "Embedded Batla scene-collider catalog has an invalid signature.");
        }

        var meshCount = ReadCount(reader, "mesh", maximum: 10_000);
        var meshes = new SceneMesh[meshCount];
        for (var meshIndex = 0; meshIndex < meshCount; meshIndex++)
        {
            var vertexCount = ReadCount(
                reader,
                $"mesh {meshIndex} vertex",
                maximum: 10_000_000);
            var triangleCount = ReadCount(
                reader,
                $"mesh {meshIndex} triangle",
                maximum: 10_000_000);
            var nodeCount = ReadCount(
                reader,
                $"mesh {meshIndex} node",
                maximum: 10_000_000);
            var vertices = new WireVector3[vertexCount];
            for (var index = 0; index < vertices.Length; index++)
            {
                vertices[index] = ReadVector(reader);
                EnsureFinite(vertices[index], $"mesh {meshIndex} vertex");
            }

            var triangles = new SceneTriangle[triangleCount];
            for (var index = 0; index < triangles.Length; index++)
            {
                var triangle = new SceneTriangle(
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32());
                if (triangle.A < 0 || triangle.A >= vertexCount ||
                    triangle.B < 0 || triangle.B >= vertexCount ||
                    triangle.C < 0 || triangle.C >= vertexCount)
                {
                    throw new InvalidDataException(
                        $"Embedded collider mesh {meshIndex} has an invalid triangle.");
                }

                triangles[index] = triangle;
            }

            var nodes = ReadNodes(
                reader,
                nodeCount,
                triangleCount,
                $"mesh {meshIndex}");
            meshes[meshIndex] = new SceneMesh(
                vertices,
                triangles,
                nodes);
        }

        var levelCount = ReadCount(reader, "level", maximum: 100);
        if (levelCount != 21)
        {
            throw new InvalidDataException(
                $"Embedded scene-collider catalog has {levelCount} levels, expected 21.");
        }

        var levels = new Dictionary<int, SceneLevel>(levelCount);
        for (var levelIndex = 0; levelIndex < levelCount; levelIndex++)
        {
            var levelId = reader.ReadInt32();
            var instanceCount = ReadCount(
                reader,
                $"level {levelId} instance",
                maximum: 100_000);
            var nodeCount = ReadCount(
                reader,
                $"level {levelId} node",
                maximum: 100_000);
            var instances = new SceneInstance[instanceCount];
            for (var index = 0; index < instances.Length; index++)
            {
                var meshIndex = reader.ReadInt32();
                var layer = reader.ReadInt32();
                var colliderPathId = reader.ReadInt64();
                var determinantSign = reader.ReadSingle();
                var inverse = new AffineTransform(
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle());
                if (meshIndex < 0 || meshIndex >= meshes.Length ||
                    layer < 0 || layer >= 32 ||
                    colliderPathId <= 0 ||
                    determinantSign is not (-1f or 1f) ||
                    !inverse.IsFinite)
                {
                    throw new InvalidDataException(
                        $"Embedded level {levelId} has an invalid collider instance.");
                }

                instances[index] = new SceneInstance(
                    meshIndex,
                    layer,
                    colliderPathId,
                    determinantSign,
                    inverse);
            }

            var nodes = ReadNodes(
                reader,
                nodeCount,
                instanceCount,
                $"level {levelId}");
            if (levelId <= 0 ||
                !levels.TryAdd(
                    levelId,
                    new SceneLevel(instances, nodes)))
            {
                throw new InvalidDataException(
                    $"Embedded scene-collider level ID {levelId} is invalid or duplicated.");
            }
        }

        if (inflater.ReadByte() != -1)
        {
            throw new InvalidDataException(
                "Embedded scene-collider catalog contains trailing data.");
        }

        return new CatalogData(meshes, levels);
    }

    private static SceneBvhNode[] ReadNodes(
        BinaryReader reader,
        int nodeCount,
        int itemCount,
        string description)
    {
        if (nodeCount <= 0)
        {
            throw new InvalidDataException(
                $"Embedded {description} has no BVH nodes.");
        }

        var nodes = new SceneBvhNode[nodeCount];
        for (var index = 0; index < nodes.Length; index++)
        {
            var bounds = new SceneBounds(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle());
            var node = new SceneBvhNode(
                bounds,
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32());
            if (!bounds.IsValid)
            {
                throw new InvalidDataException(
                    $"Embedded {description} has invalid BVH bounds.");
            }

            nodes[index] = node;
        }

        for (var index = 0; index < nodes.Length; index++)
        {
            var node = nodes[index];
            if (node.IsLeaf)
            {
                if (node.Left != -1 ||
                    node.Right != -1 ||
                    node.Start < 0 ||
                    node.Count <= 0 ||
                    node.Start > itemCount - node.Count)
                {
                    throw new InvalidDataException(
                        $"Embedded {description} has an invalid BVH leaf.");
                }
            }
            else if (node.Left < 0 ||
                     node.Left >= nodes.Length ||
                     node.Right < 0 ||
                     node.Right >= nodes.Length ||
                     node.Start != -1 ||
                     node.Count != 0)
            {
                throw new InvalidDataException(
                    $"Embedded {description} has an invalid BVH branch.");
            }
        }

        return nodes;
    }

    private static int ReadCount(
        BinaryReader reader,
        string description,
        int maximum)
    {
        var value = reader.ReadInt32();
        if (value <= 0 || value > maximum)
        {
            throw new InvalidDataException(
                $"Embedded scene-collider {description} count {value} is invalid.");
        }

        return value;
    }

    private static WireVector3 ReadVector(BinaryReader reader) =>
        new(
            reader.ReadSingle(),
            reader.ReadSingle(),
            reader.ReadSingle());

    private static void EnsureFinite(
        WireVector3 value,
        string description)
    {
        if (!IsFinite(value))
        {
            throw new InvalidDataException(
                $"Embedded {description} is non-finite.");
        }
    }

    private static bool IsFinite(WireVector3 value) =>
        float.IsFinite(value.X) &&
        float.IsFinite(value.Y) &&
        float.IsFinite(value.Z);

    private static WireVector3 Add(
        WireVector3 left,
        WireVector3 right) =>
        new(
            left.X + right.X,
            left.Y + right.Y,
            left.Z + right.Z);

    private static WireVector3 Subtract(
        WireVector3 left,
        WireVector3 right) =>
        new(
            left.X - right.X,
            left.Y - right.Y,
            left.Z - right.Z);

    private static WireVector3 Multiply(
        WireVector3 value,
        float factor) =>
        new(
            value.X * factor,
            value.Y * factor,
            value.Z * factor);

    private static float Dot(
        WireVector3 left,
        WireVector3 right) =>
        left.X * right.X +
        left.Y * right.Y +
        left.Z * right.Z;

    private static WireVector3 Cross(
        WireVector3 left,
        WireVector3 right) =>
        new(
            left.Y * right.Z - left.Z * right.Y,
            left.Z * right.X - left.X * right.Z,
            left.X * right.Y - left.Y * right.X);

    private static float Length(WireVector3 value) =>
        MathF.Sqrt(Dot(value, value));

    private sealed record CatalogData(
        SceneMesh[] Meshes,
        IReadOnlyDictionary<int, SceneLevel> Levels);

    private sealed record SceneMesh(
        WireVector3[] Vertices,
        SceneTriangle[] Triangles,
        SceneBvhNode[] Nodes);

    private sealed record SceneLevel(
        SceneInstance[] Instances,
        SceneBvhNode[] Nodes);

    private readonly record struct SceneTriangle(int A, int B, int C);

    private readonly record struct SceneInstance(
        int MeshIndex,
        int Layer,
        long ColliderPathId,
        float DeterminantSign,
        AffineTransform Inverse);

    private readonly record struct SceneBvhNode(
        SceneBounds Bounds,
        int Left,
        int Right,
        int Start,
        int Count)
    {
        public bool IsLeaf => Count > 0;
    }

    private readonly record struct SceneBounds(
        float MinimumX,
        float MinimumY,
        float MinimumZ,
        float MaximumX,
        float MaximumY,
        float MaximumZ)
    {
        public bool IsValid =>
            float.IsFinite(MinimumX) &&
            float.IsFinite(MinimumY) &&
            float.IsFinite(MinimumZ) &&
            float.IsFinite(MaximumX) &&
            float.IsFinite(MaximumY) &&
            float.IsFinite(MaximumZ) &&
            MinimumX <= MaximumX &&
            MinimumY <= MaximumY &&
            MinimumZ <= MaximumZ;
    }

    private readonly record struct AffineTransform(
        float M00,
        float M01,
        float M02,
        float M03,
        float M10,
        float M11,
        float M12,
        float M13,
        float M20,
        float M21,
        float M22,
        float M23)
    {
        public bool IsFinite =>
            float.IsFinite(M00) &&
            float.IsFinite(M01) &&
            float.IsFinite(M02) &&
            float.IsFinite(M03) &&
            float.IsFinite(M10) &&
            float.IsFinite(M11) &&
            float.IsFinite(M12) &&
            float.IsFinite(M13) &&
            float.IsFinite(M20) &&
            float.IsFinite(M21) &&
            float.IsFinite(M22) &&
            float.IsFinite(M23);

        public WireVector3 TransformNormal(WireVector3 value) =>
            new(
                M00 * value.X + M10 * value.Y + M20 * value.Z,
                M01 * value.X + M11 * value.Y + M21 * value.Z,
                M02 * value.X + M12 * value.Y + M22 * value.Z);

        public WireVector3 TransformPoint(WireVector3 value) =>
            new(
                M00 * value.X + M01 * value.Y + M02 * value.Z + M03,
                M10 * value.X + M11 * value.Y + M12 * value.Z + M13,
                M20 * value.X + M21 * value.Y + M22 * value.Z + M23);

        public WireVector3 TransformVector(WireVector3 value) =>
            new(
                M00 * value.X + M01 * value.Y + M02 * value.Z,
                M10 * value.X + M11 * value.Y + M12 * value.Z,
                M20 * value.X + M21 * value.Y + M22 * value.Z);
    }
}

internal readonly record struct LevelSceneColliderInfo(
    int ColliderCount,
    WireVector3 Minimum,
    WireVector3 Maximum);

internal readonly record struct LevelSceneRaycastHit(
    WireVector3 Position,
    float Distance,
    long ColliderPathId,
    int Layer,
    int TriangleIndex,
    WireVector3 Normal);
