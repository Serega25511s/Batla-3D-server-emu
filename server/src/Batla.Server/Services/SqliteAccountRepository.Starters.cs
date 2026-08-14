using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    private static void GrantStarterContent(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId)
    {
        using (var robot = CreateCommand(
                   connection,
                   transaction,
                   """
                   INSERT OR IGNORE INTO unlocked_classes(account_id, robot_class)
                   VALUES($account_id, $robot_class);

                   INSERT OR IGNORE INTO robot_loadouts(
                       account_id, robot_class, configuration, pallet,
                       pallet_color, pallet_scheme, smile)
                   VALUES(
                       $account_id, $robot_class, $configuration, $pallet,
                       0, 0, $smile);
                   """))
        {
            robot.Parameters.Add("$account_id", SqliteType.Integer);
            robot.Parameters.Add("$robot_class", SqliteType.Integer);
            robot.Parameters.Add("$configuration", SqliteType.Text);
            robot.Parameters.AddWithValue(
                "$pallet",
                StarterAccountCatalog.DefaultPallet);
            robot.Parameters.AddWithValue(
                "$smile",
                StarterAccountCatalog.DefaultSmile);

            foreach (var starter in StarterAccountCatalog.RobotClasses)
            {
                robot.Parameters["$account_id"].Value = accountId;
                robot.Parameters["$robot_class"].Value = starter.RobotClass;
                robot.Parameters["$configuration"].Value = starter.Configuration;
                robot.ExecuteNonQuery();

                InsertOwnedRowsIgnore(
                    connection,
                    transaction,
                    "owned_devices",
                    "device_id",
                    accountId,
                    starter.DeviceIds);
            }
        }

        InsertOwnedRowsIgnore(
            connection,
            transaction,
            "owned_weapons",
            "weapon_id",
            accountId,
            StarterAccountCatalog.BaseWeaponIds);
    }
}
