using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    private void InitializeDatabase()
    {
        using var connection = OpenConnection();

        using (var journalMode = connection.CreateCommand())
        {
            journalMode.CommandText = "PRAGMA journal_mode = WAL;";
            journalMode.ExecuteScalar();
        }

        int version;
        using (var versionCommand = connection.CreateCommand())
        {
            versionCommand.CommandText = "PRAGMA user_version;";
            version = Convert.ToInt32(
                versionCommand.ExecuteScalar(),
                CultureInfo.InvariantCulture);
        }

        if (version > SchemaVersion)
        {
            throw new InvalidOperationException(
                $"SQLite account database schema {version} is newer than supported schema {SchemaVersion}.");
        }

        using var transaction = connection.BeginTransaction(deferred: false);
        using var schema = CreateCommand(
            connection,
            transaction,
            """
            CREATE TABLE IF NOT EXISTS accounts(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                uid TEXT NOT NULL UNIQUE,
                steam_id TEXT UNIQUE,
                development_key TEXT UNIQUE,
                name TEXT NOT NULL,
                settings TEXT NOT NULL DEFAULT '',
                language TEXT NOT NULL DEFAULT '3',
                level INTEGER NOT NULL DEFAULT 1 CHECK(level >= 1),
                experience INTEGER NOT NULL DEFAULT 0 CHECK(experience >= 0),
                gold INTEGER NOT NULL DEFAULT 0 CHECK(gold >= 0),
                diamonds INTEGER NOT NULL DEFAULT 0 CHECK(diamonds >= 0),
                selected_class INTEGER NOT NULL DEFAULT 1 CHECK(selected_class > 0),
                created_utc INTEGER NOT NULL,
                updated_utc INTEGER NOT NULL,
                CHECK(
                    (steam_id IS NOT NULL AND development_key IS NULL) OR
                    (steam_id IS NULL AND development_key IS NOT NULL))
            );

            CREATE TABLE IF NOT EXISTS unlocked_classes(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                robot_class INTEGER NOT NULL CHECK(robot_class > 0),
                PRIMARY KEY(account_id, robot_class)
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS robot_loadouts(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                robot_class INTEGER NOT NULL CHECK(robot_class > 0),
                configuration TEXT NOT NULL,
                pallet TEXT NOT NULL,
                pallet_color INTEGER NOT NULL DEFAULT 0 CHECK(pallet_color >= 0),
                pallet_scheme INTEGER NOT NULL DEFAULT 0 CHECK(pallet_scheme >= 0),
                smile TEXT NOT NULL,
                PRIMARY KEY(account_id, robot_class),
                FOREIGN KEY(account_id, robot_class)
                    REFERENCES unlocked_classes(account_id, robot_class)
                    ON DELETE CASCADE
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS owned_devices(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                device_id INTEGER NOT NULL CHECK(device_id > 0),
                PRIMARY KEY(account_id, device_id)
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS owned_weapons(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                weapon_id INTEGER NOT NULL CHECK(weapon_id > 0),
                PRIMARY KEY(account_id, weapon_id)
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS weapon_upgrades(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                upgrade_id INTEGER NOT NULL CHECK(upgrade_id > 0),
                active INTEGER NOT NULL DEFAULT 0 CHECK(active IN (0, 1)),
                PRIMARY KEY(account_id, upgrade_id)
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS inventory_items(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                item_id INTEGER NOT NULL CHECK(item_id > 0),
                count INTEGER NOT NULL DEFAULT 0 CHECK(count >= 0),
                PRIMARY KEY(account_id, item_id)
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS owned_goods(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                good TEXT NOT NULL,
                name TEXT NOT NULL,
                product_id INTEGER NOT NULL,
                PRIMARY KEY(account_id, good, name)
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS purchase_ledger(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                good TEXT NOT NULL,
                product_id INTEGER NOT NULL,
                product_name TEXT NOT NULL,
                currency INTEGER NOT NULL CHECK(currency IN (0, 1)),
                price INTEGER NOT NULL CHECK(price > 0),
                quantity INTEGER NOT NULL CHECK(quantity > 0),
                purchased_utc INTEGER NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_purchase_ledger_account_time
                ON purchase_ledger(account_id, purchased_utc);

            CREATE TABLE IF NOT EXISTS combat_results(
                account_id INTEGER PRIMARY KEY
                    REFERENCES accounts(id) ON DELETE CASCADE,
                placement INTEGER NOT NULL,
                frags INTEGER NOT NULL,
                deaths INTEGER NOT NULL,
                updated_utc INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS match_reward_ledger(
                reward_id TEXT NOT NULL,
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                rewarded_utc INTEGER NOT NULL,
                PRIMARY KEY(reward_id, account_id)
            ) WITHOUT ROWID;

            -- combat_results keeps ONE row per account and overwrites it every
            -- match, because that is what the client's post-match screen reads.
            -- This is the append-only companion: same numbers, one row per
            -- (match, player), so history survives. Keyed on reward_id like
            -- match_reward_ledger, which makes a replayed match end idempotent
            -- instead of double-counting a player's frags.
            CREATE TABLE IF NOT EXISTS match_history(
                reward_id TEXT NOT NULL,
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                placement INTEGER NOT NULL,
                frags INTEGER NOT NULL,
                deaths INTEGER NOT NULL,
                experience_earned INTEGER NOT NULL DEFAULT 0,
                paperclips_earned INTEGER NOT NULL DEFAULT 0,
                recorded_utc INTEGER NOT NULL,
                PRIMARY KEY(reward_id, account_id)
            ) WITHOUT ROWID;

            CREATE INDEX IF NOT EXISTS ix_match_history_account_time
                ON match_history(account_id, recorded_utc);

            -- Premium slots 1..14. The client only DISPLAYS these and counts
            -- them down (user_premium_time[i] -= Time.deltaTime); every effect
            -- was applied by the retired server, so the emulator owns them all.
            -- Stored as an absolute expiry so a restart cannot refund time.
            CREATE TABLE IF NOT EXISTS premium_slots(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                slot INTEGER NOT NULL CHECK(slot BETWEEN 1 AND 14),
                expires_utc INTEGER NOT NULL,
                PRIMARY KEY(account_id, slot)
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS steam_dlc_entitlements(
                account_id INTEGER NOT NULL
                    REFERENCES accounts(id) ON DELETE CASCADE,
                dlc_app_id INTEGER NOT NULL CHECK(dlc_app_id > 0),
                robot_class INTEGER NOT NULL CHECK(robot_class IN (2, 3)),
                first_confirmed_utc INTEGER NOT NULL,
                last_confirmed_utc INTEGER NOT NULL,
                PRIMARY KEY(account_id, dlc_app_id)
            ) WITHOUT ROWID;

            CREATE INDEX IF NOT EXISTS ix_steam_dlc_entitlements_class
                ON steam_dlc_entitlements(account_id, robot_class);

            """);
        schema.ExecuteNonQuery();

        if (version < 3)
        {
            using var addRewardColumns = CreateCommand(
                connection,
                transaction,
                """
                ALTER TABLE combat_results
                    ADD COLUMN experience_earned INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE combat_results
                    ADD COLUMN quest_paperclips INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE combat_results
                    ADD COLUMN achievement_paperclips INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE combat_results
                    ADD COLUMN level_paperclips INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE combat_results
                    ADD COLUMN combat_paperclips INTEGER NOT NULL DEFAULT 0;
                """);
            addRewardColumns.ExecuteNonQuery();
        }

        if (version < 4)
        {
            MigrateSteamPublicUserIds(
                connection,
                transaction);
        }

        if (version < 5)
        {
            EnsureClientShopBaseWeapons(
                connection,
                transaction);
        }

        if (version < 6)
        {
            GrantStarterContentToAllAccounts(
                connection,
                transaction);
        }

        using (var updateVersion = CreateCommand(
                   connection,
                   transaction,
                   $"PRAGMA user_version = {SchemaVersion};"))
        {
            updateVersion.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static void MigrateSteamPublicUserIds(
        SqliteConnection connection,
        SqliteTransaction transaction)
    {
        long[] accountIds;
        using (var find = CreateCommand(
                   connection,
                   transaction,
                   """
                   SELECT id
                   FROM accounts
                   WHERE steam_id IS NOT NULL
                     AND uid = CAST(id AS TEXT);
                   """))
        using (var reader = find.ExecuteReader())
        {
            var ids = new List<long>();
            while (reader.Read())
            {
                ids.Add(reader.GetInt64(0));
            }

            accountIds = ids.ToArray();
        }

        foreach (var accountId in accountIds)
        {
            using var update = CreateCommand(
                connection,
                transaction,
                """
                UPDATE accounts
                SET uid = $uid,
                    updated_utc = unixepoch()
                WHERE id = $account_id;
                """);
            update.Parameters.AddWithValue(
                "$uid",
                CreateUniquePublicUserId(
                    connection,
                    transaction));
            update.Parameters.AddWithValue(
                "$account_id",
                accountId);
            update.ExecuteNonQuery();
        }
    }

    private static void EnsureClientShopBaseWeapons(
        SqliteConnection connection,
        SqliteTransaction transaction)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            INSERT OR IGNORE INTO owned_weapons(account_id, weapon_id)
            SELECT accounts.id, base_weapons.weapon_id
            FROM accounts
            CROSS JOIN (
                SELECT 1 AS weapon_id UNION ALL
                SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL
                SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 9 UNION ALL
                SELECT 13 UNION ALL SELECT 14 UNION ALL SELECT 15 UNION ALL
                SELECT 1001 UNION ALL SELECT 1002 UNION ALL SELECT 1003 UNION ALL
                SELECT 1004 UNION ALL SELECT 1006 UNION ALL SELECT 1007 UNION ALL
                SELECT 1009 UNION ALL SELECT 1013 UNION ALL SELECT 1014 UNION ALL
                SELECT 2001 UNION ALL SELECT 2002 UNION ALL SELECT 2003 UNION ALL
                SELECT 2004 UNION ALL SELECT 2006 UNION ALL SELECT 2007 UNION ALL
                SELECT 2009 UNION ALL SELECT 2013 UNION ALL SELECT 2014
            ) AS base_weapons;
            """);
        command.ExecuteNonQuery();
    }

    private static void GrantStarterContentToAllAccounts(
        SqliteConnection connection,
        SqliteTransaction transaction)
    {
        long[] accountIds;
        using (var command = CreateCommand(
                   connection,
                   transaction,
                   "SELECT id FROM accounts;"))
        using (var reader = command.ExecuteReader())
        {
            var ids = new List<long>();
            while (reader.Read())
            {
                ids.Add(reader.GetInt64(0));
            }

            accountIds = ids.ToArray();
        }

        foreach (var accountId in accountIds)
        {
            GrantStarterContent(
                connection,
                transaction,
                accountId);
        }
    }
}
