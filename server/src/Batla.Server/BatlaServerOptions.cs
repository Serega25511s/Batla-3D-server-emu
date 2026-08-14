using System.Net;
using Batla.Server.Models;

namespace Batla.Server;

public sealed class BatlaServerOptions
{
    public const string SectionName = "BatlaServer";

    public int HttpPort { get; set; } = 80;

    public int UdpPort { get; set; } = 14242;

    public bool EnableUdpServer { get; set; } = true;

    public float UdpConnectionTimeoutSeconds { get; set; } = 30f;

    public int MaximumUdpConnections { get; set; } = 256;

    public string ListenAddress { get; set; } = "127.0.0.1";

    public string PublicHost { get; set; } = "127.0.0.1";

    public string SessionToken { get; set; } = "local-session";

    public double MatchDurationSeconds { get; set; } = 600d;

    public double EndGameDisconnectDelaySeconds { get; set; } = 1d;

    public ProfileOptions Profile { get; set; } = new();

    public RoomOptions Room { get; set; } = new();

    public StorageOptions Storage { get; set; } = new();

    public AuthenticationOptions Authentication { get; set; } = new();

    public EconomyOptions Economy { get; set; } = new();

    public GameplayOptions Gameplay { get; set; } = new();

    public void Validate()
    {
        if (HttpPort is < 1 or > 65535)
        {
            throw new InvalidOperationException("BatlaServer:HttpPort must be between 1 and 65535.");
        }

        if (UdpPort is < 1 or > 65535)
        {
            throw new InvalidOperationException("BatlaServer:UdpPort must be between 1 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(PublicHost))
        {
            throw new InvalidOperationException("BatlaServer:PublicHost cannot be empty.");
        }

        if (!IPAddress.TryParse(ListenAddress, out var listenAddress))
        {
            throw new InvalidOperationException(
                "BatlaServer:ListenAddress must be a literal IPv4 or IPv6 address.");
        }

        if (string.IsNullOrWhiteSpace(SessionToken))
        {
            throw new InvalidOperationException("BatlaServer:SessionToken cannot be empty.");
        }

        if (MatchDurationSeconds is <= 0d or > 86_400d)
        {
            throw new InvalidOperationException(
                "BatlaServer:MatchDurationSeconds must be greater than zero and at most 86400.");
        }

        if (EndGameDisconnectDelaySeconds is < 0.1d or > 10d)
        {
            throw new InvalidOperationException(
                "BatlaServer:EndGameDisconnectDelaySeconds must be between 0.1 and 10.");
        }

        if (Room.MaxPlayers is < 1 or > 255)
        {
            throw new InvalidOperationException("BatlaServer:Room:MaxPlayers must be between 1 and 255.");
        }

        if (Room.PostMatchReplayRetentionSeconds is < 30 or > 3_600)
        {
            throw new InvalidOperationException(
                "BatlaServer:Room:PostMatchReplayRetentionSeconds must be between 30 and 3600.");
        }

        if (string.IsNullOrWhiteSpace(Storage.DatabasePath))
        {
            throw new InvalidOperationException(
                "BatlaServer:Storage:DatabasePath cannot be empty.");
        }

        if (Authentication.Mode is not (
                "Development" or
                "SteamWebApi" or
                "SteamGameServer"))
        {
            throw new InvalidOperationException(
                "BatlaServer:Authentication:Mode must be Development, " +
                "SteamWebApi, or SteamGameServer.");
        }

        if (string.Equals(
                Authentication.Mode,
                "Development",
                StringComparison.Ordinal) &&
            !IPAddress.IsLoopback(listenAddress))
        {
            throw new InvalidOperationException(
                "Development authentication may only listen on a loopback address.");
        }

        if (Authentication.SteamAppId == 0)
        {
            throw new InvalidOperationException(
                "BatlaServer:Authentication:SteamAppId must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(
                Authentication.PublisherKeyEnvironmentVariable))
        {
            throw new InvalidOperationException(
                "BatlaServer:Authentication:PublisherKeyEnvironmentVariable cannot be empty.");
        }

        if (Authentication.AllowLegacyStaticAdmission &&
            !string.Equals(
                Authentication.Mode,
                "Development",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Legacy static admission can only be enabled in Development mode.");
        }

        if (!Uri.TryCreate(
                Authentication.WebApiEndpoint,
                UriKind.Absolute,
                out var steamEndpoint) ||
            steamEndpoint.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                "BatlaServer:Authentication:WebApiEndpoint must be an absolute HTTPS URL.");
        }

        if (!float.IsFinite(UdpConnectionTimeoutSeconds) ||
            UdpConnectionTimeoutSeconds is < 5f or > 300f)
        {
            throw new InvalidOperationException(
                "BatlaServer:UdpConnectionTimeoutSeconds must be between 5 and 300.");
        }

        if (MaximumUdpConnections is < 2 or > 4096)
        {
            throw new InvalidOperationException(
                "BatlaServer:MaximumUdpConnections must be between 2 and 4096.");
        }

        if (Authentication.AdmissionReconnectWindowSeconds is < 15 or > 3600)
        {
            throw new InvalidOperationException(
                "BatlaServer:Authentication:AdmissionReconnectWindowSeconds must be between 15 and 3600.");
        }

        if (Authentication.AdmissionLifetimeSeconds is < 15 or > 600)
        {
            throw new InvalidOperationException(
                "BatlaServer:Authentication:AdmissionLifetimeSeconds must be between 15 and 600.");
        }

        if (string.Equals(
                Authentication.Mode,
                "SteamGameServer",
                StringComparison.Ordinal))
        {
            if (Authentication.SteamGameServerSteamPort == 0 ||
                Authentication.SteamGameServerQueryPort == 0)
            {
                throw new InvalidOperationException(
                    "Steam GameServer and query ports must be between 1 and 65535.");
            }

            if (Authentication.SteamGameServerSteamPort == UdpPort ||
                Authentication.SteamGameServerQueryPort == UdpPort ||
                Authentication.SteamGameServerSteamPort ==
                Authentication.SteamGameServerQueryPort)
            {
                throw new InvalidOperationException(
                    "Steam GameServer, query, and gameplay UDP ports must be distinct.");
            }

            if (string.IsNullOrWhiteSpace(
                    Authentication.SteamGameServerVersion) ||
                Authentication.SteamGameServerVersion.Length > 64)
            {
                throw new InvalidOperationException(
                    "BatlaServer:Authentication:SteamGameServerVersion " +
                    "must contain between 1 and 64 characters.");
            }

            if (Authentication.SteamGameServerStartupTimeoutSeconds
                is < 1 or > 120)
            {
                throw new InvalidOperationException(
                    "BatlaServer:Authentication:" +
                    "SteamGameServerStartupTimeoutSeconds must be between 1 and 120.");
            }

            if (Authentication.SteamGameServerValidationTimeoutSeconds
                is < 1 or > 120)
            {
                throw new InvalidOperationException(
                    "BatlaServer:Authentication:" +
                    "SteamGameServerValidationTimeoutSeconds must be between 1 and 120.");
            }

            if (Authentication.SteamGameServerCallbackIntervalMilliseconds
                is < 1 or > 1_000)
            {
                throw new InvalidOperationException(
                    "BatlaServer:Authentication:" +
                    "SteamGameServerCallbackIntervalMilliseconds " +
                    "must be between 1 and 1000.");
            }
        }

        Authentication.Validate();

        if (Economy.ExperiencePerLevel is < 1 or > 1_000_000)
        {
            throw new InvalidOperationException(
                "BatlaServer:Economy:ExperiencePerLevel must be between 1 and 1000000.");
        }

        if (Economy.MatchBaseExperience < 0 ||
            Economy.ExperiencePerFrag < 0 ||
            Economy.FirstPlaceExperience < 0 ||
            Economy.MatchBaseGold < 0 ||
            Economy.GoldPerFrag < 0 ||
            Economy.MatchBasePaperclips < 0 ||
            Economy.PaperclipsPerFrag < 0 ||
            Economy.FirstPlacePaperclips < 0 ||
            Economy.PaperclipsPerLevelGained < 0)
        {
            throw new InvalidOperationException(
                "BatlaServer:Economy reward values cannot be negative.");
        }

        if (Gameplay is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay configuration is required.");
        }

        Gameplay.Validate();
    }
}

public sealed class ProfileOptions
{
    public string Id { get; set; } = "1";

    public string UserId { get; set; } = "1";

    public string Name { get; set; } = "Local Player";

    public string Settings { get; set; } = string.Empty;

    public string Language { get; set; } = "3";
}

public sealed class RoomOptions
{
    public string Id { get; set; } = "1";

    public string Name { get; set; } = "Local Batla Server";

    public int LevelId { get; set; } = 5;

    public int GameMode { get; set; } = 1;

    public int MaxPlayers { get; set; } = 12;

    public bool HasPassword { get; set; }

    public int PostMatchReplayRetentionSeconds { get; set; } = 300;
}

public sealed class StorageOptions
{
    public string DatabasePath { get; set; } = "data/batla.db";
}

public sealed class AuthenticationOptions
{
    private static readonly HashSet<int> KnownDlcAppIds = [353570, 353571];

    public string Mode { get; set; } = "Development";

    public uint SteamAppId { get; set; } = 480;

    public string WebApiEndpoint { get; set; } =
        "https://api.steampowered.com/ISteamUserAuth/AuthenticateUserTicket/v1/";

    public string PublisherKeyEnvironmentVariable { get; set; } =
        "BATLA_STEAM_WEB_API_KEY";

    public ushort SteamGameServerSteamPort { get; set; } = 8766;

    public ushort SteamGameServerQueryPort { get; set; } = 27016;

    public string SteamGameServerVersion { get; set; } = "1.0.0.0";

    public int SteamGameServerStartupTimeoutSeconds { get; set; } = 10;

    public int SteamGameServerValidationTimeoutSeconds { get; set; } = 15;

    public int SteamGameServerCallbackIntervalMilliseconds { get; set; } = 20;

    public List<int> DevelopmentOwnedDlcAppIds { get; set; } = [];

    public int AdmissionLifetimeSeconds { get; set; } = 120;

    public int AdmissionReconnectWindowSeconds { get; set; } = 300;

    public bool AllowLegacyStaticAdmission { get; set; }

    internal void Validate()
    {
        var unsupportedAppIds = DevelopmentOwnedDlcAppIds
            .Where(appId => !KnownDlcAppIds.Contains(appId))
            .Distinct()
            .Order()
            .ToArray();
        if (unsupportedAppIds.Length > 0)
        {
            throw new InvalidOperationException(
                "BatlaServer:Authentication:DevelopmentOwnedDlcAppIds " +
                "contains unsupported app IDs: " +
                string.Join(", ", unsupportedAppIds));
        }
    }
}

public sealed class EconomyOptions
{
    public int ExperiencePerLevel { get; set; } = 1_000;

    public int MatchBaseExperience { get; set; } = 100;

    public int ExperiencePerFrag { get; set; } = 25;

    public int FirstPlaceExperience { get; set; } = 100;

    public int MatchBaseGold { get; set; }

    public int GoldPerFrag { get; set; }

    public int MatchBasePaperclips { get; set; } = 10;

    public int PaperclipsPerFrag { get; set; } = 1;

    public int FirstPlacePaperclips { get; set; } = 5;

    public int PaperclipsPerLevelGained { get; set; } = 10;
}

public sealed class GameplayOptions
{
    public Dictionary<string, RobotDeviceStatOverride> DeviceStats { get; set; } =
        new(StringComparer.Ordinal);

    public CtfOptions Ctf { get; set; } = new();

    public KothOptions Koth { get; set; } = new();

    public TeamBalanceOptions TeamBalance { get; set; } = new();

    public MovementOptions Movement { get; set; } = new();

    public CombatValidationOptions CombatValidation { get; set; } = new();

    public CombatEffectsOptions CombatEffects { get; set; } = new();

    public PassiveUpgradeOptions PassiveUpgrades { get; set; } = new();

    public GameplayTuningOptions Tuning { get; set; } = new();

    public SecondMachineGunOptions SecondMachineGun { get; set; } = new();

    public SuperBonusOptions SuperBonus { get; set; } = new();

    internal void Validate()
    {
        if (Ctf is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Ctf configuration is required.");
        }

        if (Koth is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Koth configuration is required.");
        }

        if (TeamBalance is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:TeamBalance configuration is required.");
        }

        if (SecondMachineGun is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SecondMachineGun configuration is required.");
        }

        if (Movement is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Movement configuration is required.");
        }

        if (SuperBonus is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SuperBonus configuration is required.");
        }

        if (CombatValidation is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:CombatValidation configuration is required.");
        }

        if (CombatEffects is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:CombatEffects configuration is required.");
        }

        if (PassiveUpgrades is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:PassiveUpgrades configuration is required.");
        }

        if (Tuning is null)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Tuning configuration is required.");
        }

        Ctf.Validate();
        Koth.Validate();
        TeamBalance.Validate();
        Movement.Validate();
        CombatValidation.Validate();
        CombatEffects.Validate();
        PassiveUpgrades.Validate();
        Tuning.Validate();
        SecondMachineGun.Validate();
        SuperBonus.Validate();
    }
}

public sealed class SecondMachineGunOptions
{
    public bool Enabled { get; set; } = true;

