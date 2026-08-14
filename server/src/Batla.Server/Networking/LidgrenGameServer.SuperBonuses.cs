using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private const byte QuadSuperBonusVariant = 0;
    private const byte RegenSuperBonusVariant = 1;

    private void TickSuperBonuses(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        var regenInterval =
            options.Gameplay.SuperBonus.RegenIntervalSeconds;

        foreach (var pair in _sessions.ToArray())
        {
            var session = pair.Value;
            if (!HasActiveSuperBonus(session, session.ActiveSuperBonusVariant, now))
            {
                if (session.ActiveSuperBonusVariant != byte.MaxValue ||
                    session.ActiveSuperBonusExpiresAtServerSeconds != 0d ||
                    session.NextSuperBonusRegenAtServerSeconds != 0d)
                {
                    _sessions[pair.Key] = ClearActiveSuperBonus(session);
                }

                continue;
            }

            if (session.ActiveSuperBonusVariant != RegenSuperBonusVariant)
            {
                if (session.NextSuperBonusRegenAtServerSeconds != 0d)
                {
                    _sessions[pair.Key] = session with
                    {
                        NextSuperBonusRegenAtServerSeconds = 0d
                    };
                }

                continue;
            }

            var nextTick = session.NextSuperBonusRegenAtServerSeconds;
            if (!double.IsFinite(nextTick) || nextTick <= 0d)
            {
                _sessions[pair.Key] = session with
                {
                    NextSuperBonusRegenAtServerSeconds = now + regenInterval
                };
                continue;
            }

            if (now < nextTick ||
                nextTick >= session.ActiveSuperBonusExpiresAtServerSeconds)
            {
                continue;
            }

            var dueTicks = checked((long)Math.Floor(
                (now - nextTick) / regenInterval) + 1L);
            var advancedNextTick = nextTick + dueTicks * regenInterval;
            var maximumHealth = options.Gameplay.SuperBonus.MaximumHealth;
            var canHeal =
                session.IsInGame &&
                !session.IsDead &&
                session.Health < maximumHealth;
            var healedHealth = session.Health;
            if (canHeal)
            {
                var heal = Math.Min(
                    (long)maximumHealth - session.Health,
                    dueTicks * options.Gameplay.SuperBonus.RegenAmount);
                healedHealth = checked((short)(session.Health + heal));
            }

            session = session with
            {
                Health = healedHealth,
                NextSuperBonusRegenAtServerSeconds = advancedNextTick
            };
            _sessions[pair.Key] = session;
            if (healedHealth != pair.Value.Health)
            {
                BroadcastPlayerVitals(server, session, causeFlag: 0);
            }
        }
    }

    private short ApplyQuadDamage(PlayerSession owner, short resolvedDamage)
    {
        if (resolvedDamage <= 0 ||
            !HasActiveSuperBonus(
                owner,
                QuadSuperBonusVariant,
                _gameClock.Elapsed.TotalSeconds))
        {
            return resolvedDamage;
        }

        var scaled = Math.Round(
            resolvedDamage *
            options.Gameplay.SuperBonus.QuadDamageMultiplier,
            MidpointRounding.AwayFromZero);
        return checked((short)Math.Clamp(scaled, 1d, short.MaxValue));
    }

    private static bool HasActiveSuperBonus(
        PlayerSession session,
        byte expectedVariant,
        double now) =>
        expectedVariant is QuadSuperBonusVariant or RegenSuperBonusVariant &&
        session.ActiveSuperBonusVariant == expectedVariant &&
        double.IsFinite(session.ActiveSuperBonusExpiresAtServerSeconds) &&
        session.ActiveSuperBonusExpiresAtServerSeconds > now;

    private static PlayerSession ClearActiveSuperBonus(PlayerSession session) =>
        session with
        {
            ActiveSuperBonusVariant = byte.MaxValue,
            ActiveSuperBonusExpiresAtServerSeconds = 0d,
            NextSuperBonusRegenAtServerSeconds = 0d
        };
}
