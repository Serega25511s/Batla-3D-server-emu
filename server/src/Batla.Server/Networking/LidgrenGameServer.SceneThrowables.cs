using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private sealed class ActiveSceneThrowable
    {
        public required int OwnerNetworkId { get; init; }

        public required string RoomId { get; init; }

        public required byte ShotType { get; init; }

        public required IReadOnlyList<ThrownProjectileWaypoint> Path { get; init; }

        public required double SpawnedAtServerSeconds { get; init; }

        public required float TotalFlightSeconds { get; init; }

        public required WireVector3 Origin { get; init; }

        public required WireVector3 Direction { get; init; }
    }

    private readonly List<ActiveSceneThrowable> _activeSceneThrowables = [];

    private void ApplySceneThrowableDamage(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        ShootEventMessage shot)
    {
        _ = server;
        _ = shooterConnection;
        var tuning = options.Gameplay.Tuning.SceneThrowables;
        if (!tuning.Enabled ||
            !SceneThrowableCatalog.TryGet(shot.ShotType, shooter.LevelId, out _) ||
            !ThrownProjectileTrajectory.TryGetThrowPower(
                shot.ShotType,
                out var throwPower))
        {
            return;
        }

        if (!TryResolveThrowOrigin(shooter, shot, out var throwOrigin))
        {
            return;
        }

        var path = new List<ThrownProjectileWaypoint>();
        if (!ThrownProjectileTrajectory.TryResolveImpact(
                shooter.LevelId,
                throwOrigin,
                shot.Direction,
                throwPower,
                bounces: !ThrownProjectileTrajectory.StopsOnFirstSurface(
                    shot.ShotType),
                path,
                out _,
                out var flightSeconds) ||
            path.Count < 2)
        {
            return;
        }

        _activeSceneThrowables.Add(new ActiveSceneThrowable
        {
            OwnerNetworkId = shooter.NetworkId,
            RoomId = shooter.RoomId,
            ShotType = shot.ShotType,
            Path = path,
            SpawnedAtServerSeconds = _gameClock.Elapsed.TotalSeconds,
            TotalFlightSeconds = flightSeconds,
            Origin = shot.Origin,
            Direction = shot.Direction
        });
    }

    private void TickSceneThrowables(NetServer server)
    {
        if (_activeSceneThrowables.Count == 0)
        {
            return;
        }

        var tuning = options.Gameplay.Tuning.SceneThrowables;
        var radius = ThrownProjectileTrajectory.ProximityRadiusMeters;
        var now = _gameClock.Elapsed.TotalSeconds;

        for (var index = _activeSceneThrowables.Count - 1; index >= 0; index--)
        {
            var throwable = _activeSceneThrowables[index];
            var elapsed = (float)(now - throwable.SpawnedAtServerSeconds);
            var position = ThrownProjectileSampling.Sample(
                throwable.Path,
                elapsed);

            var victim = FindSceneThrowableVictim(throwable, position, radius);
            if (victim is not null)
            {
                _activeSceneThrowables.RemoveAt(index);
                if (TryGetRoomConnection(victim, out _) &&
                    TryFindConnectionByNetworkId(
                        throwable.RoomId,
                        throwable.OwnerNetworkId,
                        out var ownerConnection,
                        out var owner))
                {
                    ApplyDamage(
                        server,
                        ownerConnection,
                        owner,
                        victim.NetworkId,
                        tuning.DamagePerHit,
                        armorPenetrationPercent: 0,
                        throwable.ShotType,
                        isHeadshot: false,
                        shotOrigin: throwable.Origin,
                        shotDirection: throwable.Direction);
                }

                continue;
            }

            if (elapsed >
                throwable.TotalFlightSeconds + tuning.RestingLingerSeconds)
            {
                _activeSceneThrowables.RemoveAt(index);
            }
        }
    }

    private PlayerSession? FindSceneThrowableVictim(
        ActiveSceneThrowable throwable,
        WireVector3 position,
        float radius)
    {
        foreach (var candidate in _sessions.ConnectionsInRoom(throwable.RoomId))
        {
            if (!_sessions.TryGetValue(candidate, out var session) ||
                session.NetworkId == throwable.OwnerNetworkId ||
                !session.IsInGame ||
                session.IsDead ||
                !string.Equals(
                    session.RoomId,
                    throwable.RoomId,
                    StringComparison.Ordinal) ||
                session.PositionX is not { } positionX ||
                session.PositionY is not { } positionY ||
                session.PositionZ is not { } positionZ)
            {
                continue;
            }

            var dx = positionX - position.X;
            var dy = positionY +
                ThrownProjectileTrajectory.ProximityAnchorHeightMeters -
                position.Y;
            var dz = positionZ - position.Z;
            if ((dx * dx) + (dy * dy) + (dz * dz) <= radius * radius)
            {
                return session;
            }
        }

        return null;
    }

    private bool TryFindConnectionByNetworkId(
        string roomId,
        int networkId,
        out NetConnection connection,
        out PlayerSession session)
    {
        foreach (var candidate in _sessions.ConnectionsInRoom(roomId))
        {
            if (_sessions.TryGetValue(candidate, out var found) &&
                found.NetworkId == networkId)
            {
                connection = candidate;
                session = found;
                return true;
            }
        }

        connection = null!;
        session = null!;
        return false;
    }

    private bool TryResolveThrowOrigin(
        PlayerSession shooter,
        ShootEventMessage shot,
        out WireVector3 origin)
    {
        if (TryResolveHistoricalPose(
                shooter,
                shooter,
                shot.ShotTime,
                GetSessionTime(shooter),
                out var historical) == HistoricalPoseResult.Valid)
        {
            origin = historical;
            return true;
        }

        if (shooter.PositionX is { } x &&
            shooter.PositionY is { } y &&
            shooter.PositionZ is { } z)
        {
            origin = new WireVector3(x, y, z);
            return true;
        }

        origin = default;
        return false;
    }
}
