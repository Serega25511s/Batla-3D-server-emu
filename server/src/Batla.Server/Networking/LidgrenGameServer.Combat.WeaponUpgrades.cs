using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private void TryInterceptEliumProjectile(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        ShootEventMessage railShot,
        double currentServerSeconds)
    {
        if (!WeaponUpgradeRules.CanInterceptElium(
                shooter.RobotClass,
                railShot.ShotType,
                shooter.ActiveUpgradeIds))
        {
            return;
        }

        var candidates = _sessions
            .ToArray()
            .Where(pair =>
                pair.Value.IsInGame &&
                string.Equals(
                    pair.Value.RoomId,
                    shooter.RoomId,
                    StringComparison.Ordinal))
            .SelectMany(pair =>
                pair.Value.ActiveShots
                    .Where(shot =>
                        shot.Value.ShotType == 15 &&
                        currentServerSeconds - shot.Value.ReceivedAtServerSeconds <= 30d)
                    .Select(shot => new EliumProjectileCandidate(
                        pair.Value.NetworkId,
                        shot.Key,
                        shot.Value.ReceivedAtServerSeconds,
                        shot.Value.Origin,
                        shot.Value.Direction,
                        shot.Value.Profile.BulletSpeed)))
            .ToArray();
        if (!WeaponUpgradeRules.TrySelectEliumInterception(
                railShot.Origin,
                railShot.Direction,
                currentServerSeconds,
                candidates,
                out var interception))
        {
            return;
        }

        var ownerPair = _sessions.FirstOrDefault(pair =>
            pair.Value.NetworkId == interception.OwnerNetworkId &&
            string.Equals(
                pair.Value.RoomId,
                shooter.RoomId,
                StringComparison.Ordinal));
        if (ownerPair.Key is null ||
            !ownerPair.Value.ActiveShots.TryGetValue(
                interception.UniqueId,
                out var interceptedShot) ||
            interceptedShot.ShotType != 15 ||
            !ownerPair.Value.ActiveShots.Remove(interception.UniqueId))
        {
            return;
        }

        BroadcastDelayedShootExplosion(
            server,
            shooter.RoomId,
            interception.UniqueId,
            excludedConnection: null,
            NetFlag.DelayedShootExp);
        ApplyInterceptedEliumExplosionDamage(
            server,
            shooterConnection,
            shooter,
            interceptedShot,
            interception.ProjectilePosition);

        logger.LogInformation(
            "Soldier Fazer from {Name} intercepted ELIUM shot {ShotId} owned by network id {OwnerNetworkId} at rail distance {RayDistance}",
            shooter.DisplayName,
            interception.UniqueId,
            interception.OwnerNetworkId,
            interception.RayDistance);
    }

    private void ApplyInterceptedEliumExplosionDamage(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        ActiveShot interceptedShot,
        WireVector3 explosionPosition)
    {
        var radius = interceptedShot.Profile.OuterDamageDistance;
        var radiusSquared = radius * radius;
        if (!float.IsFinite(radius) ||
            radius <= 0f ||
            !float.IsFinite(radiusSquared))
        {
            return;
        }

        foreach (var target in _sessions
                     .ToArray()
                     .Where(pair =>
                         pair.Value.IsInGame &&
                         !pair.Value.IsDead &&
                         string.Equals(
                             pair.Value.RoomId,
                             shooter.RoomId,
                             StringComparison.Ordinal) &&
                         pair.Value.PositionX.HasValue &&
                         pair.Value.PositionY.HasValue &&
                         pair.Value.PositionZ.HasValue)
                     .OrderBy(pair => pair.Value.NetworkId))
        {
            var positionX = target.Value.PositionX!.Value;
            var positionY = target.Value.PositionY!.Value;
            var positionZ = target.Value.PositionZ!.Value;
            if (!float.IsFinite(positionX) ||
                !float.IsFinite(positionY) ||
                !float.IsFinite(positionZ))
            {
                continue;
            }

            var deltaX = positionX - explosionPosition.X;
            var deltaY = positionY - explosionPosition.Y;
            var deltaZ = positionZ - explosionPosition.Z;
            var distanceSquared =
                deltaX * deltaX +
                deltaY * deltaY +
                deltaZ * deltaZ;
            if (!float.IsFinite(distanceSquared) ||
                distanceSquared > radiusSquared ||
                !TryResolveDamage(
                    interceptedShot.Profile,
                    interceptedShot.ShotType,
                    hasTargetRecord: true,
                    isHeadshot: false,
                    out var baseDamage,
                    out var armorPenetrationPercent))
            {
                continue;
            }

            ApplyDamage(
                server,
                shooterConnection,
                shooter,
                target.Value.NetworkId,
                baseDamage,
                armorPenetrationPercent,
                interceptedShot.ShotType,
                isHeadshot: false,
                shotOrigin: explosionPosition,
                shotDirection: interceptedShot.Direction);
        }
    }

    private void BroadcastDelayedShootExplosion(
        NetServer server,
        string roomId,
        string uniqueId,
        NetConnection? excludedConnection,
        NetFlag terminationFlag)
    {
        if (terminationFlag is not (NetFlag.DelayedShootExp or NetFlag.GRDel))
        {
            throw new ArgumentOutOfRangeException(
                nameof(terminationFlag),
                terminationFlag,
                "Unsupported delayed-projectile termination opcode.");
        }

        foreach (var recipient in RoomConnections(roomId))
        {
            if (recipient == excludedConnection)
            {
                continue;
            }

            var outgoing = server.CreateMessage(32);
            outgoing.Write((byte)terminationFlag);
            outgoing.Write(uniqueId);
            server.SendMessage(
                outgoing,
                recipient,
                NetDeliveryMethod.ReliableOrdered,
                0);
        }
    }
}
