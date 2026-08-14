using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private void ApplyActorStatus(
        NetServer server,
        PlayerSession victim,
        byte attackerRobotClass,
        byte shotType)
    {
        if (shotType != 12)
        {
            return;
        }

        var statusFlag = attackerRobotClass switch
        {
            1 => NetFlag.ActorFireState,
            2 => NetFlag.ActorFreezeState,
            _ => (NetFlag?)null
        };
        if (!statusFlag.HasValue)
        {
            return;
        }

        var runtime = GetRoomRuntime(victim);
        var key = new ActorStatusKey(victim.NetworkId, statusFlag.Value);
        var wasActive = runtime.ActiveActorStatuses.ContainsKey(key);
        runtime.ActiveActorStatuses[key] = _gameClock.Elapsed.TotalSeconds + 4d;
        if (!wasActive)
        {
            BroadcastActorStatus(server, runtime, key, stateValue: 1);
        }
    }

    private void TryBroadcastLevelEffect(
        NetServer server,
        PlayerSession shooter,
        ShootEventMessage shot)
    {
        if (shot.ShotType != 12)
        {
            return;
        }

        var effectFlag = shooter.RobotClass switch
        {
            1 => NetFlag.AddLevelFire,
            2 => NetFlag.AddLevelFreeze,
            3 => NetFlag.AddLevelTankAcid,
            _ => (NetFlag?)null
        };
        if (!effectFlag.HasValue)
        {
            return;
        }

        if (!TryGetWeaponProfile(shooter, shot.ShotType, out var profile) ||
            !float.IsFinite(profile.FullDamageDistance) ||
            profile.FullDamageDistance <= 0f ||
            !IsFiniteVector(shot.Origin) ||
            !IsFiniteVector(shot.Direction))
        {
            return;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        var runtime = GetRoomRuntime(shooter);
        var key = new LevelEffectKey(shooter.NetworkId, shot.ShotType);
        if (runtime.LastLevelEffectTimes.TryGetValue(key, out var previous) &&
            now - previous < 0.5d)
        {
            return;
        }

        var length = Math.Sqrt(
            shot.Direction.X * shot.Direction.X +
            shot.Direction.Y * shot.Direction.Y +
            shot.Direction.Z * shot.Direction.Z);
        if (!double.IsFinite(length) || length < 0.0001d)
        {
            return;
        }

        var scale = profile.FullDamageDistance / length;
        var position = new WireVector3(
            shot.Origin.X + (float)(shot.Direction.X * scale),
            shot.Origin.Y + (float)(shot.Direction.Y * scale),
            shot.Origin.Z + (float)(shot.Direction.Z * scale));
        if (!IsFiniteVector(position))
        {
            return;
        }

        runtime.LastLevelEffectTimes[key] = now;
        foreach (var recipient in RoomConnections(shooter.RoomId))
        {
            var outgoing = server.CreateMessage(32);
            outgoing.Write((byte)effectFlag.Value);
            outgoing.Write(position.X);
            outgoing.Write(position.Y);
            outgoing.Write(position.Z);
            if (effectFlag.Value == NetFlag.AddLevelFire)
            {
                outgoing.Write((byte)0);
            }

            server.SendMessage(outgoing, recipient, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private void TickActorStatuses(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            foreach (var key in runtime.ActiveActorStatuses
                         .Where(pair => pair.Value <= now)
                         .Select(pair => pair.Key)
                         .ToArray())
            {
                if (runtime.ActiveActorStatuses.Remove(key))
                {
                    BroadcastActorStatus(server, runtime, key, stateValue: 0);
                }
            }
        }
    }

    private void RemoveActorStatuses(
        PlayerSession session,
        NetServer server,
        bool broadcast)
    {
        if (!TryGetRoomRuntime(session.RoomId, out var runtime))
        {
            return;
        }

        foreach (var key in runtime.ActiveActorStatuses.Keys
                     .Where(key => key.NetworkId == session.NetworkId)
                     .ToArray())
        {
            if (!runtime.ActiveActorStatuses.Remove(key) || !broadcast)
            {
                continue;
            }

            BroadcastActorStatus(server, runtime, key, stateValue: 0);
        }
    }

    private void BroadcastActorStatus(
        NetServer server,
        RoomRuntime runtime,
        ActorStatusKey key,
        byte stateValue)
    {
        foreach (var recipient in RoomConnections(runtime.RoomId))
        {
            var outgoing = server.CreateMessage(8);
            outgoing.Write((byte)key.StatusFlag);
            outgoing.Write(key.NetworkId);
            outgoing.Write(stateValue);
            server.SendMessage(outgoing, recipient, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private void SendActiveActorStatuses(
        NetServer server,
        NetConnection connection,
        RoomRuntime runtime)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        foreach (var pair in runtime.ActiveActorStatuses
                     .Where(pair => pair.Value > now)
                     .OrderBy(pair => pair.Key.NetworkId)
                     .ThenBy(pair => pair.Key.StatusFlag))
        {
            var outgoing = server.CreateMessage(8);
            outgoing.Write((byte)pair.Key.StatusFlag);
            outgoing.Write(pair.Key.NetworkId);
            outgoing.Write((byte)1);
            server.SendMessage(
                outgoing,
                connection,
                NetDeliveryMethod.ReliableOrdered,
                0);
        }
    }
}
