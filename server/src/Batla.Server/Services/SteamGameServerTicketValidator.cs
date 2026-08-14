using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Steamworks;

namespace Batla.Server.Services;

public sealed class SteamGameServerTicketValidator :
    ISteamGameServerTicketValidator,
    IHostedService,
    IDisposable
{
    private readonly BatlaServerOptions options;
    private readonly ILogger<SteamGameServerTicketValidator> logger;
    private readonly Channel<ValidationRequest> requests =
        Channel.CreateUnbounded<ValidationRequest>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
    private readonly Channel<DlcOwnershipRequest> ownershipRequests =
        Channel.CreateUnbounded<DlcOwnershipRequest>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
    private readonly AutoResetEvent workAvailable = new(false);
    private readonly TaskCompletionSource startup =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource stopped =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object lifecycleGate = new();

    private Thread? workerThread;
    private volatile bool stopRequested;
    private bool disposed;

    public SteamGameServerTicketValidator(
        BatlaServerOptions options,
        ILogger<SteamGameServerTicketValidator> logger)
    {
        this.options = options;
        this.logger = logger;
    }

    private bool IsEnabled =>
        string.Equals(
            options.Authentication.Mode,
            "SteamGameServer",
            StringComparison.Ordinal);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled)
        {
            return;
        }

        if (RuntimeInformation.ProcessArchitecture != Architecture.X86)
        {
            throw new InvalidOperationException(
                "SteamGameServer authentication requires an x86 server process " +
                "because Batla ships the 32-bit Steamworks native libraries.");
        }

        lock (lifecycleGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (workerThread is not null)
            {
                throw new InvalidOperationException(
                    "The Steam GameServer authentication worker was already started.");
            }

            workerThread = new Thread(RunWorker)
            {
                IsBackground = true,
                Name = "Batla Steam GameServer callbacks"
            };
            workerThread.Start();
        }

        try
        {
            await startup.Task.WaitAsync(
                TimeSpan.FromSeconds(
                    options.Authentication.SteamGameServerStartupTimeoutSeconds),
                cancellationToken);
        }
        catch
        {
            RequestStop();
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled || workerThread is null)
        {
            return;
        }

        RequestStop();
        await stopped.Task.WaitAsync(cancellationToken);
    }

    public async Task<SteamTicketValidationResult> ValidateAsync(
        ulong claimedSteamId,
        byte[] ticket,
        CancellationToken cancellationToken)
    {
        if (!IsEnabled)
        {
            return SteamTicketValidationResult.Rejected(
                "Steam GameServer validation is not enabled");
        }

        if (ticket.Length == 0)
        {
            return SteamTicketValidationResult.Rejected("invalid auth ticket");
        }

        try
        {
            await startup.Task.WaitAsync(cancellationToken);
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            return SteamTicketValidationResult.Rejected(
                "Steam validation is unavailable");
        }

        var request = new ValidationRequest(
            claimedSteamId,
            ticket,
            cancellationToken);
        if (!requests.Writer.TryWrite(request))
        {
            return SteamTicketValidationResult.Rejected(
                "Steam validation is unavailable");
        }

        workAvailable.Set();
        try
        {
            return await request.Completion.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            workAvailable.Set();
            throw;
        }
    }

    public async Task<IReadOnlySet<int>> GetOwnedDlcAppIdsAsync(
        ulong steamId,
        IReadOnlyCollection<int> appIds,
        CancellationToken cancellationToken)
    {
        if (!IsEnabled || steamId == 0)
        {
            return new HashSet<int>();
        }

        try
        {
            await startup.Task.WaitAsync(cancellationToken);
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            return new HashSet<int>();
        }

        var timeout = TimeSpan.FromSeconds(
            options.Authentication.SteamGameServerValidationTimeoutSeconds);
        var request = new DlcOwnershipRequest(
            steamId,
            appIds.Where(static appId => appId > 0).Distinct().ToArray(),
            Stopwatch.GetTimestamp() +
            checked(
                options.Authentication.SteamGameServerValidationTimeoutSeconds *
                Stopwatch.Frequency),
            cancellationToken);
        if (!ownershipRequests.Writer.TryWrite(request))
        {
            return new HashSet<int>();
        }

        workAvailable.Set();
        try
        {
            return await request.Completion.Task.WaitAsync(
                timeout,
                cancellationToken);
        }
        catch (TimeoutException)
        {
            logger.LogWarning(
                "Steam DLC ownership checks timed out");
            workAvailable.Set();
            return new HashSet<int>();
        }
        catch (OperationCanceledException)
        {
            workAvailable.Set();
            throw;
        }
    }

    public void Dispose()
    {
        lock (lifecycleGate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
        }

        RequestStop();
        if (workerThread is null || stopped.Task.IsCompleted)
        {
            workAvailable.Dispose();
        }
        else
        {
            _ = stopped.Task.ContinueWith(
                static (_, state) => ((AutoResetEvent)state!).Dispose(),
                workAvailable,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private void RunWorker()
    {
        var pending = new Dictionary<ulong, PendingValidation>();
        var authenticatedSessions = new Dictionary<ulong, long>();
        Callback<ValidateAuthTicketResponse_t>? validationCallback = null;
        var initialized = false;
        var previousSteamAppId = Environment.GetEnvironmentVariable("SteamAppId");

        try
        {
            Environment.SetEnvironmentVariable(
                "SteamAppId",
                options.Authentication.SteamAppId.ToString(
                    CultureInfo.InvariantCulture));

            initialized = GameServer.InitSafe(
                0,
                options.Authentication.SteamGameServerSteamPort,
                checked((ushort)options.UdpPort),
                options.Authentication.SteamGameServerQueryPort,
                EServerMode.eServerModeAuthentication,
                options.Authentication.SteamGameServerVersion);
            if (!initialized)
            {
                throw new InvalidOperationException(
                    "Steam GameServer initialization returned false.");
            }

            validationCallback =
                Callback<ValidateAuthTicketResponse_t>.CreateGameServer(
                    response => CompleteFromCallback(
                        response,
                        pending,
                        authenticatedSessions));

            ConfigureGameServer();
            SteamGameServer.LogOnAnonymous();
            startup.TrySetResult();
            logger.LogInformation(
                "Steam GameServer ticket validation initialized for AppID {SteamAppId}",
                options.Authentication.SteamAppId);

            while (!stopRequested)
            {
                ProcessQueuedRequests(pending, authenticatedSessions);
                ProcessOwnershipRequests(authenticatedSessions);
                GameServer.RunCallbacks();
                CompleteExpiredOrCanceledRequests(
                    pending,
                    authenticatedSessions);
                workAvailable.WaitOne(
                    options.Authentication.SteamGameServerCallbackIntervalMilliseconds);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(
                "Steam GameServer authentication worker failed ({ExceptionType}); auth tickets were not logged",
                exception.GetType().Name);
            startup.TrySetException(
                new InvalidOperationException(
                    "Steam GameServer authentication failed to initialize " +
                    $"({exception.GetType().Name})."));
        }
        finally
        {
            requests.Writer.TryComplete();
            ownershipRequests.Writer.TryComplete();
            RejectQueuedRequests();
            EndPendingSessions(pending);
            EndAuthenticatedSessions(authenticatedSessions);

            if (validationCallback is not null)
            {
                TryShutdownCall(validationCallback.Unregister);
            }

            if (initialized)
            {
                TryShutdownCall(SteamGameServer.LogOff);
                TryShutdownCall(GameServer.Shutdown);
            }

            Environment.SetEnvironmentVariable(
                "SteamAppId",
                previousSteamAppId);
            startup.TrySetException(
                new InvalidOperationException(
                    "Steam GameServer authentication stopped before startup completed."));
            stopped.TrySetResult();
        }
    }

    private void ConfigureGameServer()
    {
        SteamGameServer.SetProduct(
            options.Authentication.SteamAppId.ToString(
                CultureInfo.InvariantCulture));
        SteamGameServer.SetModDir("Batla");
        SteamGameServer.SetGameDescription("Batla 3D");
        SteamGameServer.SetDedicatedServer(true);
        SteamGameServer.SetServerName(options.Room.Name);
        SteamGameServer.SetMapName(
            options.Room.LevelId.ToString(CultureInfo.InvariantCulture));
        SteamGameServer.SetMaxPlayerCount(options.Room.MaxPlayers);
        SteamGameServer.SetPasswordProtected(options.Room.HasPassword);
        SteamGameServer.EnableHeartbeats(false);
    }

    private void ProcessQueuedRequests(
        Dictionary<ulong, PendingValidation> pending,
        Dictionary<ulong, long> authenticatedSessions)
    {
        while (requests.Reader.TryRead(out var request))
        {
            if (request.CancellationToken.IsCancellationRequested)
            {
                request.Completion.TrySetCanceled(request.CancellationToken);
                continue;
            }

            if (pending.ContainsKey(request.ClaimedSteamId) ||
                authenticatedSessions.ContainsKey(request.ClaimedSteamId))
            {
                request.Completion.TrySetResult(
                    SteamTicketValidationResult.Rejected(
                        "Steam validation is already in progress"));
                continue;
            }

            EBeginAuthSessionResult immediateResult;
            try
            {
                immediateResult = SteamGameServer.BeginAuthSession(
                    request.Ticket,
                    request.Ticket.Length,
                    new CSteamID(request.ClaimedSteamId));
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    "Steam BeginAuthSession failed ({ExceptionType}); auth ticket was not logged",
                    exception.GetType().Name);
                request.Completion.TrySetResult(
                    SteamTicketValidationResult.Rejected(
                        "Steam validation is unavailable"));
                continue;
            }

            if (immediateResult !=
                EBeginAuthSessionResult.k_EBeginAuthSessionResultOK)
            {
                request.Completion.TrySetResult(
                    SteamTicketValidationResult.Rejected(
                        DescribeImmediateRejection(immediateResult)));
                continue;
            }

            var timeoutTicks = checked(
                options.Authentication.SteamGameServerValidationTimeoutSeconds *
                Stopwatch.Frequency);
            pending.Add(
                request.ClaimedSteamId,
                new PendingValidation(
                    request,
                    Stopwatch.GetTimestamp() + timeoutTicks));
        }
    }

    private void ProcessOwnershipRequests(
        Dictionary<ulong, long> authenticatedSessions)
    {
        while (ownershipRequests.Reader.TryRead(out var request))
        {
            if (request.CancellationToken.IsCancellationRequested)
            {
                FinishAuthenticationSession(
                    request.SteamId,
                    authenticatedSessions);
                request.Completion.TrySetCanceled(request.CancellationToken);
                continue;
            }

            if (Stopwatch.GetTimestamp() >= request.Deadline ||
                !authenticatedSessions.ContainsKey(request.SteamId))
            {
                FinishAuthenticationSession(
                    request.SteamId,
                    authenticatedSessions);
                request.Completion.TrySetResult(new HashSet<int>());
                continue;
            }

            var ownedAppIds = new HashSet<int>();
            try
            {
                foreach (var appId in request.AppIds)
                {
                    if (request.CancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    var result = SteamGameServer.UserHasLicenseForApp(
                        new CSteamID(request.SteamId),
                        new AppId_t(checked((uint)appId)));
                    if (result ==
                        EUserHasLicenseForAppResult
                            .k_EUserHasLicenseResultHasLicense)
                    {
                        ownedAppIds.Add(appId);
                    }
                    else if (result ==
                             EUserHasLicenseForAppResult
                                 .k_EUserHasLicenseResultNoAuth)
                    {
                        logger.LogWarning(
                            "Steam DLC ownership check for app {DlcAppId} had no authenticated session",
                            appId);
                    }
                }
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    "Steam DLC ownership checks failed ({ExceptionType})",
                    exception.GetType().Name);
                ownedAppIds.Clear();
            }
            finally
            {
                FinishAuthenticationSession(
                    request.SteamId,
                    authenticatedSessions);
            }

            if (request.CancellationToken.IsCancellationRequested)
            {
                request.Completion.TrySetCanceled(request.CancellationToken);
            }
            else
            {
                request.Completion.TrySetResult(ownedAppIds);
            }
        }
    }

    private void CompleteFromCallback(
        ValidateAuthTicketResponse_t response,
        Dictionary<ulong, PendingValidation> pending,
        Dictionary<ulong, long> authenticatedSessions)
    {
        var steamId = response.m_SteamID.m_SteamID;
        if (!pending.Remove(steamId, out var validation))
        {
            return;
        }

        if (response.m_eAuthSessionResponse ==
            EAuthSessionResponse.k_EAuthSessionResponseOK)
        {
            authenticatedSessions[steamId] =
                Stopwatch.GetTimestamp() +
                checked(
                    options.Authentication
                        .SteamGameServerValidationTimeoutSeconds *
                    Stopwatch.Frequency);
            validation.Request.Completion.TrySetResult(
                SteamTicketValidationResult.Accepted(
                    steamId.ToString(CultureInfo.InvariantCulture)));
            return;
        }

        TryEndAuthSession(steamId);
        logger.LogWarning(
            "Steam rejected an auth session ({Response})",
            response.m_eAuthSessionResponse);
        validation.Request.Completion.TrySetResult(
            SteamTicketValidationResult.Rejected(
                DescribeCallbackRejection(response.m_eAuthSessionResponse)));
    }

    private void CompleteExpiredOrCanceledRequests(
        Dictionary<ulong, PendingValidation> pending,
        Dictionary<ulong, long> authenticatedSessions)
    {
        var now = Stopwatch.GetTimestamp();
        foreach (var (steamId, validation) in pending.ToArray())
        {
            if (!validation.Request.CancellationToken.IsCancellationRequested &&
                now < validation.Deadline)
            {
                continue;
            }

            pending.Remove(steamId);
            TryEndAuthSession(steamId);
            if (validation.Request.CancellationToken.IsCancellationRequested)
            {
                validation.Request.Completion.TrySetCanceled(
                    validation.Request.CancellationToken);
            }
            else
            {
                validation.Request.Completion.TrySetResult(
                    SteamTicketValidationResult.Rejected(
                        "Steam validation timed out"));
            }
        }

        foreach (var (steamId, deadline) in authenticatedSessions.ToArray())
        {
            if (now < deadline)
            {
                continue;
            }

            FinishAuthenticationSession(steamId, authenticatedSessions);
        }
    }

    private void RejectQueuedRequests()
    {
        while (requests.Reader.TryRead(out var request))
        {
            request.Completion.TrySetResult(
                SteamTicketValidationResult.Rejected(
                    "Steam validation is unavailable"));
        }

        while (ownershipRequests.Reader.TryRead(out var request))
        {
            request.Completion.TrySetResult(new HashSet<int>());
        }
    }

    private void EndPendingSessions(
        Dictionary<ulong, PendingValidation> pending)
    {
        foreach (var (steamId, validation) in pending)
        {
            TryEndAuthSession(steamId);
            validation.Request.Completion.TrySetResult(
                SteamTicketValidationResult.Rejected(
                    "Steam validation is unavailable"));
        }

        pending.Clear();
    }

    private void EndAuthenticatedSessions(
        Dictionary<ulong, long> authenticatedSessions)
    {
        foreach (var steamId in authenticatedSessions.Keys)
        {
            TryEndAuthSession(steamId);
        }

        authenticatedSessions.Clear();
    }

    private void FinishAuthenticationSession(
        ulong steamId,
        Dictionary<ulong, long> authenticatedSessions)
    {
        if (!authenticatedSessions.Remove(steamId))
        {
            return;
        }

        TryEndAuthSession(steamId);
    }

    private void TryEndAuthSession(ulong steamId)
    {
        try
        {
            SteamGameServer.EndAuthSession(new CSteamID(steamId));
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "Steam EndAuthSession failed ({ExceptionType})",
                exception.GetType().Name);
        }
    }

    private void TryShutdownCall(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "Steam GameServer shutdown call failed ({ExceptionType})",
                exception.GetType().Name);
        }
    }

    private void RequestStop()
    {
        stopRequested = true;
        requests.Writer.TryComplete();
        ownershipRequests.Writer.TryComplete();
        workAvailable.Set();
    }

    private static string DescribeImmediateRejection(
        EBeginAuthSessionResult result) =>
        result switch
        {
            EBeginAuthSessionResult.k_EBeginAuthSessionResultInvalidTicket =>
                "invalid auth ticket",
            EBeginAuthSessionResult.k_EBeginAuthSessionResultDuplicateRequest =>
                "duplicate auth session",
            EBeginAuthSessionResult.k_EBeginAuthSessionResultInvalidVersion =>
                "unsupported auth ticket version",
            EBeginAuthSessionResult.k_EBeginAuthSessionResultGameMismatch =>
                "auth ticket AppID does not match",
            EBeginAuthSessionResult.k_EBeginAuthSessionResultExpiredTicket =>
                "expired auth ticket",
            _ => "Steam rejected the auth ticket"
        };

    private static string DescribeCallbackRejection(
        EAuthSessionResponse response) =>
        response switch
        {
            EAuthSessionResponse.k_EAuthSessionResponseUserNotConnectedToSteam =>
                "Steam user is offline",
            EAuthSessionResponse.k_EAuthSessionResponseNoLicenseOrExpired =>
                "Steam license is missing or expired",
            EAuthSessionResponse.k_EAuthSessionResponseVACBanned =>
                "Steam account is VAC banned",
            EAuthSessionResponse.k_EAuthSessionResponseLoggedInElseWhere =>
                "Steam account is logged in elsewhere",
            EAuthSessionResponse.k_EAuthSessionResponseVACCheckTimedOut =>
                "Steam VAC check timed out",
            EAuthSessionResponse.k_EAuthSessionResponseAuthTicketCanceled =>
                "Steam auth ticket was canceled",
            EAuthSessionResponse
                    .k_EAuthSessionResponseAuthTicketInvalidAlreadyUsed =>
                "Steam auth ticket was already used",
            EAuthSessionResponse.k_EAuthSessionResponseAuthTicketInvalid =>
                "invalid Steam auth ticket",
            EAuthSessionResponse.k_EAuthSessionResponsePublisherIssuedBan =>
                "Steam publisher ban",
            _ => "Steam rejected the auth ticket"
        };

    private sealed record ValidationRequest(
        ulong ClaimedSteamId,
        byte[] Ticket,
        CancellationToken CancellationToken)
    {
        public TaskCompletionSource<SteamTicketValidationResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed record DlcOwnershipRequest(
        ulong SteamId,
        int[] AppIds,
        long Deadline,
        CancellationToken CancellationToken)
    {
        public TaskCompletionSource<IReadOnlySet<int>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed record PendingValidation(
        ValidationRequest Request,
        long Deadline);
}
