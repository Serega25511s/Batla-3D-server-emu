using System.Globalization;
using System.Text.Json;
using Batla.Server.Contracts;
using Batla.Server.Models;

namespace Batla.Server.Services;

public sealed class ConfiguredSteamTicketValidator(
    BatlaServerOptions options,
    SteamWebApiClient webApiClient,
    ISteamGameServerTicketValidator gameServerValidator,
    ILogger<ConfiguredSteamTicketValidator> logger) : ISteamTicketValidator
{
    private const ulong FirstIndividualSteamId = 76_561_197_960_265_728UL;

    public async Task<SteamTicketValidationResult> ValidateAsync(
        string? claimedSteamId,
        string? base64Ticket,
        CancellationToken cancellationToken)
    {
        if (!TryReadSteamId(claimedSteamId, out var steamId))
        {
            return SteamTicketValidationResult.Rejected("invalid SteamID");
        }

        if (string.Equals(
                options.Authentication.Mode,
                "Development",
                StringComparison.Ordinal))
        {
            if (TryDecodeTicket(base64Ticket, out var developmentTicket))
            {
                logger.LogInformation(
                    "Development login received a decodable legacy Steam ticket ({TicketBytes} bytes)",
                    developmentTicket.Length);
            }
            else
            {
                logger.LogWarning(
                    "Development login accepted a legacy Steam ticket with shape {TicketShape}; remote Steam validation would reject it",
                    DescribeTicketShape(base64Ticket));
            }

            return SteamTicketValidationResult.Accepted(
                steamId.ToString(CultureInfo.InvariantCulture));
        }

        if (!TryDecodeTicket(base64Ticket, out var ticket))
        {
            return SteamTicketValidationResult.Rejected("invalid auth ticket");
        }

        if (string.Equals(
                options.Authentication.Mode,
                "SteamGameServer",
                StringComparison.Ordinal))
        {
            return await gameServerValidator.ValidateAsync(
                steamId,
                ticket,
                cancellationToken);
        }

        var key = Environment.GetEnvironmentVariable(
            options.Authentication.PublisherKeyEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(key))
        {
            logger.LogError(
                "SteamWebApi authentication is enabled, but the configured publisher-key environment variable is missing");
            return SteamTicketValidationResult.Rejected(
                "Steam validation is not configured");
        }

        try
        {
            var endpoint = BuildValidationUri(
                key,
                options.Authentication.SteamAppId,
                Convert.ToHexString(ticket));
            using var response = await webApiClient.GetAsync(
                endpoint,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Steam ticket validation returned HTTP {StatusCode}",
                    (int)response.StatusCode);
                return SteamTicketValidationResult.Rejected(
                    "Steam rejected the auth ticket");
            }

            await using var body = await response.Content.ReadAsStreamAsync(
                cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                body,
                cancellationToken: cancellationToken);
            if (!TryReadValidatedSteamId(
                    document.RootElement,
                    out var validatedSteamId,
                    out var ownerSteamId,
                    out var rejectionReason))
            {
                logger.LogWarning(
                    "Steam ticket validation response was rejected ({Reason})",
                    rejectionReason);
                return SteamTicketValidationResult.Rejected(
                    "Steam rejected the auth ticket");
            }

            if (validatedSteamId != steamId)
            {
                logger.LogWarning(
                    "Steam ticket identity mismatch (claimed {ClaimedSteamId}, validated {ValidatedSteamId}, owner {OwnerSteamId})",
                    MaskSteamId(steamId),
                    MaskSteamId(validatedSteamId),
                    ownerSteamId == 0
                        ? "<absent>"
                        : MaskSteamId(ownerSteamId));
                return SteamTicketValidationResult.Rejected(
                    "Steam identity does not match");
            }

            return SteamTicketValidationResult.Accepted(
                validatedSteamId.ToString(CultureInfo.InvariantCulture));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return SteamTicketValidationResult.Rejected(
                "Steam validation timed out");
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "Steam ticket validation failed ({ExceptionType}); ticket, request URI, and key were not logged",
                exception.GetType().Name);
            return SteamTicketValidationResult.Rejected(
                "Steam validation is unavailable");
        }
    }

    private Uri BuildValidationUri(
        string key,
        uint appId,
        string hexadecimalTicket)
    {
        var separator = options.Authentication.WebApiEndpoint.Contains(
            '?',
            StringComparison.Ordinal)
            ? '&'
            : '?';
        return new Uri(
            options.Authentication.WebApiEndpoint +
            separator +
            "key=" + Uri.EscapeDataString(key) +
            "&appid=" + appId.ToString(CultureInfo.InvariantCulture) +
            "&ticket=" + Uri.EscapeDataString(hexadecimalTicket),
            UriKind.Absolute);
    }

    private static bool TryReadSteamId(string? value, out ulong steamId) =>
        ulong.TryParse(
            value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out steamId) &&
        steamId >= FirstIndividualSteamId;

    private static bool TryDecodeTicket(string? value, out byte[] ticket)
    {
        ticket = [];
        if (string.IsNullOrWhiteSpace(value) || value.Length > 8_192)
        {
            return false;
        }

        try
        {
            ticket = Convert.FromBase64String(value);
            return ticket.Length is > 0 and <= 1_024;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string DescribeTicketShape(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "empty";
        }

        if (value.Length > 8_192)
        {
            return $"oversized Base64 text ({value.Length} characters)";
        }

        try
        {
            var decodedLength = Convert.FromBase64String(value).Length;
            return decodedLength == 0
                ? "zero decoded bytes"
                : $"unsupported decoded length ({decodedLength} bytes)";
        }
        catch (FormatException)
        {
            return $"invalid Base64 text ({value.Length} characters)";
        }
    }

    private static string MaskSteamId(ulong steamId)
    {
        var text = steamId.ToString(CultureInfo.InvariantCulture);
        return text.Length <= 4
            ? "<redacted>"
            : $"***{text[^4..]}";
    }

    private static bool TryReadValidatedSteamId(
        JsonElement root,
        out ulong steamId,
        out ulong ownerSteamId,
        out string rejectionReason)
    {
        steamId = 0;
        ownerSteamId = 0;
        rejectionReason = "malformed response";
        if (!root.TryGetProperty("response", out var response))
        {
            return false;
        }

        if (response.TryGetProperty("error", out var error))
        {
            var errorCode = error.TryGetProperty("errorcode", out var errorCodeElement)
                ? DescribeJsonScalar(errorCodeElement)
                : "<absent>";
            rejectionReason = $"Steam error code {errorCode}";
            return false;
        }

        if (!response.TryGetProperty("params", out var parameters))
        {
            rejectionReason = "missing params";
            return false;
        }

        if (!parameters.TryGetProperty("result", out var result) ||
            result.ValueKind != JsonValueKind.String ||
            !string.Equals(
                result.GetString(),
                "OK",
                StringComparison.OrdinalIgnoreCase))
        {
            rejectionReason = "result was not OK";
            return false;
        }

        if (!parameters.TryGetProperty("steamid", out var steamIdElement) ||
            !TryReadUInt64(steamIdElement, out steamId))
        {
            rejectionReason = "missing or invalid steamid";
            return false;
        }

        if (parameters.TryGetProperty("vacbanned", out var vacBanned) &&
            vacBanned.ValueKind == JsonValueKind.True)
        {
            rejectionReason = "VAC-banned account";
            return false;
        }

        if (parameters.TryGetProperty("publisherbanned", out var publisherBanned) &&
            publisherBanned.ValueKind == JsonValueKind.True)
        {
            rejectionReason = "publisher-banned account";
            return false;
        }

        if (parameters.TryGetProperty("ownersteamid", out var ownerSteamIdElement))
        {
            _ = TryReadUInt64(ownerSteamIdElement, out ownerSteamId);
        }

        rejectionReason = string.Empty;
        return true;
    }

    private static bool TryReadUInt64(JsonElement element, out ulong value)
    {
        value = 0;
        return element.ValueKind switch
        {
            JsonValueKind.String => ulong.TryParse(
                element.GetString(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out value),
            JsonValueKind.Number => element.TryGetUInt64(out value),
            _ => false
        };
    }

    private static string DescribeJsonScalar(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.String => element.GetString() is { Length: > 0 } text &&
                                    text.Length <= 16 &&
                                    text.All(char.IsAsciiLetterOrDigit)
                ? text
                : "<redacted>",
            JsonValueKind.Number when element.TryGetInt32(out var number) =>
                number.ToString(CultureInfo.InvariantCulture),
            _ => "<unsupported>"
        };
}
