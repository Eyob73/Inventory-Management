using System.Text.Json;
using Inventory_Management.Application.DTOs.Product;
using Inventory_Management.Domain.Entities;

namespace Inventory_Management.Application.Common;

public static class ProductDtoMapper
{
    public static int GetEffectiveLowStockThreshold(ProductVariant variant, int tenantLowStockThreshold = 10)
    {
        if (variant.ReorderLevel > 0 || variant.MinimumStockLevel > 0)
        {
            return Math.Max(variant.MinimumStockLevel, variant.ReorderLevel);
        }

        return tenantLowStockThreshold;
    }

    public static bool IsVariantLowStock(ProductVariant variant, int tenantLowStockThreshold = 10)
    {
        return variant.StockQuantity <= GetEffectiveLowStockThreshold(variant, tenantLowStockThreshold);
    }

    public static string BuildCombinationKey(IEnumerable<(Guid AttributeId, Guid ValueId)> pairs)
    {
        return string.Join("|", pairs
            .OrderBy(p => p.AttributeId)
            .ThenBy(p => p.ValueId)
            .Select(p => $"{p.AttributeId:D}:{p.ValueId:D}"));
    }

    public static string BuildVariantDisplayName(IEnumerable<(string Value, int AttrOrder, string AttrName)> parts)
    {
        return string.Join(" / ", parts
            .OrderBy(p => p.AttrOrder)
            .ThenBy(p => p.AttrName, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Value));
    }

    public static ProductVariantDto MapVariant(
        ProductVariant variant,
        bool includeCost = true,
        int tenantLowStockThreshold = 10,
        bool? hasTransactionHistory = null)
    {
        var attributes = (variant.VariantAttributeValues ?? Enumerable.Empty<ProductVariantAttributeValue>())
            .Where(vav => !vav.IsDeleted && vav.VariantAttributeValue != null && !vav.VariantAttributeValue.IsDeleted)
            .Select(vav => new
            {
                Link = vav,
                Val = vav.VariantAttributeValue!,
                Attr = vav.VariantAttributeValue!.VariantAttribute
            })
            .Where(x => x.Attr != null && !x.Attr.IsDeleted)
            .OrderBy(x => x.Attr!.DisplayOrder)
            .ThenBy(x => x.Attr!.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => new VariantAttributeValueSelectionDto
            {
                AttributeId = x.Attr!.Id,
                ValueId = x.Val.Id,
                AttributeName = x.Attr.Name,
                Value = x.Val.Value,
                DisplayOrder = x.Val.DisplayOrder
            })
            .ToList();

        return new ProductVariantDto
        {
            Id = variant.Id,
            TenantId = variant.TenantId,
            ProductId = variant.ProductId,
            ProductName = variant.Product?.Name ?? string.Empty,
            Name = variant.Name,
            SKU = variant.SKU,
            Barcode = variant.Barcode,
            CombinationKey = variant.CombinationKey,
            Price = variant.Price,
            Cost = includeCost ? variant.Cost : 0m,
            PurchasePrice = includeCost ? variant.PurchasePrice : 0m,
            StockQuantity = variant.StockQuantity,
            MinimumStockLevel = variant.MinimumStockLevel,
            MaximumStockLevel = variant.MaximumStockLevel,
            ReorderLevel = variant.ReorderLevel,
            ImageUrl = variant.ImageUrl,
            IsActive = variant.IsActive,
            IsLowStock = IsVariantLowStock(variant, tenantLowStockThreshold),
            HasTransactionHistory = hasTransactionHistory ?? false,
            CreatedAt = variant.CreatedAt,
            UpdatedAt = variant.UpdatedAt,
            Attributes = attributes
        };
    }

