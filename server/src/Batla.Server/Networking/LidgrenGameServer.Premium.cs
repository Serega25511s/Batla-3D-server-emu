using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private double _lastPremiumRegenerationAtServerSeconds;

    private void TickPremiumRegeneration(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        if (now - _lastPremiumRegenerationAtServerSeconds < 1d)
        {
            return;
        }

        _lastPremiumRegenerationAtServerSeconds = now;

        foreach (var connection in _sessions
                     .Where(pair => pair.Value.IsInGame && !pair.Value.IsDead)
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            if (!_sessions.TryGetValue(connection, out var session))
            {
                continue;
            }

            var premium = state.GetPremiumEffects(session.UserId);
            if (premium.HealthRegenerationPerSecond == 0 &&
                premium.ArmorRegenerationPerSecond == 0)
            {
                continue;
            }

            var maximumHealth = (short)(100 + premium.BonusMaximumHealth);
            var maximumArmor = (short)(100 + premium.BonusMaximumArmor);
            var health = (short)Math.Min(
                maximumHealth,
                session.Health + premium.HealthRegenerationPerSecond);
            var armor = (short)Math.Min(
                maximumArmor,
                session.Armor + premium.ArmorRegenerationPerSecond);
            if (health == session.Health && armor == session.Armor)
            {
                continue;
            }

            session = session with { Health = health, Armor = armor };
            _sessions[connection] = session;
            BroadcastPlayerVitals(server, session);
        }
    }
}
