using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private const double OutOfBoundsSpawnGraceSeconds = 1d;

    private void ApplyOutOfBoundsDeath(
        NetServer server,
        NetConnection victimConnection,
        PlayerSession victimSnapshot,
        WireVector3 reportedPosition)
    {
        if (!_sessions.TryGetValue(victimConnection, out var victim) ||
            victim.NetworkId != victimSnapshot.NetworkId ||
            !victim.IsInGame ||
            victim.IsDead ||
            !string.Equals(
                victim.RoomId,
                victimSnapshot.RoomId,
                StringComparison.Ordinal))
        {
            return;
        }

        victim = victim with
        {
            Health = 0,
            IsDead = true,
            Deaths = SaturatingIncrement(victim.Deaths),
            CurrentShootingState = 0
        };
        victim = ResetSecondMachineGun(victim);
        victim = ResetScoutShieldState(server, victimConnection, victim);
        _sessions[victimConnection] = victim;

        RemoveActorStatuses(victim, server, broadcast: false);
        RemoveOwnedMines(server, victimConnection, victim, broadcast: true);
        HandleTankModuleOwnerDeath(server, victim);
        GetRoomRuntime(victim).CombatDroids.Remove(victim.NetworkId);
        ReturnCarriedFlag(server, victim, forcedReturnCue: true);

        BroadcastPlayerVitals(server, victim, causeFlag: 1);
        BroadcastUsersStats(server, victim.RoomId);
        BroadcastDeath(
            server,
            victim.NetworkId,
            victim,
            shotType: 0,
            impactPosition: default);

        logger.LogInformation(
            "UDP player {Victim} crossed level {LevelId} death plane at " +
            "({X:F3},{Y:F3},{Z:F3}); registered environmental death without frag",
            victim.DisplayName,
            victim.LevelId,
            reportedPosition.X,
            reportedPosition.Y,
            reportedPosition.Z);
    }
}
