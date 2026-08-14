using System.Collections;
using System.Collections.Concurrent;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private sealed class SessionTable
        : IEnumerable<KeyValuePair<NetConnection, PlayerSession>>
    {
        private readonly ConcurrentDictionary<NetConnection, PlayerSession>
            _sessions = new();

        private readonly ConcurrentDictionary<
            string,
            ConcurrentDictionary<NetConnection, byte>> _byRoom =
            new(StringComparer.Ordinal);

        public PlayerSession this[NetConnection connection]
        {
            set
            {
                if (_sessions.TryGetValue(connection, out var previous) &&
                    !string.Equals(
                        previous.RoomId,
                        value.RoomId,
                        StringComparison.Ordinal))
                {
                    Detach(previous.RoomId, connection);
                }

                _sessions[connection] = value;
                Attach(value.RoomId, connection);
            }
        }

        public int Count => _sessions.Count;

        public ICollection<PlayerSession> Values => _sessions.Values;

        public bool TryGetValue(
            NetConnection connection,
            out PlayerSession session) =>
            _sessions.TryGetValue(connection, out session!);

        public bool TryRemove(NetConnection connection, out PlayerSession session)
        {
            if (!_sessions.TryRemove(connection, out session!))
            {
                return false;
            }

            Detach(session.RoomId, connection);
            return true;
        }

        public void Clear()
        {
            _sessions.Clear();
            _byRoom.Clear();
        }

        public IEnumerable<NetConnection> ConnectionsInRoom(string roomId) =>
            _byRoom.TryGetValue(roomId, out var members)
                ? members.Keys
                : [];

        private void Attach(string roomId, NetConnection connection)
        {
            if (string.IsNullOrEmpty(roomId))
            {
                return;
            }

            _byRoom
                .GetOrAdd(roomId, static _ => new ConcurrentDictionary<NetConnection, byte>())
                .TryAdd(connection, 0);
        }

        private void Detach(string roomId, NetConnection connection)
        {
            if (string.IsNullOrEmpty(roomId) ||
                !_byRoom.TryGetValue(roomId, out var members))
            {
                return;
            }

            members.TryRemove(connection, out _);
            if (members.IsEmpty)
            {
                _byRoom.TryRemove(roomId, out _);
            }
        }

        public IEnumerator<KeyValuePair<NetConnection, PlayerSession>>
            GetEnumerator() => _sessions.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
