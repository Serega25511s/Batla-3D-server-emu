using Batla.Server.Models;
using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    public PurchaseResult Purchase(
        string userId,
        ShopProduct product,
        ShopCurrency currency)
    {
        ArgumentNullException.ThrowIfNull(product);
        var normalizedUserId = RequireUserId(userId);

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        var account = ReadAccountState(
            connection,
            transaction,
            normalizedUserId);
        if (account is null)
        {
            throw new KeyNotFoundException(
                $"Account '{normalizedUserId}' does not exist.");
        }

        PurchaseResult Reject(string error) =>
            PurchaseResult.Rejected(
                error,
                ReadInventory(connection, transaction, account.Id));

        if (currency is not (ShopCurrency.Gold or ShopCurrency.Diamonds))
        {
            return Reject("Unsupported purchase currency.");
        }

        var trustedProduct = _shopCatalog.Find(
            product.Good,
            product.Id,
            product.Name);
        if (trustedProduct is null)
        {
            return Reject("Unknown shop product.");
        }

        var good = trustedProduct.Good.Trim().ToLowerInvariant();
        if (good is not ("device" or "weapon" or "weapon_upgrade" or
            "inv" or "skin" or "smile"))
        {
            return Reject("Unsupported shop product type.");
        }

        var price = trustedProduct.Price(currency);
        if (price <= 0)
        {
            return Reject("This product is not sold for the selected currency.");
        }

        if (trustedProduct.Requirement > account.Level)
        {
            return Reject("Account level is too low for this product.");
        }

        if (trustedProduct.RobotClass > 0 &&
            !OwnsClass(
                connection,
                transaction,
                account.Id,
                trustedProduct.RobotClass))
        {
            return Reject("The required robot class is locked.");
        }

        if (trustedProduct.ParentId > 0 &&
            !OwnsParent(
                connection,
                transaction,
                account.Id,
                good,
                trustedProduct.ParentId))
        {
            return Reject("The previous product in this upgrade chain is required.");
        }

        if (good != "inv" &&
            OwnsProduct(
                connection,
                transaction,
                account.Id,
                good,
                trustedProduct))
        {
            return Reject("Product is already owned.");
        }

        var availableBalance = currency == ShopCurrency.Diamonds
            ? account.Diamonds
            : account.Gold;
        if (availableBalance < price)
        {
            return Reject("Insufficient funds.");
        }

        using (var debit = CreateCommand(
                   connection,
                   transaction,
                   currency == ShopCurrency.Diamonds
                       ? """
                         UPDATE accounts
                         SET diamonds = diamonds - $price,
                             updated_utc = unixepoch()
                         WHERE id = $account_id AND diamonds >= $price;
                         """
                       : """
                         UPDATE accounts
                         SET gold = gold - $price,
                             updated_utc = unixepoch()
                         WHERE id = $account_id AND gold >= $price;
                         """))
        {
            debit.Parameters.AddWithValue("$price", price);
            debit.Parameters.AddWithValue("$account_id", account.Id);
            if (debit.ExecuteNonQuery() != 1)
            {
                return Reject("Insufficient funds.");
            }
        }

        GrantProduct(
            connection,
            transaction,
            account.Id,
            good,
            trustedProduct);
        RecordPurchase(
            connection,
            transaction,
            account.Id,
            good,
            trustedProduct,
            currency,
            price);
        transaction.Commit();

        return new PurchaseResult(
            true,
            Error: null,
            GetInventory(normalizedUserId));
    }

    private static void GrantProduct(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string good,
        ShopProduct product)
    {
        switch (good)
        {
            case "device":
                InsertIntegerProduct(
                    connection,
                    transaction,
                    "owned_devices",
                    "device_id",
                    accountId,
                    product.Id);
                break;

            case "weapon":
                InsertIntegerProduct(
                    connection,
                    transaction,
                    "owned_weapons",
                    "weapon_id",
                    accountId,
                    product.Id);
                break;

            case "weapon_upgrade":
                InsertWeaponUpgrade(
                    connection,
                    transaction,
                    accountId,
                    checked(product.Id - 100000));
                break;

            case "inv":
                AddInventoryItem(
                    connection,
                    transaction,
                    accountId,
                    product.Id,
                    Math.Max(1, product.Quantity));
                break;

            case "skin":
            case "smile":
                InsertOwnedGood(
                    connection,
                    transaction,
                    accountId,
                    good,
                    product);
                break;

            default:
                throw new InvalidOperationException(
                    $"Unsupported trusted shop product type '{good}'.");
        }
    }

    private static void InsertIntegerProduct(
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
             INSERT INTO {table}(account_id, {valueColumn})
             VALUES($account_id, $value);
             """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private static void InsertWeaponUpgrade(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        int upgradeId)
    {
        if (upgradeId <= 0)
        {
            throw new InvalidOperationException(
                $"Invalid weapon upgrade catalogue ID '{upgradeId + 100000}'.");
        }

        using var command = CreateCommand(
            connection,
            transaction,
            """
            INSERT INTO weapon_upgrades(account_id, upgrade_id, active)
            VALUES($account_id, $upgrade_id, 1);
            """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$upgrade_id", upgradeId);
        command.ExecuteNonQuery();
    }

    private static void AddInventoryItem(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        int itemId,
        int count)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            INSERT INTO inventory_items(account_id, item_id, count)
            VALUES($account_id, $item_id, $count)
            ON CONFLICT(account_id, item_id) DO UPDATE SET
                count = inventory_items.count + excluded.count;
            """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$item_id", itemId);
        command.Parameters.AddWithValue("$count", count);
        command.ExecuteNonQuery();
    }

    private static void InsertOwnedGood(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string good,
        ShopProduct product)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            INSERT INTO owned_goods(account_id, good, name, product_id)
            VALUES($account_id, $good, $name, $product_id);
            """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$good", good);
        command.Parameters.AddWithValue("$name", product.Name);
        command.Parameters.AddWithValue("$product_id", product.Id);
        command.ExecuteNonQuery();
    }

    private static void RecordPurchase(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string good,
        ShopProduct product,
        ShopCurrency currency,
        int price)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            INSERT INTO purchase_ledger(
                account_id, good, product_id, product_name, currency,
                price, quantity, purchased_utc)
            VALUES(
                $account_id, $good, $product_id, $product_name, $currency,
                $price, $quantity, unixepoch());
            """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$good", good);
        command.Parameters.AddWithValue("$product_id", product.Id);
        command.Parameters.AddWithValue("$product_name", product.Name);
        command.Parameters.AddWithValue("$currency", (int)currency);
        command.Parameters.AddWithValue("$price", price);
        command.Parameters.AddWithValue(
            "$quantity",
            good == "inv" ? Math.Max(1, product.Quantity) : 1);
        command.ExecuteNonQuery();
    }

    private static bool OwnsParent(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string good,
        int parentId) =>
        good switch
        {
            "device" => OwnsIntegerProduct(
                connection,
                transaction,
                "owned_devices",
                "device_id",
                accountId,
                parentId),
            "weapon" => OwnsIntegerProduct(
                connection,
                transaction,
                "owned_weapons",
                "weapon_id",
                accountId,
                parentId),
            _ => true
        };

    private static bool OwnsProduct(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string good,
        ShopProduct product) =>
        good switch
        {
            "device" => OwnsIntegerProduct(
                connection,
                transaction,
                "owned_devices",
                "device_id",
                accountId,
                product.Id),
            "weapon" => OwnsIntegerProduct(
                connection,
                transaction,
                "owned_weapons",
                "weapon_id",
                accountId,
                product.Id),
            "weapon_upgrade" => OwnsIntegerProduct(
                connection,
                transaction,
                "weapon_upgrades",
                "upgrade_id",
                accountId,
                product.Id - 100000),
            "skin" or "smile" => OwnsNamedGood(
                connection,
                transaction,
                accountId,
                good,
                product.Name),
            _ => false
        };
}
