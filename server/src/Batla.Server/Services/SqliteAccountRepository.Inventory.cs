using Batla.Server.Models;
using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    public RobotInventorySnapshot GetInventory(string userId)
    {
        var normalizedUserId = RequireUserId(userId);
        using var connection = OpenConnection();
        var accountId = FindAccountId(connection, transaction: null, normalizedUserId);
        if (accountId is null)
        {
            throw new KeyNotFoundException(
                $"Account '{normalizedUserId}' does not exist.");
        }

        return ReadInventory(connection, transaction: null, accountId.Value);
    }

    public bool TryConsumeInventoryItem(
        string userId,
        int itemId,
        int amount)
    {
        if (itemId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(itemId),
                "Inventory item ID must be positive.");
        }

        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amount),
                "Consumed inventory amount must be positive.");
        }

        var normalizedUserId = RequireUserId(userId);
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        var accountId = FindAccountId(
            connection,
            transaction,
            normalizedUserId)
            ?? throw new KeyNotFoundException(
                $"Account '{normalizedUserId}' does not exist.");

        using var consume = CreateCommand(
            connection,
            transaction,
            """
            UPDATE inventory_items
            SET count = count - $amount
            WHERE account_id = $account_id
              AND item_id = $item_id
              AND count >= $amount;
            """);
        consume.Parameters.AddWithValue("$amount", amount);
        consume.Parameters.AddWithValue("$account_id", accountId);
        consume.Parameters.AddWithValue("$item_id", itemId);
        var consumed = consume.ExecuteNonQuery() == 1;
        transaction.Commit();
        return consumed;
    }

    private static bool OwnsIntegerProduct(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string table,
        string valueColumn,
        long accountId,
        int value)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            $"""
             SELECT 1
             FROM {table}
             WHERE account_id = $account_id AND {valueColumn} = $value
             LIMIT 1;
             """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$value", value);
        return command.ExecuteScalar() is not null;
    }

    private static bool OwnsNamedGood(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string good,
        string name)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            SELECT 1
            FROM owned_goods
            WHERE account_id = $account_id
              AND good = $good
              AND name = $name
            LIMIT 1;
            """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$good", good);
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is not null;
    }

    private static RobotInventorySnapshot ReadInventory(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        long accountId)
    {
        int selectedClass;
        long gold;
        long diamonds;
        using (var account = CreateCommand(
                   connection,
                   transaction,
                   """
                   SELECT selected_class, gold, diamonds
                   FROM accounts
                   WHERE id = $account_id;
                   """))
        {
            account.Parameters.AddWithValue("$account_id", accountId);
            using var reader = account.ExecuteReader();
            if (!reader.Read())
            {
                throw new KeyNotFoundException(
                    $"Account ID '{accountId}' does not exist.");
            }

            selectedClass = reader.GetInt32(0);
            gold = reader.GetInt64(1);
            diamonds = reader.GetInt64(2);
        }

        var loadouts = new List<RobotLoadout>();
        using (var loadoutCommand = CreateCommand(
                   connection,
                   transaction,
                   """
                   SELECT robot_class, configuration, pallet,
                          pallet_color, pallet_scheme, smile
                   FROM robot_loadouts
                   WHERE account_id = $account_id
                   ORDER BY robot_class;
                   """))
        {
            loadoutCommand.Parameters.AddWithValue("$account_id", accountId);
            using var reader = loadoutCommand.ExecuteReader();
            while (reader.Read())
            {
                loadouts.Add(new RobotLoadout(
                    reader.GetInt32(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt32(3),
                    reader.GetInt32(4),
                    reader.GetString(5)));
            }
        }

        var classes = ReadIntegerSet(
            connection,
            transaction,
            "unlocked_classes",
            "robot_class",
            accountId);
        var devices = ReadIntegerSet(
            connection,
            transaction,
            "owned_devices",
            "device_id",
            accountId);
        var weapons = ReadIntegerSet(
            connection,
            transaction,
            "owned_weapons",
            "weapon_id",
            accountId);

        var upgrades = new List<WeaponUpgradeOwnership>();
        using (var upgradeCommand = CreateCommand(
                   connection,
                   transaction,
                   """
                   SELECT upgrade_id, active
                   FROM weapon_upgrades
                   WHERE account_id = $account_id
                   ORDER BY upgrade_id;
                   """))
        {
            upgradeCommand.Parameters.AddWithValue("$account_id", accountId);
            using var reader = upgradeCommand.ExecuteReader();
            while (reader.Read())
            {
                upgrades.Add(new WeaponUpgradeOwnership(
                    reader.GetInt32(0),
                    reader.GetBoolean(1)));
            }
        }

        var inventoryItems = new Dictionary<int, int>();
        using (var inventoryCommand = CreateCommand(
                   connection,
                   transaction,
                   """
                   SELECT item_id, count
                   FROM inventory_items
                   WHERE account_id = $account_id
                   ORDER BY item_id;
                   """))
        {
            inventoryCommand.Parameters.AddWithValue("$account_id", accountId);
            using var reader = inventoryCommand.ExecuteReader();
            while (reader.Read())
            {
                inventoryItems[reader.GetInt32(0)] = reader.GetInt32(1);
            }
        }

        var goods = new List<OwnedGood>();
        using (var goodsCommand = CreateCommand(
                   connection,
                   transaction,
                   """
                   SELECT good, name
                   FROM owned_goods
                   WHERE account_id = $account_id
                   ORDER BY good, name;
                   """))
        {
            goodsCommand.Parameters.AddWithValue("$account_id", accountId);
            using var reader = goodsCommand.ExecuteReader();
            while (reader.Read())
            {
                goods.Add(new OwnedGood(
                    reader.GetString(0),
                    reader.GetString(1)));
            }
        }

        if (loadouts.Count == 0 || classes.Count == 0)
        {
            throw new InvalidOperationException(
                $"Account ID '{accountId}' has incomplete robot inventory data.");
        }

        return new RobotInventorySnapshot(
            selectedClass,
            loadouts,
            classes,
            devices,
            weapons,
            upgrades,
            inventoryItems,
            goods,
            gold,
            diamonds);
    }

    private static HashSet<int> ReadIntegerSet(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string table,
        string valueColumn,
        long accountId)
    {
        var values = new HashSet<int>();
        using var command = CreateCommand(
            connection,
            transaction,
            $"""
             SELECT {valueColumn}
             FROM {table}
             WHERE account_id = $account_id
             ORDER BY {valueColumn};
             """);
        command.Parameters.AddWithValue("$account_id", accountId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            values.Add(reader.GetInt32(0));
        }

        return values;
    }
}
