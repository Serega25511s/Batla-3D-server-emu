namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    private const int MaximumSettingsLength = 8192;

    public bool SaveSettings(string? userId, string? settings)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null || settings is null)
        {
            return false;
        }

        if (settings.Length > MaximumSettingsLength)
        {
            return false;
        }

        using var connection = OpenConnection();
        using var command = CreateCommand(
            connection,
            transaction: null,
            """
            UPDATE accounts
            SET settings = $settings,
                updated_utc = unixepoch()
            WHERE uid = $uid;
            """);
        command.Parameters.AddWithValue("$settings", settings);
        command.Parameters.AddWithValue("$uid", normalizedUserId);
        return command.ExecuteNonQuery() == 1;
    }

    public bool SaveLanguage(string? userId, string? language)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null ||
            string.IsNullOrWhiteSpace(language) ||
            language.Length > 8)
        {
            return false;
        }

        using var connection = OpenConnection();
        using var command = CreateCommand(
            connection,
            transaction: null,
            """
            UPDATE accounts
            SET language = $language,
                updated_utc = unixepoch()
            WHERE uid = $uid;
            """);
        command.Parameters.AddWithValue("$language", language.Trim());
        command.Parameters.AddWithValue("$uid", normalizedUserId);
        return command.ExecuteNonQuery() == 1;
    }
}
