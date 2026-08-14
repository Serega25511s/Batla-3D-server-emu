using System.Globalization;
using Batla.Server.Contracts;
using Batla.Server.Models;

namespace Batla.Server.Api;

internal static class BatlaApi
{
    private static readonly string[] GetAndPost = [HttpMethods.Get, HttpMethods.Post];

    public static void MapBatlaApi(this WebApplication app)
    {
        app.MapPost("/steam_login.php", SteamLoginAsync);
        app.MapPost("/steam_dlc_event.php", SteamDlcEventAsync);
        app.MapPost("/ref.php", RefAsync);
        app.MapPost("/", GameHostJoinAsync);
        app.MapMethods("/server_ref.php", GetAndPost, ServerRefAsync);
        app.MapMethods("/test/cache/get_rooms_list.php", GetAndPost, RoomListAsync);
        app.MapMethods("/test/cache/get_news.php", GetAndPost, EmptyNewsAsync);
        app.MapMethods("/test/xml/{fileName}", GetAndPost, LegacyXmlAsync);
        app.MapGet("/test/levels/{fileName}", MapBundleAsync);
        app.MapMethods("/test/cache/{**cachePath}", GetAndPost, EmptyCacheAsync);
        app.MapMethods("/test/save_config.php", GetAndPost, SaveRobotConfigurationAsync);
        app.MapMethods("/test/save_class.php", GetAndPost, SaveSelectedRobotClassAsync);
        app.MapMethods("/test/get_user_info.php", GetAndPost, UserInfoAsync);
        app.MapMethods("/test/save_user_settings.php", GetAndPost, SaveUserSettingsAsync);
        app.MapMethods("/test/save_user_lang.php", GetAndPost, SaveUserLanguageAsync);
        app.MapGet("/test/mb_combat_results.php", CombatResultsAsync);
        app.MapMethods("/test/server_log_tmp.php", GetAndPost, ClientErrorLogAsync);

        app.Map("/{**path}", CatchAllAsync);
    }

    private static async Task<IResult> SteamLoginAsync(
        HttpContext context,
        IBatlaState state,
        ISteamTicketValidator ticketValidator,
        ISteamDlcOwnershipVerifier dlcOwnershipVerifier,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.SteamLogin");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        var claimedSteamId = values.FirstOrDefault("steam_id", "id");
        var validation = await ticketValidator.ValidateAsync(
            claimedSteamId,
            values.FirstOrDefault("auth_ticket"),
            context.RequestAborted);

        if (!validation.Success || string.IsNullOrWhiteSpace(validation.SteamId))
        {
            logger.LogWarning(
                "Rejected Steam login for claimed account {ClaimedSteamId}: {Reason}",
                SafeIdentity(claimedSteamId),
                validation.Error ?? "validation failed");
            return Text(LegacyWire.EmptyList());
        }

        var profile = state.Login(
            validation.SteamId,
            values.FirstOrDefault("steam_name", "name"),
            values.FirstOrDefault("lang"));
        var ownedDlcAppIds = await dlcOwnershipVerifier.GetOwnedDlcAppIdsAsync(
            validation.SteamId,
            context.RequestAborted);
        var unlockedClasses = state.ApplyAuthenticatedSteamDlcEntitlements(
            profile.UserId,
            ownedDlcAppIds);

        logger.LogInformation(
            "Accepted validated Steam login for Batla account {AccountId}; unlocked robot classes: {RobotClasses}",
            profile.Id,
            string.Join(",", unlockedClasses.Order()));
        return Text(LegacyWire.SteamLogin(profile));
    }

    private static Task<IResult> SteamDlcEventAsync() =>
        Task.FromResult(Text(LegacyWire.EmptyList()));