    public int EnemyKillsPerLifeToActivate { get; set; } = 3;

    internal void Validate()
    {
        if (EnemyKillsPerLifeToActivate is < 1 or > short.MaxValue)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SecondMachineGun:" +
                "EnemyKillsPerLifeToActivate must be between 1 and 32767.");
        }
    }
}

public sealed class SuperBonusOptions
{
    public double DurationSeconds { get; set; } = 30d;

    public double RespawnSeconds { get; set; } = 60d;

    public byte InitialVariant { get; set; }

    public double QuadDamageMultiplier { get; set; } = 2d;

    public short RegenAmount { get; set; } = 5;

    public double RegenIntervalSeconds { get; set; } = 1d;

    public short MaximumHealth { get; set; } = 100;

    internal void Validate()
    {
        if (!double.IsFinite(DurationSeconds) ||
            DurationSeconds is < 0.1d or > 3_600d)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SuperBonus:DurationSeconds must be between 0.1 and 3600.");
        }

        if (!double.IsFinite(RespawnSeconds) ||
            RespawnSeconds is < 0.1d or > 86_400d)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SuperBonus:RespawnSeconds must be between 0.1 and 86400.");
        }

        if (InitialVariant is not (0 or 1))
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SuperBonus:InitialVariant must be 0 (Quad) or 1 (Regen).");
        }

        if (!double.IsFinite(QuadDamageMultiplier) ||
            QuadDamageMultiplier is < 1d or > 10d)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SuperBonus:QuadDamageMultiplier must be between 1 and 10.");
        }

        if (RegenAmount is < 1 or > 1_000)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SuperBonus:RegenAmount must be between 1 and 1000.");
        }

        if (!double.IsFinite(RegenIntervalSeconds) ||
            RegenIntervalSeconds is < 0.05d or > 60d)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SuperBonus:RegenIntervalSeconds must be between 0.05 and 60.");
        }

        if (MaximumHealth is < 1)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:SuperBonus:MaximumHealth must be greater than zero.");
        }
    }
}
