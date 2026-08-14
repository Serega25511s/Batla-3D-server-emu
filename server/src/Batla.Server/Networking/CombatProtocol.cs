using Lidgren.Network;

namespace Batla.Server.Networking;

internal static class CombatProtocol
{
    public const byte ExactDelayedDamageVersion = 1;

    private static readonly HashSet<byte> CommonTrackedTypes =
    [
        5, 10, 13, 14, 15, 50, 51, 52, 53, 54, 55, 150, 152
    ];

    public const byte StreamWeaponShotType = 12;

    public static bool HasRandomSeed(byte robotClass, byte shotType) =>
        shotType is 1 or 3 || (robotClass == 3 && shotType == 14);

    public static bool TryGetDirectReachMeters(
        byte shotType,
        WeaponDamageProfile profile,
        out float reachMeters)
    {
        reachMeters = 0f;
        if (shotType != StreamWeaponShotType)
        {
            return false;
        }

        var reach = profile.FullDamageDistance;
        if (!float.IsFinite(reach) || reach <= 0f)
        {
            return false;
        }

        reachMeters = reach;
        return true;
    }

    public static bool HasWireUniqueId(byte robotClass, byte shotType) =>
        CommonTrackedTypes.Contains(shotType) ||
        (robotClass == 2 && shotType is 1 or 11) ||
        (robotClass == 3 && shotType is 1 or 7 or 11);

    public static bool UsesDelayedImpact(byte robotClass, byte shotType)
    {
        if (HandGrenadeCatalog.TryGet(shotType, out var grenade))
        {
            return grenade.ReportsDelayedImpact;
        }

        if (shotType is 53 or 54)
        {
            return false;
        }

        return HasWireUniqueId(robotClass, shotType) &&
               !(robotClass == 3 && shotType is 10 or 11);
    }

    public static int ExpectedDelayedImpactReports(byte robotClass, byte shotType) =>
        robotClass == 3 && shotType == 14 ? 16 : 1;

    public static int ExpectedDelayedImpactReports(
        byte robotClass,
        byte shotType,
        WeaponDamageProfile profile) =>
        robotClass == 3 && shotType == 14
            ? Math.Max(1, (int)profile.ProjectilesPerShot)
            : 1;

    public static bool IsValidPhysicalImpactAge(
        byte shotType,
        float localAgeSeconds,
        double serverAgeSeconds,
        double networkToleranceSeconds) =>
        shotType is 14 or 50 &&
        float.IsFinite(localAgeSeconds) &&
        localAgeSeconds >= 0f &&
        localAgeSeconds <= 30f &&
        double.IsFinite(serverAgeSeconds) &&
        serverAgeSeconds >= 0d &&
        localAgeSeconds <= serverAgeSeconds + networkToleranceSeconds;

    public static ShootEventMessage ReadShootEvent(NetIncomingMessage message, byte robotClass)
    {
        var shotTime = message.ReadFloat();
        var shotType = message.ReadByte();
        var origin = ReadVector(message);
        var direction = ReadVector(message);
        int? randomSeed = HasRandomSeed(robotClass, shotType) ? message.ReadInt32() : null;
        var uniqueId = HasWireUniqueId(robotClass, shotType) ? message.ReadString() : string.Empty;
        var hitCount = message.ReadByte();
        var hits = new ShootHit[hitCount];

        for (var index = 0; index < hitCount; index++)
        {
            var hitNumber = message.ReadByte();
            var objectType = message.ReadByte();
            hits[index] = objectType switch
            {
                0 or 5 => new ShootHit(
                    hitNumber,
                    objectType,
                    message.ReadInt32(),
                    message.ReadFloat(),
                    string.Empty),
                1 => new ShootHit(
                    hitNumber,
                    objectType,
                    0,
                    0f,
                    message.ReadString()),
                2 => new ShootHit(
                    hitNumber,
                    objectType,
                    0,
                    0f,
                    string.Empty),
                _ => throw new InvalidDataException($"Unsupported shoot-hit object type {objectType}.")
            };
        }

        EnsureFullyRead(message, NetFlag.ShootEvent);
        return new ShootEventMessage(
            shotTime,
            shotType,
            origin,
            direction,
            randomSeed,
            uniqueId,
            hits);
    }

    public static DelayedRicochetMessage ReadDelayedRicochet(NetIncomingMessage message)
    {
        var result = new DelayedRicochetMessage(
            message.ReadString(),
            message.ReadFloat(),
            ReadVector(message),
            ReadVector(message));
        EnsureFullyRead(message, NetFlag.DelayedShootRicochet);
        return result;
    }

    public static DelayedDamageMessage ReadDelayedDamage(NetIncomingMessage message)
    {
        var uniqueId = message.ReadString();
        var collisionTime = message.ReadFloat();
        var targetCount = message.ReadByte();
        var remainingBytes = message.LengthBytes - message.PositionInBytes;
        var targetStride = targetCount == 0
            ? 8
            : remainingBytes / targetCount;
        if (remainingBytes != targetCount * targetStride || targetStride is not (8 or 9))
        {
            throw new InvalidDataException(
                $"Opcode {(byte)NetFlag.DelayedShootDamage} has invalid target payload length {remainingBytes} " +
                $"for {targetCount} targets.");
        }

        var hasHeadshotFlags = targetStride == 9;
        var targets = new DelayedDamageTarget[targetCount];
        for (var index = 0; index < targetCount; index++)
        {
            targets[index] = new DelayedDamageTarget(
                message.ReadInt32(),
                message.ReadFloat(),
                hasHeadshotFlags && message.ReadByte() != 0);
        }

        EnsureFullyRead(message, NetFlag.DelayedShootDamage);
        return new DelayedDamageMessage(
            uniqueId,
            collisionTime,
            ImpactPosition: null,
            Targets: targets);
    }

