using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Batla.Server.Models;
using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    public PlayerProfile UpsertSteamAccount(
        string steamId,
        string playerName,
        string language)
    {
        if (!ulong.TryParse(
                steamId?.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsedSteamId) ||
            parsedSteamId == 0)
        {
            throw new ArgumentException(
                "A valid non-zero numeric Steam ID is required.",
                nameof(steamId));
        }

        var normalizedSteamId = parsedSteamId.ToString(CultureInfo.InvariantCulture);
        return UpsertAccount(
            steamId: normalizedSteamId,
            developmentKey: null,
            displayName: NormalizeDisplayName(playerName),
            language: NormalizeLanguage(language));
    }

    public PlayerProfile UpsertDevelopmentAccount(
        string playerName,
        string language)
    {
        var displayName = NormalizeDisplayName(playerName);
        var developmentKey = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    displayName.Normalize(NormalizationForm.FormKC)
                        .ToUpperInvariant())));

        return UpsertAccount(
            steamId: null,
            developmentKey,
            displayName,
            NormalizeLanguage(language));
    }

    public PlayerProfile? FindByUserId(string? userId)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null)
        {
            return null;
        }

        using var connection = OpenConnection();
        using var command = CreateCommand(
            connection,
            transaction: null,
            """
            SELECT id, uid, COALESCE(steam_id, ''), name, settings, language,
                   level, experience, gold, diamonds
            FROM accounts
            WHERE uid = $uid;
            """);
        command.Parameters.AddWithValue("$uid", normalizedUserId);
        return ReadSingleProfile(command);
    }

    public PlayerProfile? FindBySteamId(string? steamId)
    {
        if (!ulong.TryParse(
                steamId?.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsedSteamId) ||
            parsedSteamId == 0)
        {
            return null;
        }

        using var connection = OpenConnection();
        using var command = CreateCommand(
            connection,
            transaction: null,
            """
            SELECT id, uid, COALESCE(steam_id, ''), name, settings, language,
                   level, experience, gold, diamonds
            FROM accounts
            WHERE steam_id = $steam_id;
            """);
        command.Parameters.AddWithValue(
            "$steam_id",
            parsedSteamId.ToString(CultureInfo.InvariantCulture));
        return ReadSingleProfile(command);
    }

    public PlayerProfile? FindByIdentity(long internalUserId, string? userId)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (internalUserId <= 0 && normalizedUserId is null)
        {
            return null;
        }

        using var connection = OpenConnection();
        var predicate = internalUserId > 0 && normalizedUserId is not null
            ? "id = $id AND uid = $uid"
            : internalUserId > 0
                ? "id = $id"
                : "uid = $uid";
        using var command = CreateCommand(
            connection,
            transaction: null,
            $"""
             SELECT id, uid, COALESCE(steam_id, ''), name, settings, language,
                    level, experience, gold, diamonds
             FROM accounts
             WHERE {predicate};
             """);
        if (internalUserId > 0)
        {
            command.Parameters.AddWithValue("$id", internalUserId);
        }

        if (normalizedUserId is not null)
        {
            command.Parameters.AddWithValue("$uid", normalizedUserId);
        }

        return ReadSingleProfile(command);
    }

    private PlayerProfile UpsertAccount(
        string? steamId,
        string? developmentKey,
        string displayName,
        string language)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        var identityPredicate = steamId is not null
            ? "steam_id = $identity"
            : "development_key = $identity";
        using var find = CreateCommand(
            connection,
            transaction,
            $"""
             SELECT id
             FROM accounts
             WHERE {identityPredicate};
             """);
        find.Parameters.AddWithValue(
            "$identity",
            (object?)steamId ?? developmentKey!);
        var existingId = find.ExecuteScalar();

        long accountId;
        if (existingId is null || existingId is DBNull)
        {
            accountId = InsertAccount(
                connection,
                transaction,
                steamId,
                developmentKey,
                displayName,
                language);
            SeedNewAccount(connection, transaction, accountId);
        }
        else
        {
            accountId = Convert.ToInt64(existingId, CultureInfo.InvariantCulture);
            using var update = CreateCommand(
                connection,
                transaction,
                """
                UPDATE accounts
                SET name = $name,
                    language = $language,
                    updated_utc = unixepoch()
                WHERE id = $account_id;
                """);
            update.Parameters.AddWithValue("$name", displayName);
            update.Parameters.AddWithValue("$language", language);
            update.Parameters.AddWithValue("$account_id", accountId);
            update.ExecuteNonQuery();
        }

        var profile = ReadProfileById(connection, transaction, accountId)
            ?? throw new InvalidOperationException(
                "The account was not readable after it was created or updated.");
        transaction.Commit();
        return profile;
    }

    private static long InsertAccount(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string? steamId,
        string? developmentKey,
        string displayName,
        string language)
    {
        using var insert = CreateCommand(
            connection,
            transaction,
            """
            INSERT INTO accounts(
                uid, steam_id, development_key, name, settings, language,
                level, experience, gold, diamonds, selected_class,
                created_utc, updated_utc)
            VALUES(
                $temporary_uid, $steam_id, $development_key, $name, '', $language,
                1, 0, 0, 0, $selected_class, unixepoch(), unixepoch());
            SELECT last_insert_rowid();
            """);
        insert.Parameters.AddWithValue(
            "$temporary_uid",
            $"pending-{Guid.NewGuid():N}");
        insert.Parameters.AddWithValue(
            "$steam_id",
            (object?)steamId ?? DBNull.Value);
        insert.Parameters.AddWithValue(
            "$development_key",
            (object?)developmentKey ?? DBNull.Value);
        insert.Parameters.AddWithValue("$name", displayName);
        insert.Parameters.AddWithValue("$language", language);
        insert.Parameters.AddWithValue(
            "$selected_class",
            StarterAccountCatalog.DefaultSelectedRobotClass);
        var accountId = Convert.ToInt64(
            insert.ExecuteScalar(),
            CultureInfo.InvariantCulture);

        var publicUserId = steamId is null
            ? accountId.ToString(CultureInfo.InvariantCulture)
            : CreateUniquePublicUserId(
                connection,
                transaction);
        using var setUid = CreateCommand(
            connection,
            transaction,
            """
            UPDATE accounts
            SET uid = $uid
            WHERE id = $account_id;
            """);
        setUid.Parameters.AddWithValue("$uid", publicUserId);
        setUid.Parameters.AddWithValue("$account_id", accountId);
        setUid.ExecuteNonQuery();
        return accountId;
    }

    private static string CreateUniquePublicUserId(
        SqliteConnection connection,
        SqliteTransaction transaction)
    {
        const ulong firstValue = 100_000_000_000_000_000UL;
        const ulong valueCount = 900_000_000_000_000_000UL;
        Span<byte> randomBytes = stackalloc byte[sizeof(ulong)];

        while (true)
        {
            RandomNumberGenerator.Fill(randomBytes);
            var candidate = (
                    firstValue +
                    BitConverter.ToUInt64(randomBytes) % valueCount)
                .ToString(CultureInfo.InvariantCulture);
            using var command = CreateCommand(
                connection,
                transaction,
                """
                SELECT 1
                FROM accounts
                WHERE uid = $uid
                LIMIT 1;
                """);
            command.Parameters.AddWithValue("$uid", candidate);
            if (command.ExecuteScalar() is null)
            {
                return candidate;
            }
        }
    }

    private static void SeedNewAccount(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId)
    {
        GrantStarterContent(
            connection,
            transaction,
            accountId);

        using var inventory = CreateCommand(
            connection,
            transaction,
            """
            INSERT INTO inventory_items(account_id, item_id, count)
            VALUES($account_id, $item_id, 0);
            """);
        inventory.Parameters.Add("$account_id", SqliteType.Integer);
        inventory.Parameters.Add("$item_id", SqliteType.Integer);
        foreach (var itemId in StarterAccountCatalog.InventoryItemIds)
        {
            inventory.Parameters["$account_id"].Value = accountId;
            inventory.Parameters["$item_id"].Value = itemId;
            inventory.ExecuteNonQuery();
        }
    }

    private static void InsertOwnedRowsIgnore(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string table,
        string valueColumn,
        long accountId,
        IEnumerable<int> values)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            $"""
             INSERT OR IGNORE INTO {table}(account_id, {valueColumn})
             VALUES($account_id, $value);
             """);
        command.Parameters.Add("$account_id", SqliteType.Integer);
        command.Parameters.Add("$value", SqliteType.Integer);
        foreach (var value in values)
        {
            command.Parameters["$account_id"].Value = accountId;
            command.Parameters["$value"].Value = value;
            command.ExecuteNonQuery();
        }
    }

    private static AccountState? ReadAccountState(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string userId)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            SELECT id, selected_class, level, experience, gold, diamonds
            FROM accounts
            WHERE uid = $uid;
            """);
        command.Parameters.AddWithValue("$uid", userId);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new AccountState(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt64(3),
                reader.GetInt64(4),
                reader.GetInt64(5))
            : null;
    }

    private static long? FindAccountId(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string userId)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            SELECT id
            FROM accounts
            WHERE uid = $uid;
            """);
        command.Parameters.AddWithValue("$uid", userId);
        var value = command.ExecuteScalar();
        return value is null || value is DBNull
            ? null
            : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static PlayerProfile? ReadProfileById(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            SELECT id, uid, COALESCE(steam_id, ''), name, settings, language,
                   level, experience, gold, diamonds
            FROM accounts
            WHERE id = $account_id;
            """);
        command.Parameters.AddWithValue("$account_id", accountId);
        return ReadSingleProfile(command);
    }

    private static PlayerProfile? ReadSingleProfile(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new PlayerProfile(
                reader.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetInt32(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.GetInt64(9))
            : null;
    }
}
