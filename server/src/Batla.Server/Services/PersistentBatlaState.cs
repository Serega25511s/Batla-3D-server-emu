using System.Globalization;
using Batla.Server.Contracts;
using Batla.Server.Models;

namespace Batla.Server.Services;

public sealed class PersistentBatlaState(
    BatlaServerOptions options,
    IAccountRepository accounts,
    IRoomDirectory rooms,
    IShopCatalog shopCatalog) : IBatlaState
{
    public PlayerProfile GetProfile(string? userId) =>
        accounts.FindByUserId(userId)
        ?? throw new KeyNotFoundException("The requested Batla account does not exist.");

    public PlayerProfile Login(
        string? steamId,
        string? playerName,
        string? language)
    {
        if (string.IsNullOrWhiteSpace(steamId))
        {
            throw new ArgumentException("A validated SteamID is required.", nameof(steamId));
        }

        return accounts.UpsertSteamAccount(
            steamId.Trim(),
            NormalizeName(playerName),
            NormalizeLanguage(language));
    }

    public IReadOnlySet<int> ApplyAuthenticatedSteamDlcEntitlements(
        string? userId,
        IReadOnlySet<int> ownedDlcAppIds)
    {
        var profile = accounts.FindByUserId(userId)
            ?? throw new KeyNotFoundException(
                "The authenticated Batla account does not exist.");
        if (string.IsNullOrWhiteSpace(profile.SteamId))
        {
            throw new UnauthorizedAccessException(
                "Steam DLC entitlements cannot be applied to a development account.");
        }

        return accounts.ApplyAuthenticatedSteamDlcEntitlements(
            profile.UserId,
            ownedDlcAppIds);
    }

    public PlayerProfile DirectLogin(string? playerName, string? language)
    {
        if (!string.Equals(
                options.Authentication.Mode,
                "Development",
                StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(
                "Direct login is disabled outside development mode.");
        }

        return accounts.UpsertDevelopmentAccount(
            NormalizeName(playerName),
            NormalizeLanguage(language));
    }

    public PlayerProfile? FindProfile(long internalUserId, string? userId) =>
        accounts.FindByIdentity(internalUserId, userId);

    public PlayerProfile? FindProfileBySteamId(string? steamId) =>
        accounts.FindBySteamId(steamId);

    public RobotInventorySnapshot GetRobotInventory(string? userId)
    {
        var profile = accounts.FindByUserId(userId)
            ?? throw new KeyNotFoundException("The requested Batla account does not exist.");
        return accounts.GetInventory(profile.UserId);
    }

    public IReadOnlyDictionary<int, long> GetPremiumSeconds(string? userId) =>
        accounts.GetPremiumSeconds(userId);

    public PremiumEffects GetPremiumEffects(string? userId) =>
        accounts.GetPremiumEffects(userId);

    public bool GrantPremium(string? userId, int slot, TimeSpan duration) =>
        accounts.GrantPremium(userId, slot, duration);

    public bool SaveSettings(string? userId, string? settings) =>
        accounts.SaveSettings(userId, settings);

    public bool SaveLanguage(string? userId, string? language) =>
        accounts.SaveLanguage(userId, language);

    public bool TryPurchasePremium(
        string? userId,
        string? slotValue,
        out string error) =>
        accounts.TryPurchasePremium(userId, slotValue, out error);

    public bool TryConsumeInventoryItem(
        string? userId,
        int itemId,
        int amount)
    {
        var profile = accounts.FindByUserId(userId)
            ?? throw new KeyNotFoundException("The requested Batla account does not exist.");
        return accounts.TryConsumeInventoryItem(
            profile.UserId,
            itemId,
            amount);
    }

    public PurchaseResult Purchase(
        string? userId,
        IReadOnlyDictionary<string, string> parameters)
    {
        var profile = accounts.FindByUserId(userId)
            ?? throw new KeyNotFoundException("The requested Batla account does not exist.");
        var inventory = accounts.GetInventory(profile.UserId);

        if (!TryReadInt(parameters, out var productId, "buyDevice") ||
            productId <= 0)
        {
            return PurchaseResult.Rejected("invalid product id", inventory);
        }

        var good = Read(parameters, "good");
        var name = Read(parameters, "name");
        var product = shopCatalog.Find(good, productId, name);
        if (product is null)
        {
            return PurchaseResult.Rejected("unknown shop product", inventory);
        }

        if (!TryReadInt(parameters, out var priceType, "priceType") ||
            !Enum.IsDefined(typeof(ShopCurrency), priceType))
        {
            return PurchaseResult.Rejected("invalid currency", inventory);
        }

        return accounts.Purchase(
            profile.UserId,
            product,
            (ShopCurrency)priceType);
    }

    public RobotLoadout? SaveRobotConfiguration(
        string? userId,
        IReadOnlyDictionary<string, string> parameters)
    {
        var profile = accounts.FindByUserId(userId);
        return profile is null
            ? null
            : accounts.SaveRobotConfiguration(profile.UserId, parameters);
    }

    public int? SaveSelectedRobotClass(
        string? userId,
        IReadOnlyDictionary<string, string> parameters)
    {
        var profile = accounts.FindByUserId(userId);
        return profile is null
            ? null
            : accounts.SaveSelectedRobotClass(profile.UserId, parameters);
    }

    public RoomSnapshot GetRoom(string? userId) =>
        rooms.GetSelectedRoom(userId);

    public IReadOnlyList<RoomSnapshot> GetRooms() =>
        rooms.GetRooms();

    public RoomSnapshot? SelectRoom(
        string? userId,
        IReadOnlyDictionary<string, string> parameters)
    {
        var profile = accounts.FindByUserId(userId);
        return profile is null ? null : rooms.SelectRoom(profile, parameters);
    }

    public RoomSnapshot? CreateRoom(
        string? userId,
        IReadOnlyDictionary<string, string> parameters)
    {
        var profile = accounts.FindByUserId(userId);
        return profile is null ? null : rooms.CreateRoom(profile, parameters);
    }

    public RoomSnapshot? ConfirmRoomPresence(
        string? userId,
        string roomId)
    {
        var profile = accounts.FindByUserId(userId);
        return profile is null
            ? null
            : rooms.ConfirmPresence(profile, roomId);
    }

    public void PreserveCompletedRoomForReplay(string roomId) =>
        rooms.PreserveCompletedRoundForReplay(roomId);

    public void LeaveRoom(
        string? userId,
        string roomId)
    {
        var profile = accounts.FindByUserId(userId);
        if (profile is not null)
        {
            rooms.Leave(profile, roomId);
        }
    }

    public CombatResultSnapshot GetCombatResult(string? userId) =>
        accounts.GetCombatResult(userId);

    public void SaveCombatResult(string userId, CombatResultSnapshot result) =>
        accounts.SaveCombatResult(userId, result);

    private string NormalizeName(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? options.Profile.Name
            : name.Trim()[..Math.Min(name.Trim().Length, 64)];

    private string NormalizeLanguage(string? language)
    {
        var normalized = language?.Trim();
        return normalized is "1" or "2" or "3"
            ? normalized
            : options.Profile.Language;
    }

    private static string? Read(
        IReadOnlyDictionary<string, string> parameters,
        string name) =>
        parameters.TryGetValue(name, out var value) &&
        !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

    private static bool TryReadInt(
        IReadOnlyDictionary<string, string> parameters,
        out int value,
        string name)
    {
        value = 0;
        return parameters.TryGetValue(name, out var text) &&
               int.TryParse(
                   text,
                   NumberStyles.Integer,
                   CultureInfo.InvariantCulture,
                   out value);
    }
}
