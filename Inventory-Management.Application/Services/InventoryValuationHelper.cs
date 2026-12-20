using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

/// <summary>
/// Centralizes stock-batch valuation and backward-compatible weighted purchase cost lookup
/// so Products catalog KPIs, Inventory Reports, Profit/COGS calculations, and exports
/// produce consistent figures.
/// </summary>
public static class InventoryValuationHelper
{
    public sealed record BatchTotals(int RemainingQuantity, decimal RemainingValue);

    public sealed class StockBatchLookup
    {
        public Dictionary<Guid, BatchTotals> Simple { get; } = new();
        public Dictionary<Guid, BatchTotals> Variants { get; } = new();
        public bool IsEmpty => Simple.Count == 0 && Variants.Count == 0;
    }

    /// <summary>
    /// Aggregates remaining quantities and exact cost values from StockBatches per product/variant.
    /// Includes products/variants whose batches are fully depleted (RemainingQuantity = 0) so
    /// callers know the item is batch-tracked and do not revert to legacy averages.
    /// </summary>
    public static async Task<StockBatchLookup> GetStockBatchTotalsAsync(
        IGenericRepository<StockBatch>? stockBatches,
        CancellationToken cancellationToken = default)
    {
        var lookup = new StockBatchLookup();
        if (stockBatches == null)
            return lookup;

        var rows = await stockBatches.Query()
            .AsNoTracking()
            .Select(sb => new
            {
                sb.ProductId,
                sb.ProductVariantId,
                sb.RemainingQuantity,
                sb.UnitCost
            })
            .ToListAsync(cancellationToken);

        foreach (var group in rows.Where(r => !r.ProductVariantId.HasValue).GroupBy(r => r.ProductId))
        {
            var qty = group.Sum(x => x.RemainingQuantity);
            var val = Math.Round(group.Sum(x => x.RemainingQuantity * x.UnitCost), 2);
            lookup.Simple[group.Key] = new BatchTotals(qty, val);
        }

        foreach (var group in rows.Where(r => r.ProductVariantId.HasValue).GroupBy(r => r.ProductVariantId!.Value))
        {
            var qty = group.Sum(x => x.RemainingQuantity);
            var val = Math.Round(group.Sum(x => x.RemainingQuantity * x.UnitCost), 2);
            lookup.Variants[group.Key] = new BatchTotals(qty, val);
        }

        return lookup;
    }

