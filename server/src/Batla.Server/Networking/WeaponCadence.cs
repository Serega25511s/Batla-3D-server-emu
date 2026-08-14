namespace Batla.Server.Networking;

internal static class WeaponCadence
{
    private const double CooldownJitterAllowanceSeconds = 0.005d;

    public static WeaponCadenceRule GetRule(byte robotClass, byte shotType)
    {
        WeaponDamageCatalog.TryGetProfile(robotClass, shotType, out var profile);
        return GetRule(
            robotClass,
            shotType,
            profile,
            secondMachineGunActive: false);
    }

    public static WeaponCadenceRule GetRule(
        byte robotClass,
        byte shotType,
        bool secondMachineGunActive)
    {
        WeaponDamageCatalog.TryGetProfile(robotClass, shotType, out var profile);
        return GetRule(
            robotClass,
            shotType,
            profile,
            secondMachineGunActive);
    }

    public static WeaponCadenceRule GetRule(
        byte robotClass,
        byte shotType,
        WeaponDamageProfile profile) =>
        GetRule(
            robotClass,
            shotType,
            profile,
            secondMachineGunActive: false);

    public static WeaponCadenceRule GetRule(
        byte robotClass,
        byte shotType,
        WeaponDamageProfile profile,
        bool secondMachineGunActive)
    {
        if (HandGrenadeCatalog.TryGet(shotType, out var grenade))
        {
            return new WeaponCadenceRule(
                grenade.CooldownSeconds,
                1,
                0d,
                1);
        }

        if (shotType is 53 or 54)
        {
            return new WeaponCadenceRule(1d, 1, 0d, 1);
        }

        if (profile.ConfigurationId == 0)
        {
            return new WeaponCadenceRule(0d, 1, 0d, 1);
        }

        var cooldownSeconds = profile.ShootIntervalMs / 1000d;
        if (robotClass == 3 && shotType == 15)
        {
            cooldownSeconds *= 0.6666d;
        }

        if (secondMachineGunActive &&
            IsSecondMachineGunShot(robotClass, shotType))
        {
            cooldownSeconds *= 0.5d;
        }

        return (robotClass, shotType) switch
        {
            (3, 3) => new WeaponCadenceRule(cooldownSeconds, 2, 0.15d, 1),
            (3, 7) => new WeaponCadenceRule(cooldownSeconds, 1, 0d, 2),
            (3, 14) => new WeaponCadenceRule(cooldownSeconds, 2, 0.2d, 1),
            _ => new WeaponCadenceRule(cooldownSeconds, 1, 0d, 1)
        };
    }

    public static bool TryAccept(
        byte robotClass,
        byte shotType,
        double receivedAtSeconds,
        ShotCadenceState? previous,
        out ShotCadenceState next)
    {
        var rule = GetRule(robotClass, shotType);
        return TryAccept(rule, receivedAtSeconds, previous, out next);
    }

    public static bool TryAccept(
        byte robotClass,
        byte shotType,
        bool secondMachineGunActive,
        double receivedAtSeconds,
        ShotCadenceState? previous,
        out ShotCadenceState next)
    {
        var rule = GetRule(
            robotClass,
            shotType,
            secondMachineGunActive);
        return TryAccept(rule, receivedAtSeconds, previous, out next);
    }

    public static bool TryAccept(
        byte robotClass,
        byte shotType,
        WeaponDamageProfile profile,
        double receivedAtSeconds,
        ShotCadenceState? previous,
        out ShotCadenceState next)
    {
        var rule = GetRule(robotClass, shotType, profile);
        return TryAccept(rule, receivedAtSeconds, previous, out next);
    }

    public static bool TryAccept(
        byte robotClass,
        byte shotType,
        WeaponDamageProfile profile,
        bool secondMachineGunActive,
        double receivedAtSeconds,
        ShotCadenceState? previous,
        out ShotCadenceState next)
    {
        var rule = GetRule(
            robotClass,
            shotType,
            profile,
            secondMachineGunActive);
        return TryAccept(rule, receivedAtSeconds, previous, out next);
    }

    private static bool IsSecondMachineGunShot(
        byte robotClass,
        byte shotType) =>
        (robotClass, shotType) is (1, 1) or (2, 1) or (3, 10);

    private static bool TryAccept(
        WeaponCadenceRule rule,
        double receivedAtSeconds,
        ShotCadenceState? previous,
        out ShotCadenceState next)
    {
        if (rule.IndependentChannels == 2)
        {
            return TryAcceptAlternatingChannel(rule, receivedAtSeconds, previous, out next);
        }

        if (previous is null || rule.CooldownSeconds <= 0d)
        {
            next = new ShotCadenceState(receivedAtSeconds, receivedAtSeconds, 1);
            return true;
        }

        var state = previous.Value;
        if (receivedAtSeconds - state.TriggerStartedAtSeconds + CooldownJitterAllowanceSeconds >=
            rule.CooldownSeconds)
        {
            next = new ShotCadenceState(receivedAtSeconds, receivedAtSeconds, 1);
            return true;
        }

        if (state.AcceptedShotsInBurst < rule.ShotsPerTrigger)
        {
            var sincePrevious = receivedAtSeconds - state.LastShotAtSeconds;
            var maximumBurstDelay = Math.Max(
                rule.BurstSpacingSeconds * 2d,
                rule.BurstSpacingSeconds + 0.1d);
            if (sincePrevious >= 0d && sincePrevious <= maximumBurstDelay)
            {
                next = state with
                {
                    LastShotAtSeconds = receivedAtSeconds,
                    AcceptedShotsInBurst = state.AcceptedShotsInBurst + 1
                };
                return true;
            }
        }

        next = state;
        return false;
    }

    private static bool TryAcceptAlternatingChannel(
        WeaponCadenceRule rule,
        double receivedAtSeconds,
        ShotCadenceState? previous,
        out ShotCadenceState next)
    {
        if (previous is null)
        {
            next = new ShotCadenceState(
                receivedAtSeconds,
                receivedAtSeconds,
                1,
                FirstChannelLastShotAtSeconds: receivedAtSeconds,
                SecondChannelLastShotAtSeconds: null,
                NextChannel: 1);
            return true;
        }

        var state = previous.Value;
        var channelLastShot = state.NextChannel == 0
            ? state.FirstChannelLastShotAtSeconds
            : state.SecondChannelLastShotAtSeconds;
        if (channelLastShot.HasValue &&
            receivedAtSeconds - channelLastShot.Value + CooldownJitterAllowanceSeconds <
            rule.CooldownSeconds)
        {
            next = state;
            return false;
        }

        next = state.NextChannel == 0
            ? state with
            {
                LastShotAtSeconds = receivedAtSeconds,
                AcceptedShotsInBurst = state.AcceptedShotsInBurst + 1,
                FirstChannelLastShotAtSeconds = receivedAtSeconds,
                NextChannel = 1
            }
            : state with
            {
                LastShotAtSeconds = receivedAtSeconds,
                AcceptedShotsInBurst = state.AcceptedShotsInBurst + 1,
                SecondChannelLastShotAtSeconds = receivedAtSeconds,
                NextChannel = 0
            };
        return true;
    }
}

internal readonly record struct WeaponCadenceRule(
    double CooldownSeconds,
    int ShotsPerTrigger,
    double BurstSpacingSeconds,
    int IndependentChannels);

internal readonly record struct ShotCadenceState(
    double TriggerStartedAtSeconds,
    double LastShotAtSeconds,
    int AcceptedShotsInBurst,
    double? FirstChannelLastShotAtSeconds = null,
    double? SecondChannelLastShotAtSeconds = null,
    int NextChannel = 0);
