using System.Text.Json;

namespace Batla.Server.Networking;

internal static class WeaponDamageCatalog
{
    private const string CatalogResourceSuffix = "Data.weapon-configurations.json";

    private static readonly IReadOnlyDictionary<int, WeaponDamageProfile> Configurations;

    private static readonly IReadOnlyDictionary<WeaponShotKey, WeaponDamageProfile> BaseProfiles;

    static WeaponDamageCatalog()
    {
        var assembly = typeof(WeaponDamageCatalog).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith(
                CatalogResourceSuffix,
                StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Embedded weapon catalog {resourceName} was not found.");
        using var document = JsonDocument.Parse(stream);

        var configurations = new Dictionary<int, WeaponDamageProfile>();
        var baseProfiles = new Dictionary<WeaponShotKey, WeaponDamageProfile>();
        foreach (var element in document.RootElement.GetProperty("weapons").EnumerateArray())
        {
            var profile = ReadProfile(element);
            if (!configurations.TryAdd(profile.ConfigurationId, profile))
            {
                throw new InvalidOperationException(
                    $"Duplicate weapon configuration {profile.ConfigurationId}.");
            }

            if (profile.Tier != 0 || profile.RobotClass is not (1 or 2 or 3))
            {
                continue;
            }

            baseProfiles.Add(
                K(profile.RobotClass, profile.RuntimeShotType),
                profile);
        }

        var sharedBfg = configurations[15];
        foreach (var robotClass in new byte[] { 1, 2, 3 })
        {
            baseProfiles[K(robotClass, 15)] = sharedBfg with
            {
                RobotClass = robotClass,
                ArmorPenetrationPercent = 65
            };
        }

        baseProfiles[K(3, 150)] = CreateStaticDroidProfile(
            configurationId: 150,
            shotType: 150,
            minimumDamage: 8,
            maximumDamage: 16,
            shootIntervalMs: 640);
        baseProfiles[K(3, 152)] = CreateStaticDroidProfile(
            configurationId: 152,
            shotType: 152,
            minimumDamage: 7,
            maximumDamage: 13,
            shootIntervalMs: 750);

        Configurations = configurations;
        BaseProfiles = baseProfiles;
    }

    public static int ConfigurationCount => Configurations.Count;

    public static bool TryGetConfiguration(
        int configurationId,
        out WeaponDamageProfile profile) =>
        Configurations.TryGetValue(configurationId, out profile);

    public static bool TryGetProfile(
        byte robotClass,
        byte shotType,
        out WeaponDamageProfile profile) =>
        BaseProfiles.TryGetValue(K(robotClass, shotType), out profile);

    public static bool TryGetBaseDamage(byte robotClass, byte shotType, out short damage)
    {
        if (TryGetProfile(robotClass, shotType, out var profile))
        {
            damage = checked((short)((profile.MinimumDamage + profile.MaximumDamage + 1) / 2));
            return true;
        }

        damage = 0;
        return false;
    }

    public static bool TryRollDamage(
        byte robotClass,
        byte shotType,
        Random random,
        out short damage)
    {
        if (!TryGetProfile(robotClass, shotType, out var profile))
        {
            damage = 0;
            return false;
        }

        return TryRollDamage(profile, random, out damage);
    }

    public static bool TryRollDamage(
        WeaponDamageProfile profile,
        Random random,
        out short damage)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (profile.MaximumDamage < profile.MinimumDamage)
        {
            damage = 0;
            return false;
        }

        damage = checked((short)random.Next(
            profile.MinimumDamage,
            profile.MaximumDamage + 1));
        return true;
    }

    public static bool TryResolveRadialDamage(
        WeaponDamageProfile profile,
        float distance,
        out short damage)
    {
        if (!float.IsFinite(distance) ||
            distance < 0f ||
            !float.IsFinite(profile.FullDamageDistance) ||
            !float.IsFinite(profile.OuterDamageDistance) ||
            profile.FullDamageDistance < 0f ||
            profile.OuterDamageDistance <= profile.FullDamageDistance ||
            distance > profile.OuterDamageDistance ||
            profile.MaximumDamage < profile.MinimumDamage)
        {
            damage = 0;
            return false;
        }

        var interpolation = Math.Clamp(
            (profile.OuterDamageDistance - distance) /
            (profile.OuterDamageDistance - profile.FullDamageDistance),
            0f,
            1f);
        damage = checked((short)Math.Round(
            profile.MinimumDamage +
            (profile.MaximumDamage - profile.MinimumDamage) * interpolation,
            MidpointRounding.ToEven));
        return damage > 0;
    }

