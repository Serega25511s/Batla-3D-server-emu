namespace Batla.Server.Networking;

internal static class PassiveUpgradeRules
{
    public const int SoldierLightningPolarizer = 2;
    public const int ScoutFireArrows = 8;
    public const int ScoutGasSprayer = 10;
    public const int SoldierExplosiveTracers = 14;
    public const int TankAmplifiedMagnet = 15;
    public const int SharedEliumInstabilityGenerator = 24;

    public const float RecoveredPolarizerVisualSphereRadius = 1f;

    public static bool IsPolarizer(
        byte robotClass,
        byte shotType,
        IReadOnlySet<int>? activeUpgradeIds) =>
        Has(activeUpgradeIds, SoldierLightningPolarizer) &&
        robotClass == 1 &&
        shotType == 11;

    public static bool IsFireArrows(
        byte robotClass,
        byte shotType,
        IReadOnlySet<int>? activeUpgradeIds) =>
        Has(activeUpgradeIds, ScoutFireArrows) &&
        robotClass == 2 &&
        shotType == 11;

    public static bool IsSprayer(
        byte robotClass,
        byte shotType,
        IReadOnlySet<int>? activeUpgradeIds) =>
        Has(activeUpgradeIds, ScoutGasSprayer) &&
        robotClass == 2 &&
        shotType == 14;

    public static bool IsTracers(
        byte robotClass,
        byte shotType,
        IReadOnlySet<int>? activeUpgradeIds) =>
        Has(activeUpgradeIds, SoldierExplosiveTracers) &&
        robotClass == 1 &&
        shotType == 3;

    public static bool IsAmplifiedMagnet(
        byte robotClass,
        byte shotType,
        IReadOnlySet<int>? activeUpgradeIds) =>
        Has(activeUpgradeIds, TankAmplifiedMagnet) &&
        robotClass == 3 &&
        shotType == 11;

    public static bool IsInstabilityGenerator(
        byte robotClass,
        byte shotType,
        IReadOnlySet<int>? activeUpgradeIds) =>
        Has(activeUpgradeIds, SharedEliumInstabilityGenerator) &&
        robotClass is >= 1 and <= 3 &&
        shotType == 15;

    public static bool AreEnemies(
        int gameMode,
        byte attackerTeam,
        byte victimTeam) =>
        gameMode == 1 ||
        attackerTeam == 0 ||
        victimTeam == 0 ||
        attackerTeam != victimTeam;

    public static short ScaleDamage(short baseDamage, double multiplier)
    {
        if (baseDamage <= 0 ||
            !double.IsFinite(multiplier) ||
            multiplier <= 0d)
        {
            return 0;
        }

        var scaled = Math.Round(
            baseDamage * multiplier,
            MidpointRounding.AwayFromZero);
        return checked((short)Math.Clamp(scaled, 1d, short.MaxValue));
    }

    public static bool TryGetDistanceSquared(
        WireVector3 left,
        WireVector3 right,
        out float distanceSquared)
    {
        distanceSquared = 0f;
        if (!IsFinite(left) || !IsFinite(right))
        {
            return false;
        }

        var offsetX = right.X - left.X;
        var offsetY = right.Y - left.Y;
        var offsetZ = right.Z - left.Z;
        distanceSquared =
            offsetX * offsetX +
            offsetY * offsetY +
            offsetZ * offsetZ;
        return float.IsFinite(distanceSquared);
    }

    public static bool IsInsideRadius(
        WireVector3 center,
        WireVector3 position,
        float radius,
        out float distanceSquared)
    {
        if (!float.IsFinite(radius) ||
            radius <= 0f ||
            !TryGetDistanceSquared(center, position, out distanceSquared))
        {
            distanceSquared = 0f;
            return false;
        }

        var radiusSquared = radius * radius;
        return float.IsFinite(radiusSquared) &&
               distanceSquared <= radiusSquared;
    }

    public static bool TryComputePulledPosition(
        WireVector3 source,
        WireVector3 target,
        float pullDistance,
        float minimumSeparation,
        out WireVector3 pulled)
    {
        pulled = target;
        if (!IsFinite(source) ||
            !IsFinite(target) ||
            !float.IsFinite(pullDistance) ||
            pullDistance <= 0f ||
            !float.IsFinite(minimumSeparation) ||
            minimumSeparation < 0f)
        {
            return false;
        }

        var offsetX = source.X - target.X;
        var offsetY = source.Y - target.Y;
        var offsetZ = source.Z - target.Z;
        var distanceSquared =
            offsetX * offsetX +
            offsetY * offsetY +
            offsetZ * offsetZ;
        if (!float.IsFinite(distanceSquared) || distanceSquared <= 0.000001f)
        {
            return false;
        }

        var distance = MathF.Sqrt(distanceSquared);
        var available = distance - minimumSeparation;
        if (available <= 0f)
        {
            return false;
        }

        var travel = MathF.Min(pullDistance, available);
        var scale = travel / distance;
        pulled = new WireVector3(
            target.X + offsetX * scale,
            target.Y + offsetY * scale,
            target.Z + offsetZ * scale);
        return IsFinite(pulled) &&
               TryGetDistanceSquared(target, pulled, out var movedSquared) &&
               movedSquared > 0.000001f;
    }

    private static bool Has(IReadOnlySet<int>? values, int upgradeId) =>
        values?.Contains(upgradeId) == true;

    private static bool IsFinite(WireVector3 value) =>
        float.IsFinite(value.X) &&
        float.IsFinite(value.Y) &&
        float.IsFinite(value.Z);
}
