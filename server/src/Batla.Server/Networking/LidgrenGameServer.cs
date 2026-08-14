using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer : BackgroundService
{
    private const string AppIdentifier = "unittests";
    private const int FlagObjectIdBase = 8_000_000;
    private const int DroppedWeaponObjectIdBase = 9_000_000;

    private const int UncollectedPickerNetworkId = -1;
    private readonly BatlaServerOptions options;
    private readonly IBatlaState state;
    private readonly IAdmissionTokenService admissions;
    private readonly ILogger<LidgrenGameServer> logger;
    private readonly SessionTable _sessions = new();
    private readonly Dictionary<string, RoomRuntime> _roomRuntimes =
        new(StringComparer.Ordinal);
    private readonly Stopwatch _gameClock = Stopwatch.StartNew();
    private NetServer? _server;
    private int _nextNetworkId = 1000;

    public LidgrenGameServer(
        BatlaServerOptions options,
        IBatlaState state,
        IAdmissionTokenService admissions,
        ILogger<LidgrenGameServer> logger)
    {
        this.options = options;
        this.state = state;
        this.admissions = admissions;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var configuration = new NetPeerConfiguration(AppIdentifier)
        {
            LocalAddress = IPAddress.Parse(options.ListenAddress),
            Port = options.UdpPort,
            MaximumConnections = options.MaximumUdpConnections,
            AcceptIncomingConnections = true,
            MaximumTransmissionUnit = 512,
            ReceiveBufferSize = 262_144,
            SendBufferSize = 262_144,
            ConnectionTimeout = options.UdpConnectionTimeoutSeconds,
            AutoFlushSendQueue = true
        };

        _server = new NetServer(configuration);
        _server.Start();
        logger.LogInformation(
            "Lidgren gameplay server listening on {Address}:{Port}/udp (app id {AppIdentifier})",
            options.ListenAddress,
            options.UdpPort,
            AppIdentifier);

        var targetPeriod = TimeSpan.FromSeconds(
            1d / options.Gameplay.Tuning.TargetTicksPerSecond);
        var nextTickAt = _gameClock.Elapsed;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                SafeStep(_server, nameof(DrainMessages), DrainMessages);
                SafeStep(_server, nameof(TickPickables), TickPickables);
                SafeStep(_server, nameof(TickDroppedFlags), TickDroppedFlags);
                SafeStep(_server, nameof(TickSuperBonuses), TickSuperBonuses);
                SafeStep(_server, nameof(TickKoth), TickKoth);
                SafeStep(_server, nameof(TickMatch), TickMatch);
                SafeStep(_server, nameof(ExpireActiveShots), ExpireActiveShots);
                SafeStep(_server, nameof(TickMines), TickMines);
                SafeStep(_server, nameof(TickCombatDroids), TickCombatDroids);
                SafeStep(_server, nameof(TickTankSupportModules), TickTankSupportModules);
                SafeStep(_server, nameof(TickScoutShieldEnergy), TickScoutShieldEnergy);
                SafeStep(_server, nameof(TickActorStatuses), TickActorStatuses);
                SafeStep(_server, nameof(TickPassiveWeaponUpgrades), TickPassiveWeaponUpgrades);
                SafeStep(_server, nameof(TickPremiumRegeneration), TickPremiumRegeneration);
                SafeStep(_server, nameof(TickSceneThrowables), TickSceneThrowables);
                SafeStep(_server, nameof(TickCocktails), TickCocktails);
                SafeStep(_server, nameof(TickUsersStats), TickUsersStats);
                SafeStep(
                    _server,
                    nameof(TickHitRegistrationTelemetry),
                    TickHitRegistrationTelemetry);
                SafeStep(_server, nameof(TickLoopTelemetry), TickLoopTelemetry);
                RecordLoopIteration();

                nextTickAt += targetPeriod;
                var remaining = nextTickAt - _gameClock.Elapsed;
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, stoppingToken);
                }
                else
                {
                    await Task.Yield();
                    nextTickAt = _gameClock.Elapsed;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            _server.Shutdown("Batla emulator stopped");
            _sessions.Clear();
            _roomRuntimes.Clear();
            CleanupKothRuntimes();
            CleanupPassiveUpgradeRuntimes();
        }
    }

    private readonly Dictionary<string, double> _lastTickErrorAtServerSeconds =
        new(StringComparer.Ordinal);

    private void SafeStep(NetServer server, string stage, Action<NetServer> step)
    {
        var startedAtTicks = Stopwatch.GetTimestamp();
        try
        {
            step(server);
        }
        catch (Exception exception)
        {
            var now = _gameClock.Elapsed.TotalSeconds;
            if (!_lastTickErrorAtServerSeconds.TryGetValue(stage, out var last) ||
                now - last > 5d)
            {
                _lastTickErrorAtServerSeconds[stage] = now;
                logger.LogError(
                    exception,
                    "Game-loop stage {Stage} threw and was isolated; " +
                    "the UDP world keeps running",
                    stage);
            }
        }
        finally
        {
            RecordLoopStage(stage, Stopwatch.GetTimestamp() - startedAtTicks);
        }
    }

    private void DrainMessages(NetServer server)
    {
        NetIncomingMessage? message;
        while ((message = server.ReadMessage()) is not null)
        {
            try
            {
                HandleMessage(server, message);
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    exception,
                    "Rejected malformed Lidgren message {MessageType} from {Endpoint}",
                    message.MessageType,
                    message.SenderEndPoint);
            }
            finally
            {
                server.Recycle(message);
            }
        }
    }

    private void HandleMessage(NetServer server, NetIncomingMessage message)
    {
        switch (message.MessageType)
        {
            case NetIncomingMessageType.StatusChanged:
                HandleStatus(server, message);
                return;

            case NetIncomingMessageType.Data:
                HandleData(server, message);
                return;

            case NetIncomingMessageType.WarningMessage:
            case NetIncomingMessageType.ErrorMessage:
            case NetIncomingMessageType.DebugMessage:
                logger.LogDebug("Lidgren: {Message}", message.ReadString());
                return;
        }
    }

    private void HandleStatus(NetServer server, NetIncomingMessage message)
    {
        var status = (NetConnectionStatus)message.ReadByte();
        var reason = message.PositionInBytes < message.LengthBytes ? message.ReadString() : string.Empty;
        logger.LogInformation(
            "UDP client {Endpoint}: {Status} {Reason}",
            message.SenderEndPoint,
            status,
            reason);

        if (status == NetConnectionStatus.Disconnected)
        {
            if (_sessions.TryRemove(message.SenderConnection, out var disconnected))
            {
                state.LeaveRoom(
                    disconnected.UserId,
                    disconnected.RoomId);
                RemoveActorStatuses(disconnected, server, broadcast: false);
                RemoveOwnedMines(server, message.SenderConnection, disconnected, broadcast: true);
                if (TryGetRoomRuntime(disconnected.RoomId, out var runtime))
                {
                    runtime.CombatDroids.Remove(disconnected.NetworkId);
                }

                if (disconnected.IsInGame)
                {
                    disconnected = ResetScoutShieldState(
                        server,
                        message.SenderConnection,
                        disconnected);
                    ReturnCarriedFlag(server, disconnected, forcedReturnCue: true);
                    BroadcastPlayerDisconnect(server, disconnected);

                    BroadcastUsersStats(server, disconnected.RoomId);
                }

                if (!_sessions.Values.Any(session =>
                        string.Equals(
                            session.RoomId,
                            disconnected.RoomId,
                            StringComparison.Ordinal)))
                {
                    if (TryGetRoomRuntime(
                            disconnected.RoomId,
                            out var releasedRuntime))
                    {
                        FlushHitRegistrationSummary(
                            releasedRuntime,
                            "room released");
                    }

                    _roomRuntimes.Remove(disconnected.RoomId);
                    LevelSpawnCatalog.ReleaseRoom(disconnected.RoomId);
                    CleanupKothRoom(disconnected.RoomId);
                    CleanupPassiveUpgradeRoom(disconnected.RoomId);
                    logger.LogInformation(
                        "Released empty UDP runtime for room {RoomId}",
                        disconnected.RoomId);
                }
            }
        }
    }

    private void HandleData(NetServer server, NetIncomingMessage message)
    {
        if (message.LengthBytes == 0)
        {
            return;
        }

        var flag = (NetFlag)message.ReadByte();
        switch (flag)
        {
            case NetFlag.TryEnterToRoom:
                AuthenticateAndEnter(server, message);
                break;

            case NetFlag.TryEnterToGame:
                EnterGame(server, message);
                break;

            case NetFlag.LiveSignal:
                break;

            case NetFlag.ChatMessage:
                HandleChatMessage(server, message);
                break;

            case NetFlag.ShootEvent:
                HandleShootEvent(server, message);
                break;

            case NetFlag.DelayedShootRicochet:
                HandleDelayedShootRicochet(message);
                break;

            case NetFlag.DelayedShootDamage:
                HandleDelayedShootDamage(
                    server,
                    message,
                    hasExactImpactPosition: false);
                break;

            case NetFlag.DelayedShootDamageExactV1:
                HandleDelayedShootDamage(
                    server,
                    message,
                    hasExactImpactPosition: true);
                break;

            case NetFlag.WeaponChange:
                HandleWeaponChange(server, message);
                break;

            case NetFlag.WeaponCurShooting:
                HandleWeaponShooting(server, message);
                break;

            case NetFlag.ScoutShieldState:
                HandleScoutShieldState(server, message);
                break;

            case NetFlag.UserSnapshot:
                HandleUserSnapshot(server, message);
                break;

            case NetFlag.TryRespawn:
                EnsureNoTrailingBytes(message, NetFlag.TryRespawn);
                if (_sessions.TryGetValue(message.SenderConnection, out var respawning) &&
                    respawning.IsDead)
                {
                    RemoveOwnedMines(server, message.SenderConnection, respawning, broadcast: true);
                    respawning = ResetScoutShieldState(
                        server,
                        message.SenderConnection,
                        respawning);
                    ReturnCarriedFlag(server, respawning, forcedReturnCue: true);

                    var spawn = LevelSpawnCatalog.SelectForRoom(
                        respawning.RoomId,
                        respawning.LevelId,
                        respawning.GameMode,
                        respawning.Team);
                    var now = _gameClock.Elapsed.TotalSeconds;
                    var respawnPremium =
                        state.GetPremiumEffects(respawning.UserId);
                    respawning = respawning with
                    {
                        Health = (short)(100 + respawnPremium.BonusMaximumHealth),
                        Armor = (short)(100 +
                            respawnPremium.BonusMaximumArmor +
                            respawnPremium.BonusArmorOnSpawn),
                        SpecialEnergy = GetInitialSpecialEnergy(
                            respawning.UserId,
                            respawning.RobotClass),
                        SelectedTankModuleId = GetSelectedTankModuleIdForSpawn(
                            respawning.UserId,
                            respawning.RobotClass),
                        NextTankRepairAtServerSeconds =
                            now + 1d,
                        OwnedWeapons = new HashSet<byte> { 1 },
                        WeaponAmmo = WeaponAmmoCatalog.CreateStarterAmmo(),
                        GrenadeAmmo = CreateInitialGrenadeAmmo(respawning.UserId),
                        CurrentWeapon = 1,
                        CurrentShootingState = 0,
                        ShieldActive = false,
                        ActiveShots = new Dictionary<string, ActiveShot>(StringComparer.Ordinal),
                        IsDead = false,
                        Spawn = spawn,
                        PositionX = spawn.PositionX,
                        PositionY = spawn.PositionY,
                        PositionZ = spawn.PositionZ,
                        OutOfBoundsProtectionUntilServerSeconds =
                            now + OutOfBoundsSpawnGraceSeconds,
                        ShotCadenceStates = new Dictionary<byte, ShotCadenceState>()
                    };
                    respawning = ResetMovementValidation(
                        respawning,
                        respawning.MovementTickOffsetSeconds,
                        respawning.MovementTickOffsetConfirmed);
                    respawning = ResetSecondMachineGun(respawning);
                    _sessions[message.SenderConnection] = respawning;
                    InitializeCombatDroid(respawning);
                    BroadcastCreateRobot(
                        server,
                        message.SenderConnection,
                        respawning,
                        includeUserInfo: false);
                }
                break;

            case NetFlag.TryChangeTeam:
                HandleTryChangeTeam(server, message);
                break;

            case NetFlag.Disconnect:
                message.SenderConnection.Disconnect("Client requested disconnect");
                break;

            default:
                logger.LogTrace(
                    "Ignoring unsupported Batla opcode {Opcode} from {Endpoint}",
                    (byte)flag,
                    message.SenderEndPoint);
                break;
        }
    }
}