    private static async Task<IResult> RefAsync(
        HttpContext context,
        IBatlaState state,
        IAdmissionTokenService admissions,
        IGameEndpointProvider endpointProvider,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.Ref");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        var method = values.FirstOrDefault("method")?.Trim().ToLowerInvariant();

        if (method == "login")
        {
            try
            {
                var directProfile = state.DirectLogin(
                    values.FirstOrDefault("login", "name", "user_name"),
                    values.FirstOrDefault("lang"));
                return Text(LegacyWire.DirectLogin(directProfile));
            }
            catch (UnauthorizedAccessException exception)
            {
                logger.LogWarning(exception, "Rejected legacy direct login");
                return Text(RoomFailure());
            }
        }

        if (method is not ("create_game" or "find_game" or "join_game"))
        {
            return UnknownMethod(logger, "/ref.php", method, values);
        }

        var profile = FindProfileByUserId(state, values);
        if (profile is null)
        {
            logger.LogWarning(
                "Rejected {LegacyMethod} for an unknown account",
                method);
            return Text(RoomFailure());
        }

        var room = method == "create_game"
            ? state.CreateRoom(profile.UserId, values)
            : state.SelectRoom(profile.UserId, values);
        if (room is null)
        {
            logger.LogWarning(
                "Rejected {LegacyMethod} for account {AccountId}: level {LevelId}, " +
                "mode {GameMode}; room missing, full, unsupported pair, or bad password",
                method,
                profile.Id,
                values.FirstOrDefault("game_level_id", "level_id", "level", "serv_lvl") ?? "<absent>",
                values.FirstOrDefault("game_mode", "gm", "serv_gm") ?? "<absent>");
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation(
                    "Password fields on that request: {Fields}",
                    string.Join(
                        ", ",
                        new[] { "game_pass", "server_pass", "serv_server_pass", "password" }
                            .Select(name => values.TryGetValue(name, out var supplied)
                                ? $"{name}={(string.IsNullOrWhiteSpace(supplied) ? "blank" : $"{supplied.Trim().Length} chars")}"
                                : $"{name}=absent")));
            }

            return Text(RoomFailure());
        }

