using Batla.Server.Models;

namespace Batla.Server.Contracts;

public interface IAccountRepository
{
    PlayerProfile UpsertSteamAccount(
        string steamId,
        string playerName,
        string language);

    PlayerProfile UpsertDevelopmentAccount(
        string playerName,
        string language);

    IReadOnlySet<int> ApplyAuthenticatedSteamDlcEntitlements(
        string userId,
        IReadOnlySet<int> ownedDlcAppIds);

    PlayerProfile? FindByUserId(string? userId);

    PlayerProfile? FindBySteamId(string? steamId);

    PlayerProfile? FindByIdentity(long internalUserId, string? userId);

    RobotInventorySnapshot GetInventory(string userId);

    IReadOnlyDictionary<int, long> GetPremiumSeconds(string? userId);

    PremiumEffects GetPremiumEffects(string? userId);

    bool GrantPremium(string? userId, int slot, TimeSpan duration);

    bool SaveSettings(string? userId, string? settings);

    bool SaveLanguage(string? userId, string? language);

    bool TryPurchasePremium(string? userId, string? slotValue, out string error);

    bool TryConsumeInventoryItem(
        string userId,
        int itemId,
        int amount);

    PurchaseResult Purchase(
        string userId,
        ShopProduct product,
        ShopCurrency currency);

    RobotLoadout? SaveRobotConfiguration(
        string userId,
        IReadOnlyDictionary<string, string> parameters);

    int? SaveSelectedRobotClass(
        string userId,
        IReadOnlyDictionary<string, string> parameters);

    CombatResultSnapshot GetCombatResult(string? userId);

    void SaveCombatResult(string userId, CombatResultSnapshot result);

    void Credit(string userId, long gold, long diamonds);
}
