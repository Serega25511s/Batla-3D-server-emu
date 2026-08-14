namespace Batla.Server.Networking;

internal static class CombatModifierRules
{
    public const byte NormalResult = 0;
    public const byte CriticalResult = 1;
    public const byte DodgeResult = 2;

    public static ModifiedDamage Resolve(
        short baseDamage,
        int attackerDamagePercent,
        int attackerCriticalPercent,
        int victimDefencePercent,
        int victimDodgePercent,
        int criticalRoll,
        int dodgeRoll,
        int dodgeDamageReductionPercent)
    {
        if (baseDamage <= 0)
        {
            return new ModifiedDamage(0, NormalResult);
        }

        var attackMultiplier = 1d + Math.Max(0, attackerDamagePercent) / 100d;
        var defenceMultiplier = 1d - Math.Clamp(victimDefencePercent, 0, 100) / 100d;

        var dodgeChance = Math.Clamp(victimDodgePercent, 0, 100);
        if (Math.Clamp(dodgeRoll, 0, 99) < dodgeChance)
        {
            var reduction =
                1d - Math.Clamp(dodgeDamageReductionPercent, 0, 100) / 100d;
            var dodged = (int)Math.Round(
                baseDamage * attackMultiplier * defenceMultiplier * reduction,
                MidpointRounding.AwayFromZero);

            if (dodged <= 0 && reduction > 0d)
            {
                dodged = 1;
            }

            return new ModifiedDamage(
                checked((short)Math.Clamp(dodged, 0, short.MaxValue)),
                DodgeResult);
        }

        var criticalChance = Math.Clamp(attackerCriticalPercent, 0, 100);
        var isCritical = Math.Clamp(criticalRoll, 0, 99) < criticalChance;
        var criticalMultiplier = isCritical ? 2d : 1d;
        var resolved = (int)Math.Round(
            baseDamage * attackMultiplier * defenceMultiplier * criticalMultiplier,
            MidpointRounding.AwayFromZero);

        return new ModifiedDamage(
            checked((short)Math.Clamp(resolved, 0, short.MaxValue)),
            isCritical ? CriticalResult : NormalResult);
    }
}

internal readonly record struct ModifiedDamage(short Damage, byte Result);
