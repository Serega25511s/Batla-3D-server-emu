using System.Globalization;
using System.Text.Json;
using Batla.Server.Contracts;

namespace Batla.Server.Services;

public sealed class ConfiguredSteamDlcOwnershipVerifier(
    BatlaServerOptions options,
    SteamWebApiClient webApiClient,
    ISteamGameServerTicketValidator gameServerValidator,
    ILogger<ConfiguredSteamDlcOwnershipVerifier> logger)
    : ISteamDlcOwnershipVerifier
{
    public const int ScoutDlcAppId = 353570;
    public const int TankDlcAppId = 353571;

    private const string OwnershipEndpoint =
        "https://partner.steam-api.com/ISteamUser/CheckAppOwnership/v4/";

    private static readonly int[] KnownDlcAppIds =
    [
        ScoutDlcAppId,
        TankDlcAppId
    ];

    public async Task<IReadOnlySet<int>> GetOwnedDlcAppIdsAsync(
        string steamId,
        CancellationToken cancellationToken)
    {
        if (string.Equals(
                options.Authentication.Mode,
                "Development",
                StringComparison.Ordinal))
        {
            return options.Authentication.DevelopmentOwnedDlcAppIds
                .Where(KnownDlcAppIds.Contains)
                .ToHashSet();
        }

        if (!ulong.TryParse(
                steamId,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsedSteamId))
        {
            logger.LogWarning(
                "Skipped Steam DLC ownership checks for an invalid validated identity");
            return new HashSet<int>();
        }

        if (string.Equals(
                options.Authentication.Mode,
                "SteamGameServer",
                StringComparison.Ordinal))
        {
            return await gameServerValidator.GetOwnedDlcAppIdsAsync(
                parsedSteamId,
                KnownDlcAppIds,
                cancellationToken);
        }

        var key = Environment.GetEnvironmentVariable(
            options.Authentication.PublisherKeyEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(key))
        {
            logger.LogError(
                "Steam DLC ownership checks are enabled, but the configured publisher-key environment variable is missing");
            return new HashSet<int>();
        }

        var ownedDlcAppIds = new HashSet<int>();
        foreach (var dlcAppId in KnownDlcAppIds)
        {
            if (await OwnsDlcAsync(
                    steamId,
                    dlcAppId,
                    key,
                    cancellationToken))
            {
                ownedDlcAppIds.Add(dlcAppId);
            }
        }

        return ownedDlcAppIds;
    }

    private async Task<bool> OwnsDlcAsync(
        string steamId,
        int dlcAppId,
        string publisherKey,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await webApiClient.GetAsync(
                BuildOwnershipUri(
                    publisherKey,
                    steamId,
                    dlcAppId),
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Steam DLC ownership check for app {DlcAppId} returned HTTP {StatusCode}",
                    dlcAppId,
                    (int)response.StatusCode);
                return false;
            }

            await using var body = await response.Content.ReadAsStreamAsync(
                cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                body,
                cancellationToken: cancellationToken);
            return document.RootElement.TryGetProperty(
                       "appownership",
                       out var ownership) &&
                   ownership.TryGetProperty("ownsapp", out var ownsApp) &&
                   ownsApp.ValueKind == JsonValueKind.True;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "Steam DLC ownership check for app {DlcAppId} failed ({ExceptionType}); request URI and key were not logged",
                dlcAppId,
                exception.GetType().Name);
            return false;
        }
    }

    private static Uri BuildOwnershipUri(
        string publisherKey,
        string steamId,
        int dlcAppId) =>
        new(
            OwnershipEndpoint +
            "?key=" + Uri.EscapeDataString(publisherKey.Trim()) +
            "&steamid=" + Uri.EscapeDataString(steamId) +
            "&appid=" + dlcAppId.ToString(CultureInfo.InvariantCulture),
            UriKind.Absolute);
}
