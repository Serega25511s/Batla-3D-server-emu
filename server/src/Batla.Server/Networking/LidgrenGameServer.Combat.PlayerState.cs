using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private void HandleWeaponChange(NetServer server, NetIncomingMessage message)
    {
        if (!_sessions.TryGetValue(message.SenderConnection, out var session))
        {
            return;
        }

        var weapon = message.ReadByte();
        EnsureNoTrailingBytes(message, NetFlag.WeaponChange);
        if (!session.OwnedWeapons.Contains(weapon) ||
            !WeaponAmmoCatalog.TryGetProfile(session.RobotClass, weapon, out _))
        {
            logger.LogDebug(
                "Rejected unowned weapon {WeaponId} selection from {Name}",
                weapon,
                session.DisplayName);
            return;
        }

        session = session with { CurrentWeapon = weapon };
        _sessions[message.SenderConnection] = session;

        foreach (var recipient in OtherPlayers(
                     message.SenderConnection,
                     session.RoomId))
        {
            var outgoing = server.CreateMessage(8);
            outgoing.Write((byte)NetFlag.WeaponChange);
            outgoing.Write(session.NetworkId);
            outgoing.Write(weapon);
            server.SendMessage(outgoing, recipient, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private void HandleWeaponShooting(NetServer server, NetIncomingMessage message)
    {
        if (!_sessions.TryGetValue(message.SenderConnection, out var session))
        {
            return;
        }

        var shootingState = message.ReadByte();
        EnsureNoTrailingBytes(message, NetFlag.WeaponCurShooting);
        if (!session.IsInGame ||
            session.IsDead ||
            (shootingState != 0 &&
             (shootingState != session.CurrentWeapon ||
              !session.OwnedWeapons.Contains(shootingState))))
        {
            return;
        }

        session = session with { CurrentShootingState = shootingState };
        _sessions[message.SenderConnection] = session;

        foreach (var recipient in OtherPlayers(
                     message.SenderConnection,
                     session.RoomId))
        {
            var outgoing = server.CreateMessage(8);
            outgoing.Write((byte)NetFlag.WeaponCurShooting);
            outgoing.Write(session.NetworkId);
            outgoing.Write(shootingState);
            server.SendMessage(outgoing, recipient, NetDeliveryMethod.Unreliable, 0);
        }
    }

    private void HandleScoutShieldState(NetServer server, NetIncomingMessage message)
    {
        var requestedState = message.ReadByte();
        EnsureNoTrailingBytes(message, NetFlag.ScoutShieldState);

        if (!_sessions.TryGetValue(message.SenderConnection, out var session) ||
            !session.IsInGame ||
            session.IsDead ||
            session.RobotClass != 2)
        {
            return;
        }

        var shieldActive = requestedState == 1 && session.SpecialEnergy > 0;
        if (session.ShieldActive == shieldActive)
        {
            return;
        }

        session = session with { ShieldActive = shieldActive };
        _sessions[message.SenderConnection] = session;
        RelayScoutShieldState(server, message.SenderConnection, session);
    }

    private void RelayShootEventToOtherPlayers(
        NetServer server,
        NetConnection sender,
        PlayerSession session,
        ShootEventMessage shot)
    {
        foreach (var recipient in OtherPlayers(sender, session.RoomId))
        {
            var outgoing = server.CreateMessage(64);
            outgoing.Write((byte)NetFlag.ShootEventServer);
            outgoing.Write(session.NetworkId);
            outgoing.Write(shot.Origin.X);
            outgoing.Write(shot.Origin.Y);
            outgoing.Write(shot.Origin.Z);
            outgoing.Write(shot.Direction.X);
            outgoing.Write(shot.Direction.Y);
            outgoing.Write(shot.Direction.Z);
            outgoing.Write(shot.ShotType);
            outgoing.Write(shot.ShotTime);
            if (CombatProtocol.HasWireUniqueId(session.RobotClass, shot.ShotType))
            {
                outgoing.Write(shot.UniqueId);
            }

            server.SendMessage(outgoing, recipient, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private IEnumerable<NetConnection> OtherPlayers(
        NetConnection sender,
        string roomId)
    {
        foreach (var connection in _sessions.ConnectionsInRoom(roomId))
        {
            if (connection != sender &&
                _sessions.TryGetValue(connection, out var session) &&
                session.IsInGame &&
                string.Equals(session.RoomId, roomId, StringComparison.Ordinal))
            {
                yield return connection;
            }
        }
    }

    private void RelayScoutShieldState(
        NetServer server,
        NetConnection ownerConnection,
        PlayerSession session)
    {
        foreach (var recipient in OtherPlayers(
                     ownerConnection,
                     session.RoomId))
        {
            var outgoing = server.CreateMessage(8);
            outgoing.Write((byte)NetFlag.ScoutShieldState);
            outgoing.Write(session.NetworkId);
            outgoing.Write((byte)(session.ShieldActive ? 1 : 0));
            server.SendMessage(outgoing, recipient, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private PlayerSession ResetScoutShieldState(
        NetServer server,
        NetConnection ownerConnection,
        PlayerSession session)
    {
        if (!session.ShieldActive)
        {
            return session;
        }

        session = session with { ShieldActive = false };
        RelayScoutShieldState(server, ownerConnection, session);
        return session;
    }

    private void TickScoutShieldEnergy(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        var tuning = options.Gameplay.Tuning.ScoutShield;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            if (now - runtime.LastScoutShieldEnergyTickAtServerSeconds <
                tuning.RecoveryTickIntervalSeconds)
            {
                continue;
            }

            runtime.LastScoutShieldEnergyTickAtServerSeconds = now;
            foreach (var pair in _sessions
                         .Where(pair => string.Equals(
                             pair.Value.RoomId,
                             runtime.RoomId,
                             StringComparison.Ordinal))
                         .ToArray())
            {
                var session = pair.Value;
                var maximumEnergy = GetInitialSpecialEnergy(
                    session.UserId,
                    robotClass: 2);
                if (!session.IsInGame ||
                    session.IsDead ||
                    session.RobotClass != 2 ||
                    session.ShieldActive ||
                    session.SpecialEnergy >= maximumEnergy ||
                    now - session.LastShieldDamageAtServerSeconds <
                    tuning.RecoveryDelaySeconds)
                {
                    continue;
                }

                session = session with
                {
                    SpecialEnergy = (short)Math.Min(
                        maximumEnergy,
                        session.SpecialEnergy + tuning.RecoveryAmountPerTick)
                };
                _sessions[pair.Key] = session;
                BroadcastPlayerVitals(server, session);
            }
        }
    }

    private void ExpireActiveShots(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            if (now - runtime.LastActiveShotSweepAtServerSeconds < 1d)
            {
                continue;
            }

            runtime.LastActiveShotSweepAtServerSeconds = now;
            foreach (var session in _sessions.Values.Where(session =>
                         string.Equals(
                             session.RoomId,
                             runtime.RoomId,
                             StringComparison.Ordinal)))
            {
                foreach (var expiredId in session.ActiveShots
                             .Where(shotPair =>
                                 shotPair.Value.ShotType != 13 &&
                                 now - shotPair.Value.ReceivedAtServerSeconds > 30d)
                             .Select(shotPair => shotPair.Key)
                             .ToArray())
                {
                    session.ActiveShots.Remove(expiredId);
                }
            }
        }
    }
}
