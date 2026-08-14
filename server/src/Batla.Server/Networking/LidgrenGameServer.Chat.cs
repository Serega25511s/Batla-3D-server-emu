using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private const int MaximumChatPayloadCharacters = 257;

    private void HandleChatMessage(
        NetServer server,
        NetIncomingMessage message)
    {
        var payload = message.ReadString();
        EnsureNoTrailingBytes(message, NetFlag.ChatMessage);

        if (!_sessions.TryGetValue(message.SenderConnection, out var sender) ||
            !sender.IsInGame ||
            payload.Length is < 2 or > MaximumChatPayloadCharacters ||
            payload[0] is not ('0' or '1'))
        {
            return;
        }

        var teamOnly = payload[0] == '1';
        foreach (var recipient in _sessions
                     .Where(pair =>
                         pair.Key != message.SenderConnection &&
                         pair.Value.IsInGame &&
                         string.Equals(
                             pair.Value.RoomId,
                             sender.RoomId,
                             StringComparison.Ordinal) &&
                         (!teamOnly || pair.Value.Team == sender.Team))
                     .Select(pair => pair.Key))
        {
            var outgoing = server.CreateMessage(64);
            outgoing.Write((byte)NetFlag.ChatMessage);
            outgoing.Write(sender.NetworkId);
            outgoing.Write(payload);
            server.SendMessage(
                outgoing,
                recipient,
                NetDeliveryMethod.ReliableOrdered,
                0);
        }
    }
}
