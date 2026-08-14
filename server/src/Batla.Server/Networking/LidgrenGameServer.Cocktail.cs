using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private void ApplyCocktailIgnition(
        NetServer server,
        NetConnection shooterConnection,
        PlayerSession shooter,
        ShootEventMessage shot)
    {
        var tuning = options.Gameplay.Tuning.Cocktail;
        if (!tuning.Enabled ||
            shot.ShotType != CocktailShotType ||
            !ThrownProjectileTrajectory.TryGetThrowPower(
                shot.ShotType,
                out var throwPower) ||
            !TryResolveThrowOrigin(shooter, shot, out var throwOrigin))
        {
            return;
        }

        if (!ThrownProjectileTrajectory.TryResolveImpact(
                shooter.LevelId,
                throwOrigin,
                shot.Direction,
                throwPower,
                bounces: !ThrownProjectileTrajectory.StopsOnFirstSurface(
                    shot.ShotType),
                out var impact,
                out var flightSeconds))
        {
            return;
        }

        _pendingCocktails.Add(new PendingCocktail
        {
            ShooterConnection = shooterConnection,
            ShooterNetworkId = shooter.NetworkId,
            RoomId = shooter.RoomId,
            Impact = impact,
            Origin = shot.Origin,
            Direction = shot.Direction,
            DetonatesAtServerSeconds =
                _gameClock.Elapsed.TotalSeconds + flightSeconds
        });
    }

    private const byte CocktailShotType = 55;

    private sealed class PendingCocktail
    {
        public required NetConnection ShooterConnection { get; init; }

        public required int ShooterNetworkId { get; init; }

        public required string RoomId { get; init; }

        public required WireVector3 Impact { get; init; }

        public required WireVector3 Origin { get; init; }

        public required WireVector3 Direction { get; init; }

        public required double DetonatesAtServerSeconds { get; init; }
    }

    private readonly List<PendingCocktail> _pendingCocktails = [];

    private void TickCocktails(NetServer server)
    {
        if (_pendingCocktails.Count == 0)
        {
            return;
        }

        var tuning = options.Gameplay.Tuning.Cocktail;
        var now = _gameClock.Elapsed.TotalSeconds;
        for (var index = _pendingCocktails.Count - 1; index >= 0; index--)
        {
            var pending = _pendingCocktails[index];
            if (pending.DetonatesAtServerSeconds > now)
            {
                continue;
            }

            _pendingCocktails.RemoveAt(index);
            if (!TryFindConnectionByNetworkId(
                    pending.RoomId,
                    pending.ShooterNetworkId,
                    out _,
                    out var shooter))
            {
                continue;
            }

            var ignited = 0;
            var radiusSquared =
                tuning.IgnitionRadiusMeters * tuning.IgnitionRadiusMeters;
            foreach (var candidate in _sessions.ConnectionsInRoom(pending.RoomId))
            {
                if (ignited >= tuning.MaximumTargets)
                {
                    break;
                }

                if (!_sessions.TryGetValue(candidate, out var session) ||
                    !session.IsInGame ||
                    session.IsDead ||
                    !string.Equals(
                        session.RoomId,
                        pending.RoomId,
                        StringComparison.Ordinal) ||
                    session.PositionX is not { } positionX ||
                    session.PositionY is not { } positionY ||
                    session.PositionZ is not { } positionZ)
                {
                    continue;
                }

                var dx = positionX - pending.Impact.X;
                var dy = positionY +
                    ThrownProjectileTrajectory.ProximityAnchorHeightMeters -
                    pending.Impact.Y;
                var dz = positionZ - pending.Impact.Z;
                if ((dx * dx) + (dy * dy) + (dz * dz) > radiusSquared)
                {
                    continue;
                }

                ignited++;
                IgniteActor(
                    server,
                    pending.ShooterConnection,
                    shooter,
                    session,
                    pending.Origin,
                    pending.Direction,
                    tuning);
            }
        }
    }
}