    public static ProductDto MapProduct(
        Product product,
        bool includeCost = true,
        int tenantLowStockThreshold = 10,
        IReadOnlySet<Guid>? variantsWithHistory = null,
        Guid? matchedVariantId = null)
    {
        var nonDeletedVariants = (product.Variants ?? Enumerable.Empty<ProductVariant>())
            .Where(v => !v.IsDeleted)
            .OrderByDescending(v => v.IsActive)
            .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var mappedVariants = nonDeletedVariants
            .Select(v => MapVariant(
                v,
                includeCost,
                tenantLowStockThreshold,
                variantsWithHistory?.Contains(v.Id)))
            .ToList();

        var activeVariants = mappedVariants.Where(v => v.IsActive).ToList();
        var pricePool = activeVariants.Count > 0 ? activeVariants : mappedVariants;

        var attributeGroups = nonDeletedVariants
            .SelectMany(v => v.VariantAttributeValues ?? Enumerable.Empty<ProductVariantAttributeValue>())
            .Where(vav => !vav.IsDeleted && vav.VariantAttributeValue != null && !vav.VariantAttributeValue.IsDeleted)
            .Select(vav => new
            {
                Val = vav.VariantAttributeValue!,
                Attr = vav.VariantAttributeValue!.VariantAttribute
            })
            .Where(x => x.Attr != null && !x.Attr.IsDeleted)
            .GroupBy(x => x.Attr!.Id)
            .Select(g =>
            {
                var firstAttr = g.First().Attr!;
                return new ProductVariantAttributeGroupDto
                {
                    AttributeId = firstAttr.Id,
                    AttributeName = firstAttr.Name,
                    DisplayOrder = firstAttr.DisplayOrder,
                    Values = g.Select(x => x.Val)
                        .GroupBy(v => v.Id)
                        .Select(vg => vg.First())
                        .OrderBy(v => v.DisplayOrder)
                        .ThenBy(v => v.Value, StringComparer.OrdinalIgnoreCase)
                        .Select(v => new VariantAttributeOptionDto
                        {
                            ValueId = v.Id,
                            Value = v.Value,
                            DisplayOrder = v.DisplayOrder
                        })
                        .ToList()
                };
            })
            .OrderBy(g => g.DisplayOrder)
            .ThenBy(g => g.AttributeName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totalVariantStock = nonDeletedVariants.Sum(v => v.StockQuantity);
        var effectiveStock = product.HasVariants ? totalVariantStock : product.QuantityInStock;
        var matchedVariant = matchedVariantId.HasValue
            ? mappedVariants.FirstOrDefault(v => v.Id == matchedVariantId.Value)
            : null;

        var effectiveBottleDeposit = product.IsReturnable
            ? (product.BottleType != null && !product.BottleType.IsDeleted
                ? Math.Round(product.BottleType.DepositAmount, 2)
                : product.BottleDepositAmount)
            : 0m;

        return new ProductDto
        {
            Id = product.Id,
            TenantId = product.TenantId,
            Name = product.Name,
            SKU = product.SKU,
            Barcode = product.Barcode,
            Description = product.Description,
            ImageUrl = product.ImageUrl,
            Price = product.Price,
            Cost = includeCost ? product.Cost : 0m,
            QuantityInStock = effectiveStock,
            MinimumStock = product.MinimumStock,
            ReorderLevel = product.ReorderLevel,
            MaximumStockLevel = product.MaximumStockLevel,
            HasVariants = product.HasVariants,
            IsActive = product.IsActive,
            CategoryId = product.CategoryId,
            SupplierId = product.SupplierId,
            CreatedAt = product.CreatedAt,
            UpdatedAt = product.UpdatedAt,
            IsReturnable = product.IsReturnable,
            BottleTypeId = product.BottleTypeId,
            BottleDepositAmount = effectiveBottleDeposit,
            VariantCount = mappedVariants.Count,
            ActiveVariantCount = activeVariants.Count,
            TotalVariantStock = totalVariantStock,
            MinVariantPrice = pricePool.Count > 0 ? pricePool.Min(v => v.Price) : null,
            MaxVariantPrice = pricePool.Count > 0 ? pricePool.Max(v => v.Price) : null,
            MatchedVariantId = matchedVariant?.Id,
            MatchedVariant = matchedVariant,
            VariantAttributes = attributeGroups,
            Variants = mappedVariants
        };
    }

    public static string SerializeAttributesSnapshot(IEnumerable<VariantAttributeValueSelectionDto> attributes)
    {
        return JsonSerializer.Serialize(attributes.Select(a => new
        {
            attributeId = a.AttributeId,
            valueId = a.ValueId,
            attributeName = a.AttributeName,
            value = a.Value
        }));
    }

    public static List<VariantAttributeValueSelectionDto> DeserializeAttributesSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<VariantAttributeValueSelectionDto>>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return items ?? [];
        }
        catch
        {
            return [];
        }
    }
}

