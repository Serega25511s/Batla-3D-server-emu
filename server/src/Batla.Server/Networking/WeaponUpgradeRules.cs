namespace Batla.Server.Networking;

internal static class WeaponUpgradeRules
{
    public const int SoldierEliumFazer = 7;
    public const int ScoutProjectileAccelerant = 18;
    public const int TankEmpCoil = 19;
    public const int SoldierRocketNitro = 20;
    public const int ScoutDiscoAccelerator = 21;

    public const float EliumInterceptionRadius = 0.5f;

    public const int SoldierFlashHider = 12;

    public const int ScoutShotgunRicochet = 3;

    public static int GetHitscanRaySegments(
        byte robotClass,
        byte runtimeShotType,
        IReadOnlySet<int>? activeUpgradeIds)
    {
        if (activeUpgradeIds is null || activeUpgradeIds.Count == 0)
        {
            return 1;
        }

        if (robotClass == 1 &&
            runtimeShotType == 1 &&
            activeUpgradeIds.Contains(SoldierFlashHider))
        {
            return 2;
        }

        if (robotClass == 2 &&
            runtimeShotType == 3 &&
            activeUpgradeIds.Contains(ScoutShotgunRicochet))
        {
            return 2;
        }

        return 1;
    }

    public const float HitscanLevelTraceMeters = 300f;

    public static WireVector3 Reflect(WireVector3 direction, WireVector3 normal)
    {
        var projection =
            (direction.X * normal.X) +
            (direction.Y * normal.Y) +
            (direction.Z * normal.Z);
        return new WireVector3(
            direction.X - (2f * projection * normal.X),
            direction.Y - (2f * projection * normal.Y),
            direction.Z - (2f * projection * normal.Z));
    }

    public static bool CanInterceptElium(
        byte robotClass,
        byte runtimeShotType,
        IReadOnlySet<int>? activeUpgradeIds) =>
        robotClass == 1 &&
        runtimeShotType == 7 &&
        activeUpgradeIds?.Contains(SoldierEliumFazer) == true;

    public static bool TrySelectEliumInterception(
        WireVector3 railOrigin,
        WireVector3 railDirection,
        double currentServerSeconds,
        IEnumerable<EliumProjectileCandidate> candidates,
        out EliumInterception interception)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        interception = default;
        if (!double.IsFinite(currentServerSeconds))
        {
            return false;
        }

