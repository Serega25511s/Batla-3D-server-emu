using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private PlayerSession RegisterEnemyKillForSecondMachineGun(
        PlayerSession session,
        out bool activated)
    {
        activated = false;
        if (!options.Gameplay.SecondMachineGun.Enabled ||
            session.SecondMachineGunActive)
        {
            return session;
        }

        var enemyKillsThisLife = session.EnemyKillsThisLife == int.MaxValue
            ? int.MaxValue
            : session.EnemyKillsThisLife + 1;
        activated =
            enemyKillsThisLife >=
            options.Gameplay.SecondMachineGun.EnemyKillsPerLifeToActivate;
        return session with
        {
            EnemyKillsThisLife = enemyKillsThisLife,
            SecondMachineGunActive = activated
        };
    }

    private static PlayerSession ResetSecondMachineGun(PlayerSession session) =>
        session with
        {
            EnemyKillsThisLife = 0,
            SecondMachineGunActive = false
        };

    private void BroadcastSecondMachineGunActivated(
        NetServer server,
        PlayerSession session)
    {
        foreach (var connection in ActiveRoomConnections(session.RoomId))
        {
            var outgoing = server.CreateMessage(5);
            outgoing.Write((byte)NetFlag.TwoMachingun);
            outgoing.Write(session.NetworkId);
            server.SendMessage(
                outgoing,
                connection,
                NetDeliveryMethod.ReliableOrdered,
                0);
        }
    }
}
