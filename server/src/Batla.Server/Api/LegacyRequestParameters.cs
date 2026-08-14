namespace Batla.Server.Api;

internal static class LegacyRequestParameters
{
    private static readonly string[] SensitiveFragments =
        [
            "auth_ticket",
            "password",
            "pass",
            "sig",
            "token",
            "uid",
            "user_id",
            "steam_id",
            "ids"
        ];

    public static async ValueTask<IReadOnlyDictionary<string, string>> ReadAsync(
        HttpRequest request,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in request.Query)
        {
            values[pair.Key] = pair.Value.ToString();
        }

        if (!request.HasFormContentType)
        {
            return values;
        }

        try
        {
            var form = await request.ReadFormAsync(cancellationToken);
            foreach (var pair in form)
            {
                values[pair.Key] = pair.Value.ToString();
            }
        }
        catch (InvalidDataException exception)
        {
            logger.LogWarning(exception, "Could not parse legacy form body for {Path}", request.Path);
        }

        return values;
    }

    public static string? FirstOrDefault(
        this IReadOnlyDictionary<string, string> values,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (values.TryGetValue(name, out var value))
            {
                return value;
            }
        }

        return null;
    }

    public static string FormatForLog(IReadOnlyDictionary<string, string> values) =>
        FormatForLog(values, DefaultMaximumLoggedCharacters);

    public static string FormatForLog(
        IReadOnlyDictionary<string, string> values,
        int maximumValueLength) =>
        string.Join(
            ", ",
            values.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => IsSensitive(pair.Key)
                    ? $"{pair.Key}=<redacted>"
                    : $"{pair.Key}={Abbreviate(pair.Value, maximumValueLength)}"));

    private const int DefaultMaximumLoggedCharacters = 256;

    public const int DiagnosticMaximumLoggedCharacters = 8192;

    private static string Abbreviate(string value, int maxLoggedCharacters) =>
        value.Length <= maxLoggedCharacters
            ? value
            : $"{value[..maxLoggedCharacters]}... <{value.Length} chars>";

    private static bool IsSensitive(string key) =>
        SensitiveFragments.Any(fragment => key.Contains(fragment, StringComparison.OrdinalIgnoreCase));
}
