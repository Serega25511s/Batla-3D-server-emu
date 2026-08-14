using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    private const int ScoutDlcAppId = 353570;
    private const int TankDlcAppId = 353571;

    private static readonly IReadOnlyDictionary<int, int> SteamDlcRobotClasses =
        new Dictionary<int, int>
        {
            [ScoutDlcAppId] = 2,
            [TankDlcAppId] = 3
        };

    public IReadOnlySet<int> ApplyAuthenticatedSteamDlcEntitlements(
        string userId,
        IReadOnlySet<int> ownedDlcAppIds)
    {
        var normalizedUserId = RequireUserId(userId);
        ArgumentNullException.ThrowIfNull(ownedDlcAppIds);
        var confirmations = ownedDlcAppIds
            .Where(SteamDlcRobotClasses.ContainsKey)
            .Select(appId => (
                DlcAppId: appId,
                RobotClass: SteamDlcRobotClasses[appId]))
            .ToArray();
        using (var connection = OpenConnection())
        using (var transaction = connection.BeginTransaction(deferred: false))
        {
            var accountId = FindSteamAccountId(
                connection,
                transaction,
                normalizedUserId)
                ?? throw new UnauthorizedAccessException(
                    "Steam DLC entitlements require an authenticated Steam account.");

            foreach (var confirmation in confirmations)
            {
                RecordDlcConfirmation(
                    connection,
                    transaction,
                    accountId,
                    confirmation.DlcAppId,
                    confirmation.RobotClass);
            }

            transaction.Commit();
        }

        return GetInventory(normalizedUserId).UnlockedClasses;
    }

    private static long? FindSteamAccountId(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string userId)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            SELECT id
            FROM accounts
            WHERE uid = $uid
              AND steam_id IS NOT NULL;
            """);
        command.Parameters.AddWithValue("$uid", userId);
        var value = command.ExecuteScalar();
        return value is null || value is DBNull
            ? null
            : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static void RecordDlcConfirmation(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        int dlcAppId,
        int robotClass)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            INSERT INTO steam_dlc_entitlements(
                account_id, dlc_app_id, robot_class,
                first_confirmed_utc, last_confirmed_utc)
            VALUES(
                $account_id, $dlc_app_id, $robot_class,
                unixepoch(), unixepoch())
            ON CONFLICT(account_id, dlc_app_id) DO UPDATE SET
                robot_class = excluded.robot_class,
                last_confirmed_utc = unixepoch();
            """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$dlc_app_id", dlcAppId);
        command.Parameters.AddWithValue("$robot_class", robotClass);
        command.ExecuteNonQuery();
    }
}