        var found = false;
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate.UniqueId) ||
                !TryGetProjectilePosition(
                    candidate.Origin,
                    candidate.Direction,
                    currentServerSeconds - candidate.LaunchedAtServerSeconds,
                    candidate.BulletSpeed,
                    out var projectilePosition) ||
                !TryGetForwardRaySphereIntersectionDistance(
                    railOrigin,
                    railDirection,
                    projectilePosition,
                    EliumInterceptionRadius,
                    out var rayDistance))
            {
                continue;
            }

            var next = new EliumInterception(
                candidate.OwnerNetworkId,
                candidate.UniqueId,
                projectilePosition,
                rayDistance);
            if (!found || CompareInterceptions(next, interception) < 0)
            {
                interception = next;
                found = true;
            }
        }

        return found;
    }

    public static bool TryGetProjectilePosition(
        WireVector3 origin,
        WireVector3 direction,
        double elapsedSeconds,
        float bulletSpeed,
        out WireVector3 position)
    {
        position = default;
        if (!IsFinite(origin) ||
            !double.IsFinite(elapsedSeconds) ||
            elapsedSeconds <= 0d ||
            !float.IsFinite(bulletSpeed) ||
            bulletSpeed <= 0f ||
            !TryNormalize(direction, out var normalizedDirection))
        {
            return false;
        }

        var distance = (float)elapsedSeconds * bulletSpeed;
        if (!float.IsFinite(distance))
        {
            return false;
        }

        position = new WireVector3(
            origin.X + normalizedDirection.X * distance,
            origin.Y + normalizedDirection.Y * distance,
            origin.Z + normalizedDirection.Z * distance);
        return IsFinite(position);
    }

    public static bool TryGetForwardRaySphereIntersectionDistance(
        WireVector3 rayOrigin,
        WireVector3 rayDirection,
        WireVector3 sphereCenter,
        float sphereRadius,
        out float intersectionDistance)
    {
        intersectionDistance = 0f;
        if (!IsFinite(rayOrigin) ||
            !IsFinite(sphereCenter) ||
            !float.IsFinite(sphereRadius) ||
            sphereRadius < 0f ||
            !TryNormalize(rayDirection, out var normalizedDirection))
        {
            return false;
        }

        var offsetX = sphereCenter.X - rayOrigin.X;
        var offsetY = sphereCenter.Y - rayOrigin.Y;
        var offsetZ = sphereCenter.Z - rayOrigin.Z;
        var projection =
            offsetX * normalizedDirection.X +
            offsetY * normalizedDirection.Y +
            offsetZ * normalizedDirection.Z;
        var offsetLengthSquared =
            offsetX * offsetX +
            offsetY * offsetY +
            offsetZ * offsetZ;
        var perpendicularSquared = MathF.Max(
            0f,
            offsetLengthSquared - projection * projection);
        var radiusSquared = sphereRadius * sphereRadius;
        if (!float.IsFinite(perpendicularSquared) ||
            perpendicularSquared > radiusSquared)
        {
            return false;
        }

        var currentDistanceSquared = offsetLengthSquared;
        var nextOffsetX = offsetX - normalizedDirection.X;
        var nextOffsetY = offsetY - normalizedDirection.Y;
        var nextOffsetZ = offsetZ - normalizedDirection.Z;
        var nextDistanceSquared =
            nextOffsetX * nextOffsetX +
            nextOffsetY * nextOffsetY +
            nextOffsetZ * nextOffsetZ;
        if (!float.IsFinite(nextDistanceSquared) ||
            nextDistanceSquared > currentDistanceSquared)
        {
            return false;
        }

        var halfChord = MathF.Sqrt(MathF.Max(0f, radiusSquared - perpendicularSquared));
        var farIntersection = projection + halfChord;
        if (!float.IsFinite(farIntersection) || farIntersection < 0f)
        {
            return false;
        }

        intersectionDistance = MathF.Max(0f, projection - halfChord);
        return float.IsFinite(intersectionDistance);
    }

    public static WeaponDamageProfile ApplyToProfile(
        byte robotClass,
        byte runtimeShotType,
        WeaponDamageProfile profile,
        IReadOnlySet<int>? activeUpgradeIds)
    {
        if (activeUpgradeIds is null || activeUpgradeIds.Count == 0)
        {
            return profile;
        }

        var bulletSpeed = profile.BulletSpeed;
        var ricochetCount = profile.RicochetCount;

        if (robotClass == 2 &&
            runtimeShotType == 1 &&
            activeUpgradeIds.Contains(ScoutProjectileAccelerant))
        {
            bulletSpeed *= 1.2f;
        }
        else if (robotClass == 3 &&
                 runtimeShotType == 7 &&
                 activeUpgradeIds.Contains(TankEmpCoil))
        {
            bulletSpeed *= 2f;
        }
        else if (robotClass == 1 &&
                 runtimeShotType == 5 &&
                 activeUpgradeIds.Contains(SoldierRocketNitro))
        {
            bulletSpeed *= 1.1f;
        }

        if (robotClass == 2 &&
            runtimeShotType == 10 &&
            activeUpgradeIds.Contains(ScoutDiscoAccelerator))
        {
            ricochetCount = checked((byte)(ricochetCount + 1));
        }

        return profile with
        {
            BulletSpeed = bulletSpeed,
            RicochetCount = ricochetCount
        };
    }

    private static int CompareInterceptions(
        EliumInterception left,
        EliumInterception right)
    {
        var distanceComparison = left.RayDistance.CompareTo(right.RayDistance);
        if (distanceComparison != 0)
        {
            return distanceComparison;
        }

        var ownerComparison = left.OwnerNetworkId.CompareTo(right.OwnerNetworkId);
        return ownerComparison != 0
            ? ownerComparison
            : StringComparer.Ordinal.Compare(left.UniqueId, right.UniqueId);
    }

    private static bool TryNormalize(
        WireVector3 value,
        out WireVector3 normalized)
    {
        normalized = default;
        if (!IsFinite(value))
        {
            return false;
        }

        var lengthSquared =
            value.X * value.X +
            value.Y * value.Y +
            value.Z * value.Z;
        if (!float.IsFinite(lengthSquared) || lengthSquared < 0.0001f)
        {
            return false;
        }

        var inverseLength = 1f / MathF.Sqrt(lengthSquared);
        normalized = new WireVector3(
            value.X * inverseLength,
            value.Y * inverseLength,
            value.Z * inverseLength);
        return IsFinite(normalized);
    }

    private static bool IsFinite(WireVector3 value) =>
        float.IsFinite(value.X) &&
        float.IsFinite(value.Y) &&
        float.IsFinite(value.Z);
}

internal readonly record struct EliumProjectileCandidate(
    int OwnerNetworkId,
    string UniqueId,
    double LaunchedAtServerSeconds,
    WireVector3 Origin,
    WireVector3 Direction,
    float BulletSpeed);

internal readonly record struct EliumInterception(
    int OwnerNetworkId,
    string UniqueId,
    WireVector3 ProjectilePosition,
    float RayDistance);
