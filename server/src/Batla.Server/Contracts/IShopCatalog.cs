using Batla.Server.Models;

namespace Batla.Server.Contracts;

public interface IShopCatalog
{
    IReadOnlyList<ShopProduct> Products { get; }

    ShopProduct? Find(string? good, int id, string? name);
}
