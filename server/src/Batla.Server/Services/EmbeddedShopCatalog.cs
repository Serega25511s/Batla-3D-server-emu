using System.Reflection;
using System.Text.Json;
using Batla.Server.Contracts;
using Batla.Server.Models;

namespace Batla.Server.Services;

public sealed class EmbeddedShopCatalog : IShopCatalog
{
    private readonly IReadOnlyDictionary<ShopProductKey, ShopProduct[]> _byProduct;

    public EmbeddedShopCatalog()
    {
        var assembly = typeof(EmbeddedShopCatalog).Assembly;
        var resourceName = assembly
            .GetManifestResourceNames()
            .Single(name => name.EndsWith(
                ".Data.shop-catalog.json",
                StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Embedded shop catalogue {resourceName} could not be opened.");
        Products = JsonSerializer.Deserialize<ShopProduct[]>(
                stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException(
                "Embedded shop catalogue is empty or invalid.");

        _byProduct = Products
            .GroupBy(product => new ShopProductKey(product.Good, product.Id))
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(product => product.SourceOrder).ToArray());
    }

    public IReadOnlyList<ShopProduct> Products { get; }

    public ShopProduct? Find(string? good, int id, string? name)
    {
        if (string.IsNullOrWhiteSpace(good) ||
            !_byProduct.TryGetValue(
                new ShopProductKey(good.Trim(), id),
                out var candidates))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            return candidates.FirstOrDefault(candidate =>
                string.Equals(
                    candidate.Name,
                    name.Trim(),
                    StringComparison.OrdinalIgnoreCase));
        }

        return candidates.Length == 1 ? candidates[0] : null;
    }

    private readonly record struct ShopProductKey
    {
        public ShopProductKey(string good, int id)
        {
            Good = good.ToLowerInvariant();
            Id = id;
        }

        public string Good { get; }

        public int Id { get; }
    }
}
