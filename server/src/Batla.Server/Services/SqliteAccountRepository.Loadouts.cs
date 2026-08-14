using Batla.Server.Models;
using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    public RobotLoadout? SaveRobotConfiguration(
        string userId,
        IReadOnlyDictionary<string, string> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null)
        {
            return null;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        var account = ReadAccountState(connection, transaction, normalizedUserId);
        if (account is null)
        {
            return null;
        }

        var requestedClass = ReadOptionalInt(
            parameters,
            "robot_class",
            "class");
        if (requestedClass.IsInvalid)
        {
            return null;
        }

        var robotClass = requestedClass.Value ?? account.SelectedClass;
        if (!OwnsClass(connection, transaction, account.Id, robotClass))
        {
            return null;
        }

        var previous = ReadLoadout(
            connection,
            transaction,
            account.Id,
            robotClass);
        if (previous is null)
        {
            return null;
        }

        var slotNames = new[]
        {
            "slot_head",
            "slot_armor",
            "slot_battery",
            "slot_arms",
            "slot_legs",
            "slot_additional",
            "mod_head",
            "mod_body"
        };
        var slots = new int[12];
        var equippedDeviceIds = new HashSet<int>();
        for (var index = 0; index < slotNames.Length; index++)
        {
            var requestedDevice = ReadOptionalInt(parameters, slotNames[index]);
            if (requestedDevice.IsInvalid || requestedDevice.Value < 0)
            {
                return null;
            }

            var deviceId = requestedDevice.Value ?? previous.GetDeviceId(index);
            if (deviceId != 0 &&
                !OwnsIntegerProduct(
                    connection,
                    transaction,
                    "owned_devices",
                    "device_id",
                    account.Id,
                    deviceId))
            {
                return null;
            }

            if (deviceId != 0 &&
                (!equippedDeviceIds.Add(deviceId) ||
                 !IsDeviceAllowedInSlot(
                     deviceId,
                     robotClass,
                     index)))
            {
                return null;
            }

            slots[index] = deviceId;
        }

        var requestedPallet = ReadOptionalText(parameters, "pallete", "pallet");
        var smile = ReadOptionalText(parameters, "smile")
            ?? previous.Smile;
        var requestedPalletColor = ReadOptionalInt(parameters, "pallet_color");
        var requestedPalletScheme = ReadOptionalInt(parameters, "pallet_scheme");
        if (requestedPalletColor.IsInvalid ||
            requestedPalletScheme.IsInvalid ||
            requestedPalletColor.Value is < 0 or > 4 ||
            requestedPalletScheme.Value is < 0 or > 4)
        {
            return null;
        }

        var palletColor =
            requestedPalletColor.Value ?? previous.PalletColor;
        var palletScheme =
            requestedPalletScheme.Value ?? previous.PalletScheme;
        if (!RobotStyleStats.IsProceduralIndex(palletColor) ||
            !RobotStyleStats.IsProceduralIndex(palletScheme))
        {
            return null;
        }

        var pallet = requestedPallet ?? previous.Pallet;
        if (requestedPallet is null &&
            RobotStyleStats.TryParseProceduralPallet(
                previous.Pallet,
                out _,
                out _))
        {
            pallet = RobotStyleStats.ProceduralPalletName(
                palletColor,
                palletScheme);
        }

        if (RobotStyleStats.TryParseProceduralPallet(
                pallet,
                out var filenameColor,
                out var filenameScheme))
        {
            if (filenameColor != palletColor ||
                filenameScheme != palletScheme)
            {
                return null;
            }
        }
        else if (!OwnsNamedGood(
                     connection,
                     transaction,
                     account.Id,
                     "skin",
                     pallet))
        {
            return null;
        }

        if (!CanUseCosmetic(
                connection,
                transaction,
                account.Id,
                "smile",
                smile,
                previous.Smile))
        {
            return null;
        }

        var saved = previous with
        {
            Configuration = string.Join('|', slots),
            Pallet = Limit(pallet, 128),
            PalletColor = palletColor,
            PalletScheme = palletScheme,
            Smile = Limit(smile, 128)
        };

        using var command = CreateCommand(
            connection,
            transaction,
            """
            UPDATE robot_loadouts
            SET configuration = $configuration,
                pallet = $pallet,
                pallet_color = $pallet_color,
                pallet_scheme = $pallet_scheme,
                smile = $smile
            WHERE account_id = $account_id AND robot_class = $robot_class;
            """);
        command.Parameters.AddWithValue("$configuration", saved.Configuration);
        command.Parameters.AddWithValue("$pallet", saved.Pallet);
        command.Parameters.AddWithValue("$pallet_color", saved.PalletColor);
        command.Parameters.AddWithValue("$pallet_scheme", saved.PalletScheme);
        command.Parameters.AddWithValue("$smile", saved.Smile);
        command.Parameters.AddWithValue("$account_id", account.Id);
        command.Parameters.AddWithValue("$robot_class", saved.RobotClass);
        if (command.ExecuteNonQuery() != 1)
        {
            return null;
        }

        transaction.Commit();
        return saved;
    }

    private bool IsDeviceAllowedInSlot(
        int deviceId,
        int robotClass,
        int slotIndex)
    {
        var product = _shopCatalog.Find(
            "device",
            deviceId,
            name: null);
        if (product is null ||
            product.RobotClass != 0 &&
            product.RobotClass != robotClass)
        {
            return false;
        }

        var isCompatibleHeadModule = IsCompatibleHeadModule(deviceId);
        if (slotIndex == 6)
        {
            return isCompatibleHeadModule;
        }

        if (isCompatibleHeadModule)
        {
            return false;
        }

        var separator = product.Name.IndexOf('_');
        var family = separator < 0
            ? product.Name
            : product.Name[..separator];
        return slotIndex switch
        {
            0 => string.Equals(family, "Head", StringComparison.Ordinal),
            1 => string.Equals(family, "Body", StringComparison.Ordinal),
            2 => robotClass == 3
                ? string.Equals(family, "Turbina", StringComparison.Ordinal)
                : string.Equals(family, "Acum", StringComparison.Ordinal),
            3 => string.Equals(family, "Arms", StringComparison.Ordinal),
            4 => string.Equals(family, "Legs", StringComparison.Ordinal),
            5 => robotClass switch
            {
                1 => string.Equals(family, "Belt", StringComparison.Ordinal),
                2 => string.Equals(family, "ArmsLeft", StringComparison.Ordinal),
                3 => string.Equals(family, "Droid", StringComparison.Ordinal),
                _ => false
            },
            7 => false,
            _ => false
        };
    }

    private static bool IsCompatibleHeadModule(int deviceId) => deviceId is
        100033 or
        100037 or
        100038 or
        100040 or
        100041 or
        100042 or
        100043 or
        100044 or
        100046 or
        100047 or
        100060 or
        100061 or
        100062;

    public int? SaveSelectedRobotClass(
        string userId,
        IReadOnlyDictionary<string, string> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null)
        {
            return null;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        var account = ReadAccountState(connection, transaction, normalizedUserId);
        if (account is null)
        {
            return null;
        }

        var requestedClass = ReadOptionalInt(
            parameters,
            "robot_class",
            "class");
        if (requestedClass.IsInvalid)
        {
            return null;
        }

        var robotClass = requestedClass.Value ?? account.SelectedClass;
        if (!OwnsClass(connection, transaction, account.Id, robotClass))
        {
            return null;
        }

        using var command = CreateCommand(
            connection,
            transaction,
            """
            UPDATE accounts
            SET selected_class = $robot_class,
                updated_utc = unixepoch()
            WHERE id = $account_id;
            """);
        command.Parameters.AddWithValue("$robot_class", robotClass);
        command.Parameters.AddWithValue("$account_id", account.Id);
        if (command.ExecuteNonQuery() != 1)
        {
            return null;
        }

        transaction.Commit();
        return robotClass;
    }

    private static bool OwnsClass(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        int robotClass) =>
        OwnsIntegerProduct(
            connection,
            transaction,
            "unlocked_classes",
            "robot_class",
            accountId,
            robotClass);

    private static bool CanUseCosmetic(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        string good,
        string requested,
        string current) =>
        string.Equals(requested, current, StringComparison.Ordinal) ||
        OwnsNamedGood(
            connection,
            transaction,
            accountId,
            good,
            requested);

    private static RobotLoadout? ReadLoadout(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long accountId,
        int robotClass)
    {
        using var command = CreateCommand(
            connection,
            transaction,
            """
            SELECT configuration, pallet, pallet_color, pallet_scheme, smile
            FROM robot_loadouts
            WHERE account_id = $account_id AND robot_class = $robot_class;
            """);
        command.Parameters.AddWithValue("$account_id", accountId);
        command.Parameters.AddWithValue("$robot_class", robotClass);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new RobotLoadout(
                robotClass,
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetString(4))
            : null;
    }
}
