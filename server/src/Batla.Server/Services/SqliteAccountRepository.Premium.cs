using Batla.Server.Models;
using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    public IReadOnlyDictionary<int, long> GetPremiumSeconds(string? userId)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null)
        {
            return new Dictionary<int, long>();
        }

        using var connection = OpenConnection();
        using var command = CreateCommand(
            connection,
            transaction: null,
            """
            SELECT slot, expires_utc - unixepoch()
            FROM premium_slots AS premium
            INNER JOIN accounts AS account ON account.id = premium.account_id
            WHERE account.uid = $uid AND premium.expires_utc > unixepoch();
            """);
        command.Parameters.AddWithValue("$uid", normalizedUserId);
        using var reader = command.ExecuteReader();
        var remaining = new Dictionary<int, long>();
        while (reader.Read())
        {
            remaining[reader.GetInt32(0)] = Math.Max(0L, reader.GetInt64(1));
        }

        return remaining;
    }

    public PremiumEffects GetPremiumEffects(string? userId) =>
        GetPremiumSeconds(userId) is { Count: > 0 } slots
            ? new PremiumEffects(slots.Keys)
            : PremiumEffects.None;

    public bool GrantPremium(string? userId, int slot, TimeSpan duration)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null ||
            slot is < 1 or > 14 ||
            duration <= TimeSpan.Zero)
        {
            return false;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (!TryGetAccountId(
                connection,
                transaction,
                normalizedUserId,
                out var accountId))
        {
            return false;
        }

        using (var grant = CreateCommand(
                   connection,
                   transaction,
                   """
                   INSERT INTO premium_slots(account_id, slot, expires_utc)
                   VALUES($account_id, $slot, unixepoch() + $seconds)
                   ON CONFLICT(account_id, slot) DO UPDATE SET
                       expires_utc = MAX(expires_utc, unixepoch()) + $seconds;
                   """))
        {
            grant.Parameters.AddWithValue("$account_id", accountId);
            grant.Parameters.AddWithValue("$slot", slot);
            grant.Parameters.AddWithValue(
                "$seconds",
                (long)duration.TotalSeconds);
            grant.ExecuteNonQuery();
        }

        transaction.Commit();
        return true;
    }

    private static bool TryGetAccountId(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string userId,
        out long accountId)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            "SELECT id FROM accounts WHERE uid = $uid;");
        command.Parameters.AddWithValue("$uid", userId);
        var result = command.ExecuteScalar();
        if (result is null || result is DBNull)
        {
            accountId = 0;
            return false;
        }

        accountId = Convert.ToInt64(result);
        return true;
    }

    private const int PremiumPriceDiamonds = 10;

    private static readonly TimeSpan PremiumDuration = TimeSpan.FromDays(7);

    public bool TryPurchasePremium(
        string? userId,
        string? slotValue,
        out string error)
    {
        error = string.Empty;
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null)
        {
            error = "Unknown account.";
            return false;
        }

        if (!int.TryParse(
                slotValue,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var slot) ||
            (slot is < 1 or > 14 && slot != 999))
        {
            error = "Unsupported premium slot.";
            return false;
        }

        var slots = slot == 999
            ? Enumerable.Range(1, 14).ToArray()
            : [slot];

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        var account = ReadAccountState(connection, transaction, normalizedUserId);
        if (account is null)
        {
            error = "Unknown account.";
            return false;
        }

        var price = checked(PremiumPriceDiamonds * (long)slots.Length);
        if (account.Diamonds < price)
        {
            error = "Insufficient funds.";
            return false;
        }

        using (var debit = CreateCommand(
                   connection,
                   transaction,
                   """
                   UPDATE accounts
                   SET diamonds = diamonds - $price,
                       updated_utc = unixepoch()
                   WHERE id = $account_id AND diamonds >= $price;
                   """))
        {
            debit.Parameters.AddWithValue("$price", price);
            debit.Parameters.AddWithValue("$account_id", account.Id);
            if (debit.ExecuteNonQuery() != 1)
            {
                error = "Insufficient funds.";
                return false;
            }
        }

        foreach (var purchased in slots)
        {
            using var grant = CreateCommand(
                connection,
                transaction,
                """
                INSERT INTO premium_slots(account_id, slot, expires_utc)
                VALUES($account_id, $slot, unixepoch() + $seconds)
                ON CONFLICT(account_id, slot) DO UPDATE SET
                    expires_utc = MAX(expires_utc, unixepoch()) + $seconds;
                """);
            grant.Parameters.AddWithValue("$account_id", account.Id);
            grant.Parameters.AddWithValue("$slot", purchased);
            grant.Parameters.AddWithValue(
                "$seconds",
                (long)PremiumDuration.TotalSeconds);
            grant.ExecuteNonQuery();
        }

        transaction.Commit();
        return true;
    }
}
