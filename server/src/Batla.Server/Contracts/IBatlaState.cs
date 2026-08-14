using Batla.Server.Models;

namespace Batla.Server.Contracts;

public interface IBatlaState
{
    PlayerProfile GetProfile(string? userId);

    PlayerProfile Login(string? steamId, string? playerName, string? language);

    IReadOnlySet<int> ApplyAuthenticatedSteamDlcEntitlements(
        string? userId,
        IReadOnlySet<int> ownedDlcAppIds);

    PlayerProfile DirectLogin(string? playerName, string? language);

    PlayerProfile? FindProfile(long internalUserId, string? userId);

    PlayerProfile? FindProfileBySteamId(string? steamId);

    RobotInventorySnapshot GetRobotInventory(string? userId);

    IReadOnlyDictionary<int, long> GetPremiumSeconds(string? userId);

    PremiumEffects GetPremiumEffects(string? userId);

    bool GrantPremium(string? userId, int slot, TimeSpan duration);

    bool SaveSettings(string? userId, string? settings);

    bool SaveLanguage(string? userId, string? language);

    bool TryPurchasePremium(string? userId, string? slotValue, out string error);

    bool TryConsumeInventoryItem(
        string? userId,
        int itemId,
        int amount);

    PurchaseResult Purchase(
        string? userId,
        IReadOnlyDictionary<string, string> parameters);

    RobotLoadout? SaveRobotConfiguration(
        string? userId,
        IReadOnlyDictionary<string, string> parameters);

    int? SaveSelectedRobotClass(
        string? userId,
        IReadOnlyDictionary<string, string> parameters);

    RoomSnapshot GetRoom(string? userId);

    IReadOnlyList<RoomSnapshot> GetRooms();

    RoomSnapshot? SelectRoom(
        string? userId,
        IReadOnlyDictionary<string, string> parameters);

    RoomSnapshot? CreateRoom(
        string? userId,
        IReadOnlyDictionary<string, string> parameters);

    RoomSnapshot? ConfirmRoomPresence(
        string? userId,
        string roomId);

    void PreserveCompletedRoomForReplay(string roomId);

    void LeaveRoom(
        string? userId,
        string roomId);

    CombatResultSnapshot GetCombatResult(string? userId);

    void SaveCombatResult(string userId, CombatResultSnapshot result);
}