    public static DelayedDamageMessage ReadExactDelayedDamageV1(
        NetIncomingMessage message)
    {
        var version = message.ReadByte();
        if (version != ExactDelayedDamageVersion)
        {
            throw new InvalidDataException(
                $"Opcode {(byte)NetFlag.DelayedShootDamageExactV1} has unsupported version {version}.");
        }

        var uniqueId = message.ReadString();
        var collisionTime = message.ReadFloat();
        var impactPosition = ReadVector(message);
        if (string.IsNullOrWhiteSpace(uniqueId) ||
            !float.IsFinite(collisionTime) ||
            !IsFiniteVector(impactPosition))
        {
            throw new InvalidDataException(
                $"Opcode {(byte)NetFlag.DelayedShootDamageExactV1} contains an empty id or non-finite time/impact position.");
        }

        var targetCount = message.ReadByte();
        var remainingBytes = message.LengthBytes - message.PositionInBytes;
        const int targetStride = 9;
        if (remainingBytes != targetCount * targetStride)
        {
            throw new InvalidDataException(
                $"Opcode {(byte)NetFlag.DelayedShootDamageExactV1} has invalid target payload length {remainingBytes} " +
                $"for {targetCount} targets; expected a fixed {targetStride}-byte stride.");
        }

        var targets = new DelayedDamageTarget[targetCount];
        for (var index = 0; index < targetCount; index++)
        {
            var networkId = message.ReadInt32();
            var snapshotTime = message.ReadFloat();
            var flags = message.ReadByte();
            if (!float.IsFinite(snapshotTime) || (flags & ~1) != 0)
            {
                throw new InvalidDataException(
                    $"Opcode {(byte)NetFlag.DelayedShootDamageExactV1} target {index} " +
                    "contains a non-finite snapshot or unknown flag bits.");
            }

            targets[index] = new DelayedDamageTarget(
                networkId,
                snapshotTime,
                IsHeadshot: (flags & 1) != 0);
        }

        EnsureFullyRead(message, NetFlag.DelayedShootDamageExactV1);
        return new DelayedDamageMessage(
            uniqueId,
            collisionTime,
            impactPosition,
            targets);
    }

    public static UserSnapshotMessage ReadUserSnapshot(NetIncomingMessage message)
    {
        var tick = message.ReadInt32();
        var inputState = message.ReadByte();
        var view = ReadVector(message);
        if (!IsFiniteVector(view))
        {
            throw new InvalidDataException(
                $"Opcode {(byte)NetFlag.UserSnapshot} contains a non-finite view vector.");
        }

        var pickupCount = message.ReadByte();
        var pickupClaims = new UserSnapshotPickupClaim[pickupCount];
        for (var index = 0; index < pickupCount; index++)
        {
            pickupClaims[index] = new UserSnapshotPickupClaim(
                message.ReadInt32(),
                message.ReadInt32(),
                message.ReadInt32());
        }

        var trailingBytes = message.LengthBytes - message.PositionInBytes;
        WireVector3? position = trailingBytes switch
        {
            0 => null,
            12 => ReadVector(message),
            _ => throw new InvalidDataException(
                $"Opcode {(byte)NetFlag.UserSnapshot} has invalid trailing payload length {trailingBytes}; " +
                "expected a legacy empty tail or one Vector3 position.")
        };
        if (position is { } value &&
            (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z)))
        {
            throw new InvalidDataException(
                $"Opcode {(byte)NetFlag.UserSnapshot} contains a non-finite world position.");
        }

        EnsureFullyRead(message, NetFlag.UserSnapshot);
        return new UserSnapshotMessage(tick, inputState, view, pickupClaims, position);
    }

    private static WireVector3 ReadVector(NetIncomingMessage message) =>
        new(message.ReadFloat(), message.ReadFloat(), message.ReadFloat());

    private static bool IsFiniteVector(WireVector3 value) =>
        float.IsFinite(value.X) &&
        float.IsFinite(value.Y) &&
        float.IsFinite(value.Z);

    private static void EnsureFullyRead(NetIncomingMessage message, NetFlag opcode)
    {
        if (message.PositionInBytes != message.LengthBytes)
        {
            throw new InvalidDataException(
                $"Opcode {(byte)opcode} has {message.LengthBytes - message.PositionInBytes} trailing bytes.");
        }
    }
}

internal readonly record struct WireVector3(float X, float Y, float Z);

internal sealed record ShootEventMessage(
    float ShotTime,
    byte ShotType,
    WireVector3 Origin,
    WireVector3 Direction,
    int? RandomSeed,
    string UniqueId,
    IReadOnlyList<ShootHit> Hits);

internal readonly record struct ShootHit(
    byte HitNumber,
    byte ObjectType,
    int TargetNetworkId,
    float TargetSnapshotTime,
    string MineId);

internal sealed record DelayedRicochetMessage(
    string UniqueId,
    float Time,
    WireVector3 Position,
    WireVector3 Direction);

internal sealed record DelayedDamageMessage(
    string UniqueId,
    float CollisionTime,
    WireVector3? ImpactPosition,
    IReadOnlyList<DelayedDamageTarget> Targets);

internal readonly record struct DelayedDamageTarget(
    int NetworkId,
    float SnapshotTime,
    bool IsHeadshot);

internal sealed record UserSnapshotMessage(
    int Tick,
    byte InputState,
    WireVector3 View,
    IReadOnlyList<UserSnapshotPickupClaim> PickupClaims,
    WireVector3? Position);

internal readonly record struct UserSnapshotPickupClaim(
    int ObjectId,
    int PreviousTick,
    int CurrentTick);
