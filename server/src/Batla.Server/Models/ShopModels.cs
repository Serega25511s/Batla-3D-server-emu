namespace Batla.Server.Models;

public enum ShopCurrency
{
    Gold = 0,
    Diamonds = 1
}

public sealed record ShopProduct(
    int SourceOrder,
    string Good,
    int Id,
    int ParentId,
    int ShopType,
    int RobotClass,
    int Subtype,
    string Name,
    string Icon,
    int Requirement,
    int GoldPrice,
    int DiamondPrice,
    int Auxiliary,
    int Flags,
    int Quantity)
{
    public int Price(ShopCurrency currency) =>
        currency == ShopCurrency.Diamonds ? DiamondPrice : GoldPrice;
}

public sealed record PurchaseResult(
    bool Success,
    string? Error,
    RobotInventorySnapshot Inventory)
{
    public static PurchaseResult Rejected(
        string error,
        RobotInventorySnapshot inventory) =>
        new(false, error, inventory);
}