    /// <summary>
    /// Computes the weighted average unit cost from completed purchase items per simple product.
    /// Excludes variant purchase items so variant costs never pollute parent product averages.
    /// Products with no completed purchases are omitted so callers fall back to <see cref="Product.Cost"/>.
    /// </summary>
    public static async Task<Dictionary<Guid, decimal>> GetPurchaseUnitCostsAsync(
        IGenericRepository<PurchaseItem>? purchaseItems,
        CancellationToken cancellationToken = default)
    {
        if (purchaseItems == null)
            return new Dictionary<Guid, decimal>();

        var fromPurchases = await purchaseItems.Query().AsNoTracking()
            .Where(pi => pi.Purchase != null
                && pi.Purchase.Status == PurchaseStatus.Completed
                && !pi.ProductVariantId.HasValue
                && pi.Quantity > 0)
            .GroupBy(pi => pi.ProductId)
            .Select(g => new { ProductId = g.Key, Cost = g.Sum(x => x.TotalCost) / g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);

        return fromPurchases.ToDictionary(x => x.ProductId, x => x.Cost);
    }

    public static async Task<Dictionary<Guid, decimal>> GetVariantPurchaseUnitCostsAsync(
        IGenericRepository<PurchaseItem>? purchaseItems,
        CancellationToken cancellationToken = default)
    {
        if (purchaseItems == null)
            return new Dictionary<Guid, decimal>();

        var fromPurchases = await purchaseItems.Query().AsNoTracking()
            .Where(pi => pi.Purchase != null
                && pi.Purchase.Status == PurchaseStatus.Completed
                && pi.ProductVariantId.HasValue
                && pi.Quantity > 0)
            .GroupBy(pi => pi.ProductVariantId!.Value)
            .Select(g => new { VariantId = g.Key, Cost = g.Sum(x => x.TotalCost) / g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);

        return fromPurchases.ToDictionary(x => x.VariantId, x => x.Cost);
    }

    /// <summary>
    /// Resolves unit cost for every product in the current tenant:
    /// open batch average when batch-tracked, else weighted average of completed purchase costs,
    /// falling back to <see cref="Product.Cost"/>.
    /// </summary>
    public static async Task<Dictionary<Guid, decimal>> GetUnitCostsAsync(
        IGenericRepository<Product> products,
        IGenericRepository<PurchaseItem>? purchaseItems,
        CancellationToken cancellationToken = default,
        StockBatchLookup? batchLookup = null)
    {
        var productCosts = await products.Query().AsNoTracking()
            .Select(p => new { p.Id, p.Cost })
            .ToListAsync(cancellationToken);

        var purchaseUnitCosts = await GetPurchaseUnitCostsAsync(purchaseItems, cancellationToken);

        var dict = productCosts.ToDictionary(p => p.Id, p => p.Cost);
        foreach (var row in purchaseUnitCosts)
            dict[row.Key] = row.Value;

        if (batchLookup != null)
        {
            foreach (var (productId, totals) in batchLookup.Simple)
            {
                if (totals.RemainingQuantity > 0)
                {
                    dict[productId] = Math.Round(totals.RemainingValue / totals.RemainingQuantity, 2);
                }
            }
        }

        return dict;
    }

    /// <summary>
    /// Resolves unit cost and total inventory valuation for a single simple product or variant row.
    /// Uses exact sum of remaining stock batches whenever batches exist for the item.
    /// </summary>
    public static (decimal UnitCost, decimal InventoryValue) ResolveRowValuation(
        int quantityInStock,
        decimal fallbackUnitCost,
        BatchTotals? batchTotals)
    {
        if (batchTotals != null)
        {
            if (batchTotals.RemainingQuantity == quantityInStock)
            {
                var value = Math.Round(batchTotals.RemainingValue, 2);
                var unit = batchTotals.RemainingQuantity > 0
                    ? Math.Round(batchTotals.RemainingValue / batchTotals.RemainingQuantity, 2)
                    : fallbackUnitCost;
                return (unit, value);
            }

            if (quantityInStock > batchTotals.RemainingQuantity)
            {
                var unbatchedQty = quantityInStock - batchTotals.RemainingQuantity;
                var value = Math.Round(batchTotals.RemainingValue + (unbatchedQty * fallbackUnitCost), 2);
                var unit = quantityInStock > 0
                    ? Math.Round(value / quantityInStock, 2)
                    : fallbackUnitCost;
                return (unit, value);
            }

            // Defensive clamp when physical stock is lower than batch total (legacy divergence)
            var avg = batchTotals.RemainingQuantity > 0
                ? batchTotals.RemainingValue / batchTotals.RemainingQuantity
                : fallbackUnitCost;
            return (Math.Round(avg, 2), Math.Round(quantityInStock * avg, 2));
        }

        return (fallbackUnitCost, CalculateRowInventoryValue(quantityInStock, fallbackUnitCost));
    }

    public static decimal CalculateRowInventoryValue(int quantityInStock, decimal unitCost)
        => Math.Round(quantityInStock * unitCost, 2);

    public static decimal CalculateCostInventoryValue(
        IEnumerable<(Guid ProductId, decimal CatalogCost, int QuantityInStock)> products,
        IReadOnlyDictionary<Guid, decimal> purchaseUnitCosts,
        StockBatchLookup? batchLookup = null)
    {
        decimal total = 0m;
        foreach (var p in products)
        {
            var fallback = purchaseUnitCosts.GetValueOrDefault(p.ProductId, p.CatalogCost);
            BatchTotals? batch = null;
            batchLookup?.Simple.TryGetValue(p.ProductId, out batch);
            var (_, value) = ResolveRowValuation(p.QuantityInStock, fallback, batch);
            total += value;
        }
        return Math.Round(total, 2);
    }

    public static decimal CalculateSellingInventoryValue(
        IEnumerable<(int QuantityInStock, decimal SellingPrice)> products)
    {
        decimal total = 0m;
        foreach (var p in products)
        {
            total += CalculateRowInventoryValue(p.QuantityInStock, p.SellingPrice);
        }
        return Math.Round(total, 2);
    }
}