    private static WeaponDamageProfile ReadProfile(JsonElement element)
    {
        var robotClass = checked((byte)element.GetProperty("robot_class").GetInt32());
        var runtimeShotType = checked((byte)element.GetProperty("runtime_type").GetInt32());
        var headshotMultiplier = element.GetProperty("headshot").GetDouble();
        return new WeaponDamageProfile(
            ConfigurationId: element.GetProperty("id").GetInt32(),
            Name: element.GetProperty("name").GetString() ?? string.Empty,
            ExternalName: element.GetProperty("e_name").GetString() ?? string.Empty,
            Icon: element.GetProperty("icon").GetString() ?? string.Empty,
            SourceType: element.GetProperty("source_type").GetInt32(),
            RuntimeShotType: runtimeShotType,
            RobotClass: robotClass,
            FamilyId: element.GetProperty("family_id").GetInt32(),
            Tier: checked((byte)element.GetProperty("tier").GetInt32()),
            ParentId: element.GetProperty("parent_id").GetInt32(),
            PriceDiamonds: element.GetProperty("price_diamond").GetInt32(),
            MinimumDamage: checked((short)element.GetProperty("damage_min").GetInt32()),
            MaximumDamage: checked((short)element.GetProperty("damage_max").GetInt32()),
            Scatter: element.GetProperty("scatter").GetSingle(),
            BulletSpeed: element.GetProperty("bullet_speed").GetSingle(),
            ProjectilesPerShot: checked((byte)element.GetProperty("bullets_cnt").GetInt32()),
            HeadshotMultiplier: headshotMultiplier,
            ShootIntervalMs: element.GetProperty("shoot_interval_ms").GetInt32(),
            InitialAmmo: checked((short)element.GetProperty("bullets_cur").GetInt32()),
            MaximumAmmo: checked((short)element.GetProperty("bullets_max").GetInt32()),
            RicochetCount: checked((byte)element.GetProperty("ricochet_count").GetInt32()),
            FullDamageDistance: element.GetProperty("max_damage_dist").GetSingle(),
            OuterDamageDistance: element.GetProperty("min_damage_dist").GetSingle(),
            PhysicsPower: element.GetProperty("power").GetInt32(),
            ArmorPenetrationPercent: GetArmorPenetration(robotClass, runtimeShotType));
    }

    private static byte GetArmorPenetration(byte robotClass, byte shotType) =>
        (robotClass, shotType) switch
        {
            (_, 15) => 65,
            (1, 1) => 0,
            (2, 1) => 34,
            (3, 1) => 50,
            (1, 3) => 34,
            (2, 3) => 20,
            (3, 3) => 34,
            (1, 5) => 34,
            (2, 5) => 50,
            (3, 5) => 0,
            (1, 7) => 34,
            (2, 7) => 10,
            (3, 7) => 34,
            (1, 10) => 34,
            (2, 10) => 55,
            (3, 10) => 25,
            (1, 11) => 34,
            (2, 11) => 50,
            (3, 11) => 0,
            (1, 12) => 34,
            (2, 12) => 34,
            (3, 12) => 100,
            (1, 13) => 34,
            (2, 13) => 25,
            (3, 13) => 10,
            (1, 14) => 34,
            (2, 14) => 100,
            (3, 14) => 15,
            _ => 34
        };

    private static WeaponDamageProfile CreateStaticDroidProfile(
        int configurationId,
        byte shotType,
        short minimumDamage,
        short maximumDamage,
        int shootIntervalMs) =>
        new(
            configurationId,
            $"RuntimeDroid{shotType}",
            string.Empty,
            string.Empty,
            shotType,
            shotType,
            3,
            configurationId,
            0,
            0,
            0,
            minimumDamage,
            maximumDamage,
            0f,
            0f,
            1,
            1d,
            shootIntervalMs,
            0,
            0,
            0,
            0f,
            0f,
            0,
            34);

    private static WeaponShotKey K(byte robotClass, byte shotType) =>
        new(robotClass, shotType);

    private readonly record struct WeaponShotKey(byte RobotClass, byte ShotType);
}

internal readonly record struct WeaponDamageProfile(
    int ConfigurationId,
    string Name,
    string ExternalName,
    string Icon,
    int SourceType,
    byte RuntimeShotType,
    byte RobotClass,
    int FamilyId,
    byte Tier,
    int ParentId,
    int PriceDiamonds,
    short MinimumDamage,
    short MaximumDamage,
    float Scatter,
    float BulletSpeed,
    byte ProjectilesPerShot,
    double HeadshotMultiplier,
    int ShootIntervalMs,
    short InitialAmmo,
    short MaximumAmmo,
    byte RicochetCount,
    float FullDamageDistance,
    float OuterDamageDistance,
    int PhysicsPower,
    byte ArmorPenetrationPercent)
{
    public byte HeadshotBonusPercent => checked((byte)Math.Clamp(
        (int)Math.Round((HeadshotMultiplier - 1d) * 100d),
        0,
        byte.MaxValue));
}
