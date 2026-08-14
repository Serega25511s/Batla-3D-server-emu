using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository : IAccountRepository
{
    private const int SchemaVersion = 6;

    private readonly BatlaServerOptions _options;
    private readonly IShopCatalog _shopCatalog;
    private readonly string _connectionString;

    public SqliteAccountRepository(
        BatlaServerOptions options,
        IShopCatalog shopCatalog,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(shopCatalog);
        ArgumentNullException.ThrowIfNull(environment);

        _options = options;
        _shopCatalog = shopCatalog;

        var databasePath = ResolveDatabasePath(
            options.Storage.DatabasePath,
            environment.ContentRootPath);
        var databaseDirectory = Path.GetDirectoryName(databasePath)
            ?? throw new InvalidOperationException(
                $"Could not determine the directory for SQLite database '{databasePath}'.");

        Directory.CreateDirectory(databaseDirectory);
        if (Directory.Exists(databasePath))
        {
            throw new InvalidOperationException(
                $"The configured SQLite database path is a directory: '{databasePath}'.");
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
            ForeignKeys = true,
            DefaultTimeout = 15
        }.ToString();

        InitializeDatabase();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            PRAGMA foreign_keys = ON;
            PRAGMA busy_timeout = 15000;
            PRAGMA synchronous = NORMAL;
            """;
        command.ExecuteNonQuery();
        return connection;
    }

    private static SqliteCommand CreateCommand(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string commandText)
    {
        var command = connection.CreateCommand();
        command.CommandText = commandText;
        command.Transaction = transaction;
        return command;
    }

    private static string ResolveDatabasePath(
        string configuredPath,
        string contentRootPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new InvalidOperationException(
                "BatlaServer:Storage:DatabasePath cannot be empty.");
        }

        var candidate = configuredPath.Trim();
        if (Path.IsPathRooted(candidate) &&
            !Path.IsPathFullyQualified(candidate))
        {
            throw new InvalidOperationException(
                $"SQLite database path must be fully qualified or relative: '{candidate}'.");
        }

        if (Path.IsPathFullyQualified(candidate))
        {
            return Path.GetFullPath(candidate);
        }

        var contentRoot = Path.GetFullPath(contentRootPath);
        var resolved = Path.GetFullPath(Path.Combine(contentRoot, candidate));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var rootPrefix = contentRoot.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) +
            Path.DirectorySeparatorChar;
        if (!resolved.StartsWith(rootPrefix, comparison))
        {
            throw new InvalidOperationException(
                $"Relative SQLite database path escapes the content root: '{candidate}'.");
        }

        return resolved;
    }

    private static string NormalizeDisplayName(string? playerName)
    {
        var normalized = string.IsNullOrWhiteSpace(playerName)
            ? "Player"
            : playerName.Trim().Normalize(NormalizationForm.FormKC);
        return Limit(normalized, 64);
    }

    private static string NormalizeLanguage(string? language)
    {
        var normalized = string.IsNullOrWhiteSpace(language)
            ? "3"
            : language.Trim();
        return Limit(normalized, 16);
    }

    private static string RequireUserId(string? userId) =>
        NormalizeUserId(userId)
        ?? throw new ArgumentException(
            "A user ID is required.",
            nameof(userId));

    private static string? NormalizeUserId(string? userId) =>
        string.IsNullOrWhiteSpace(userId)
            ? null
            : Limit(userId.Trim(), 128);

    private static string Limit(string value, int maximumLength) =>
        value.Length <= maximumLength
            ? value
            : value[..maximumLength];

    private static OptionalInt ReadOptionalInt(
        IReadOnlyDictionary<string, string> parameters,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (!parameters.TryGetValue(name, out var text))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return new OptionalInt(Value: null, IsInvalid: false);
            }

            return int.TryParse(
                text.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var value)
                ? new OptionalInt(value, IsInvalid: false)
                : new OptionalInt(Value: null, IsInvalid: true);
        }

        return new OptionalInt(Value: null, IsInvalid: false);
    }

    private static string? ReadOptionalText(
        IReadOnlyDictionary<string, string> parameters,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (parameters.TryGetValue(name, out var value) &&
                !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private sealed record AccountState(
        long Id,
        int SelectedClass,
        int Level,
        long Experience,
        long Gold,
        long Diamonds);

    private readonly record struct OptionalInt(int? Value, bool IsInvalid);
}