        var centralAdmission = admissions.IssueCentral(profile, room);
        return Text(LegacyWire.RoomOperation(
            room,
            endpointProvider.Current,
            centralAdmission.Signature));
    }

    private static async Task<IResult> GameHostJoinAsync(
        HttpContext context,
        IAdmissionTokenService admissions,
        IGameEndpointProvider endpointProvider,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.GameHost");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        var method = values.FirstOrDefault("method")?.Trim();

        if (!string.Equals(method, "join_game", StringComparison.OrdinalIgnoreCase))
        {
            return UnknownMethod(logger, "/", method, values);
        }

        var admission = admissions.Exchange(
            values.FirstOrDefault("uid", "user_id"),
            values.FirstOrDefault("game_id", "room_id"),
            values.FirstOrDefault("sig"));
        if (admission is null)
        {
            logger.LogWarning("Rejected room-host admission with invalid or expired signature");
            return Text(RoomFailure());
        }

        logger.LogInformation(
            "Issued one-time UDP admission for account {AccountId}, room {RoomId}",
            admission.InternalUserId,
            admission.RoomId);
        return Text(LegacyWire.GameHostJoin(
            endpointProvider.Current,
            admission.Token));
    }

    private static async Task<IResult> ServerRefAsync(
        HttpContext context,
        IBatlaState state,
        IGameEndpointProvider endpointProvider,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.ServerRef");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        var method = values.FirstOrDefault("method")?.Trim().ToLowerInvariant();

        if (logger.IsEnabled(LogLevel.Information))
        {
            var requestedIds = values.FirstOrDefault("ids", "id");
            logger.LogInformation(
                "server_ref {LegacyMethod}: platform={Platform}, uid={UidPresence}, " +
                "ids={IdCount}",
                method ?? "<missing>",
                values.FirstOrDefault("platform") ?? "<absent>",
                values.ContainsKey("uid") ? "present" : "absent",
                string.IsNullOrWhiteSpace(requestedIds)
                    ? "absent"
                    : requestedIds.Split(
                        [',', ';', ':', '|', ' '],
                        StringSplitOptions.RemoveEmptyEntries).Length
                        .ToString(CultureInfo.InvariantCulture));
        }

        if (method == "get_gamedata_xml")
        {
            return Text(LegacyWire.GameDataXml());
        }

        if (method == "get_servers_online")
        {
            return Text(LegacyWire.ServersOnline(endpointProvider.Current.Host));
        }

        if (method == "get_reports_count")
        {
            return Text(LegacyWire.CheatReportsCount());
        }

        if (method == "get_users_info")
        {
            var usersInfoProfile =
                FindProfileByUserId(state, values) ??
                FindProfileByRequestedSteamIds(state, values);
            if (usersInfoProfile is null)
            {
                logger.LogWarning(
                    "Rejected get_users_info because none of the requested Steam identities belongs to a known account");
                return Text(LegacyWire.EmptyUsersInfo());
            }

            var inventory = state.GetRobotInventory(usersInfoProfile.UserId);
            var usersInfo = LegacyWire.UsersInfo(
                usersInfoProfile,
                values.FirstOrDefault("ids", "id", "uid"),
                inventory.SelectedClass);

            logger.LogInformation(
                "get_users_info answered for account {AccountId} with {UserCount} " +
                "user entries, own entry included: {OwnEntryIncluded}",
                usersInfoProfile.Id,
                System.Text.RegularExpressions.Regex.Matches(usersInfo, "<User ").Count,
                usersInfo.Contains(
                    $"<User id=\"{usersInfoProfile.Id}\"",
                    StringComparison.Ordinal));

            return Text(usersInfo);
        }

        var profile = FindProfileByUserId(state, values);
        if (profile is null)
        {
            logger.LogWarning(
                "Rejected legacy method {LegacyMethod} for an unknown account",
                method ?? "<missing>");
            return Text(LegacyWire.EmptyList());
        }

        switch (method)
        {
            case "get_user_energy":
                return Text(LegacyWire.UserEnergy());

            case "get_user_stats":
                return Text(LegacyWire.UserStats(profile));

            case "get_user_devices":
                {
                    RobotInventorySnapshot inventory;
                    if (values.ContainsKey("buyPremium"))
                    {
                        var slot = values.FirstOrDefault("buyPremium");
                        if (!state.TryPurchasePremium(
                                profile.UserId,
                                slot,
                                out var premiumError))
                        {
                            logger.LogWarning(
                                "Rejected premium purchase for account " +
                                "{AccountId}, slot {Slot}: {Reason}",
                                profile.Id,
                                slot ?? "<missing>",
                                premiumError);
                        }
                        else
                        {
                            logger.LogInformation(
                                "Account {AccountId} bought premium slot {Slot}",
                                profile.Id,
                                slot);
                        }

                        inventory = state.GetRobotInventory(profile.UserId);
                    }
                    else if (values.ContainsKey("buyDevice"))
                    {
                        var purchase = state.Purchase(profile.UserId, values);
                        inventory = purchase.Inventory;
                        if (!purchase.Success)
                        {
                            logger.LogWarning(
                                "Rejected shop purchase for account {AccountId}: {Reason}",
                                profile.Id,
                                purchase.Error ?? "unknown reason");
                        }
                    }
                    else
                    {
                        inventory = state.GetRobotInventory(profile.UserId);
                    }

                    return Text(LegacyWire.UserDevices(
                        inventory,
                        state.GetPremiumSeconds(profile.UserId)));
                }

            default:
                return UnknownMethod(logger, "/server_ref.php", method, values);
        }
    }

    private static async Task<IResult> ClientErrorLogAsync(
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.ClientError");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        logger.LogWarning(
            "Client-reported error: {Parameters}",
            LegacyRequestParameters.FormatForLog(values));
        return Text(LegacyWire.EmptyList());
    }

    private static Task<IResult> RoomListAsync(IBatlaState state) =>
        Task.FromResult(Text(LegacyWire.RoomList(state.GetRooms())));

    private static Task<IResult> EmptyCacheAsync() =>
        Task.FromResult(Text(LegacyWire.EmptyList()));

    private static Task<IResult> EmptyNewsAsync() =>
        Task.FromResult(Text(LegacyWire.EmptyNewsXml()));

    private static async Task<IResult> SaveUserSettingsAsync(
        HttpContext context,
        IBatlaState state,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.SaveUserSettings");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);

        var profile = state.FindProfile(
            internalUserId: 0,
            values.FirstOrDefault("uidp", "uid", "user_id"));
        if (profile is null)
        {
            logger.LogWarning("Rejected settings save for an unknown account");
            return Text(LegacyWire.EmptyList());
        }

        var settings = values.FirstOrDefault("setp", "settings", "set");
        if (!state.SaveSettings(profile.UserId, settings))
        {
            logger.LogWarning(
                "Rejected settings save for account {AccountId}: missing or oversized payload",
                profile.Id);
            return Text(LegacyWire.EmptyList());
        }

        logger.LogInformation(
            "Saved client settings for account {AccountId} ({Length} characters)",
            profile.Id,
            settings?.Length ?? 0);
        return Text(LegacyWire.EmptyList());
    }

    private static async Task<IResult> SaveUserLanguageAsync(
        HttpContext context,
        IBatlaState state,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.SaveUserLanguage");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        var profile = FindProfileByUserId(state, values);
        if (profile is null)
        {
            logger.LogWarning("Rejected language save for an unknown account");
            return Text(LegacyWire.EmptyList());
        }

        var language = values.FirstOrDefault("lang", "language");
        if (!state.SaveLanguage(profile.UserId, language))
        {
            logger.LogWarning(
                "Rejected language save for account {AccountId}",
                profile.Id);
            return Text(LegacyWire.EmptyList());
        }

        logger.LogInformation(
            "Saved language for account {AccountId}",
            profile.Id);
        return Text(LegacyWire.EmptyList());
    }

    private static IResult MapBundleAsync(
        string fileName,
        IWebHostEnvironment environment,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.MapBundle");
        if (fileName.Contains('/', StringComparison.Ordinal) ||
            fileName.Contains('\\', StringComparison.Ordinal) ||
            fileName.Contains("..", StringComparison.Ordinal) ||
            !fileName.EndsWith(".unity3d", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Rejected map bundle request for {FileName}", fileName);
            return Results.NotFound();
        }

        var path = Path.Combine(environment.ContentRootPath, "Maps", fileName);
        if (!File.Exists(path))
        {
            logger.LogWarning(
                "Map bundle {FileName} was requested but is not present in {Directory}",
                fileName,
                Path.Combine(environment.ContentRootPath, "Maps"));
            return Results.NotFound();
        }

        logger.LogInformation("Serving map bundle {FileName}", fileName);
        return Results.File(path, "application/octet-stream");
    }

    private static Task<IResult> LegacyXmlAsync(
        string fileName,
        HttpContext context,
        IGameEndpointProvider endpointProvider,
        ILoggerFactory loggerFactory)
    {
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";

        loggerFactory
            .CreateLogger("Batla.Http.LegacyXml")
            .LogInformation("Legacy XML requested: {FileName}", fileName);

        if (fileName.StartsWith("levels", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(Text(LegacyWire.LevelsXml(
                endpointProvider.Current.Host)));
        }

        loggerFactory
            .CreateLogger("Batla.Http.LegacyXml")
            .LogWarning(
                "Unhandled legacy XML request for {FileName}",
                fileName);
        return Task.FromResult(Text(LegacyWire.EmptyList()));
    }

    private static async Task<IResult> SaveRobotConfigurationAsync(
        HttpContext context,
        IBatlaState state,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.SaveRobotConfiguration");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        var profile = FindProfileByUserId(state, values);
        var saved = profile is null
            ? null
            : state.SaveRobotConfiguration(profile.UserId, values);

        if (saved is null)
        {
            logger.LogWarning("Rejected invalid or unowned robot configuration");
        }
        else
        {
            logger.LogInformation(
                "Saved robot class {RobotClass} configuration for account {AccountId}",
                saved.RobotClass,
                profile!.Id);
        }

        return Text(LegacyWire.EmptyList());
    }

    private static async Task<IResult> SaveSelectedRobotClassAsync(
        HttpContext context,
        IBatlaState state,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.SaveSelectedRobotClass");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        var profile = FindProfileByUserId(state, values);
        var robotClass = profile is null
            ? null
            : state.SaveSelectedRobotClass(profile.UserId, values);

        if (robotClass is null)
        {
            logger.LogWarning("Rejected locked or invalid robot class selection");
        }
        else
        {
            logger.LogInformation(
                "Selected robot class {RobotClass} for account {AccountId}",
                robotClass,
                profile!.Id);
        }

        return Text(LegacyWire.EmptyList());
    }

    private static async Task<IResult> UserInfoAsync(
        HttpContext context,
        IBatlaState state,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.UserInfo");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);
        var profile = FindProfileForRead(state, values);
        if (profile is null)
        {
            return Text(LegacyWire.EmptyList());
        }

        var inventory = state.GetRobotInventory(profile.UserId);
        _ = int.TryParse(
            values.FirstOrDefault("class", "robot_class"),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var requestedClass);
        if (!inventory.IsClassUnlocked(requestedClass))
        {
            requestedClass = inventory.SelectedClass;
        }

        return Text(LegacyWire.UserInfo(profile, inventory, requestedClass));
    }

    private static Task<IResult> CombatResultsAsync(
        HttpContext context,
        IBatlaState state)
    {
        var requestedIdentity = context.Request.Query["user_id"].FirstOrDefault();
        _ = long.TryParse(
            requestedIdentity,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var internalId);
        var profile = state.FindProfile(internalId, userId: null);
        var result = profile is null
            ? CombatResultSnapshot.Empty
            : state.GetCombatResult(profile.UserId);
        return Task.FromResult(Text(LegacyWire.CombatResults(result)));
    }

    private static async Task CatchAllAsync(
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Batla.Http.CatchAll");
        var values = await LegacyRequestParameters.ReadAsync(
            context.Request,
            logger,
            context.RequestAborted);

        logger.LogWarning(
            "Unhandled legacy request {Method} {Path}; parameters: {Parameters}",
            context.Request.Method,
            context.Request.Path,
            LegacyRequestParameters.FormatForLog(values));

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync(
            LegacyWire.EmptyList(),
            context.RequestAborted);
    }

    private static PlayerProfile? FindProfileByUserId(
        IBatlaState state,
        IReadOnlyDictionary<string, string> values)
    {
        var identity = values.FirstOrDefault("uid", "user_id", "id");
        return state.FindProfile(
            internalUserId: 0,
            identity);
    }

    private static PlayerProfile? FindProfileForRead(
        IBatlaState state,
        IReadOnlyDictionary<string, string> values)
    {
        var identity = values.FirstOrDefault("uid", "user_id", "id");
        _ = long.TryParse(
            identity,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var internalId);
        return values.ContainsKey("uid")
            ? state.FindProfile(0, identity)
            : state.FindProfile(internalId, userId: null)
              ?? state.FindProfile(0, identity);
    }

    private static PlayerProfile? FindProfileByRequestedSteamIds(
        IBatlaState state,
        IReadOnlyDictionary<string, string> values)
    {
        var requestedIds = values.FirstOrDefault("ids", "id");
        if (string.IsNullOrWhiteSpace(requestedIds))
        {
            return null;
        }

        foreach (var requestedId in requestedIds.Split(
                     [',', ';', ':', '|', ' ', '\t', '\r', '\n'],
                     StringSplitOptions.RemoveEmptyEntries |
                     StringSplitOptions.TrimEntries))
        {
            var profile = state.FindProfileBySteamId(requestedId);
            if (profile is not null)
            {
                return profile;
            }
        }

        return null;
    }

    private static IResult UnknownMethod(
        ILogger logger,
        string path,
        string? method,
        IReadOnlyDictionary<string, string> values)
    {
        logger.LogWarning(
            "Unsupported method {LegacyMethod} at {Path}; parameters: {Parameters}",
            method ?? "<missing>",
            path,
            LegacyRequestParameters.FormatForLog(values));

        return Text(LegacyWire.EmptyList());
    }

    private static string SafeIdentity(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed)
            ? "<missing>"
            : $"<present:{trimmed.Length} chars>";
    }

    private static string RoomFailure() => "3|";

    private static IResult Text(string payload) =>
        Results.Text(
            payload,
            "text/plain; charset=utf-8",
            statusCode: StatusCodes.Status200OK);
}
