using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

/// <summary>
/// Manages immutable-cost stock batches and FIFO consumption / restoration allocations.
/// All operations run within the caller's database transaction and preserve historical unit costs.
/// </summary>
public static class StockBatchHelper
{
    public sealed record ConsumptionResult(
        decimal TotalCost,
        decimal UnitCost,
        Guid? SingleBatchId,
        List<StockBatchAllocation> Allocations,
        int UnbatchedQuantity);

    public sealed record RestoreResult(
        decimal TotalRestoredCost,
        Guid? SingleBatchId);

    public static decimal GetDefaultVariantCost(ProductVariant variant, Product? parent = null)
    {
        if (variant.Cost > 0) return variant.Cost;
        if (variant.PurchasePrice > 0) return variant.PurchasePrice;
        return parent?.Cost ?? 0m;
    }

    public static async Task<StockBatch> CreateBatchAsync(
        IGenericRepository<StockBatch> batchRepo,
        Guid? tenantId,
        Guid productId,
        Guid? productVariantId,
        int quantity,
        decimal unitCost,
        StockBatchSourceType sourceType,
        string batchNumber,
        DateTime receivedAt,
        Guid? purchaseItemId = null,
        Guid? sourceReferenceId = null,
        string? notes = null,
        string? createdBy = null)
    {
        if (quantity <= 0)
            throw new ArgumentException("Batch quantity must be greater than zero.");
        if (unitCost < 0)
            throw new ArgumentException("Batch unit cost cannot be negative.");

        var normalizedCost = Math.Round(unitCost, 2);
        var trimmedNumber = string.IsNullOrWhiteSpace(batchNumber)
            ? $"BATCH-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}"
            : batchNumber.Trim();
        if (trimmedNumber.Length > 80)
            trimmedNumber = trimmedNumber[..80];

        var normalizedReceived = receivedAt.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(receivedAt, DateTimeKind.Utc)
            : receivedAt.ToUniversalTime();

        var batch = new StockBatch
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            PurchaseItemId = purchaseItemId,
            SourceType = sourceType,
            SourceReferenceId = sourceReferenceId,
            BatchNumber = trimmedNumber,
            InitialQuantity = quantity,
            RemainingQuantity = quantity,
            UnitCost = normalizedCost,
            TotalCost = Math.Round(quantity * normalizedCost, 2),
            ReceivedAt = normalizedReceived,
            Notes = notes?.Length > 500 ? notes[..500] : notes,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow
        };

        await batchRepo.AddAsync(batch);
        return batch;
    }

    /// <summary>
    /// Consumes <paramref name="quantity"/> units from open stock batches in FIFO order
    /// (oldest ReceivedAt, then CreatedAt, then Id).
    /// Any shortfall from legacy/unbatched physical stock is valued at <paramref name="fallbackUnitCost"/>.
    /// </summary>
    public static async Task<ConsumptionResult> ConsumeBatchesFifoAsync(
        IGenericRepository<StockBatch> batchRepo,
        IGenericRepository<StockBatchAllocation> allocationRepo,
        Guid? tenantId,
        Guid productId,
        Guid? productVariantId,
        int quantity,
        decimal fallbackUnitCost,
        StockBatchAllocationType allocationType,
        Guid? saleItemId = null,
        Guid? inventoryTransactionId = null,
        Guid? preferredBatchId = null)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity to consume must be greater than zero.");

        var query = batchRepo.Query()
            .Where(sb => sb.ProductId == productId
                && sb.ProductVariantId == productVariantId
                && sb.RemainingQuantity > 0);

        List<StockBatch> openBatches;
        if (preferredBatchId.HasValue && preferredBatchId.Value != Guid.Empty)
        {
            var preferred = await batchRepo.Query()
                .FirstOrDefaultAsync(sb => sb.Id == preferredBatchId.Value
                    && sb.ProductId == productId
                    && sb.ProductVariantId == productVariantId)
                ?? throw new KeyNotFoundException($"Stock batch with ID {preferredBatchId.Value} was not found for this product.");

            if (preferred.RemainingQuantity < quantity)
            {
                throw new InvalidOperationException(
                    $"Insufficient quantity in batch '{preferred.BatchNumber}'. Available: {preferred.RemainingQuantity}, requested: {quantity}.");
            }

            openBatches = [preferred];
        }
        else
        {
            openBatches = await query
                .OrderBy(sb => sb.ReceivedAt)
                .ThenBy(sb => sb.CreatedAt)
                .ThenBy(sb => sb.Id)
                .ToListAsync();
        }

        var remainingToConsume = quantity;
        decimal totalCost = 0m;
        var allocations = new List<StockBatchAllocation>();
        var now = DateTime.UtcNow;

        foreach (var batch in openBatches)
        {
            if (remainingToConsume <= 0)
                break;

            if (batch.RemainingQuantity <= 0)
                continue;

            var take = Math.Min(remainingToConsume, batch.RemainingQuantity);
            batch.RemainingQuantity -= take;
            await batchRepo.UpdateAsync(batch);

            var allocTotal = Math.Round(take * batch.UnitCost, 2);
            var allocation = new StockBatchAllocation
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId ?? batch.TenantId,
                StockBatchId = batch.Id,
                InventoryTransactionId = inventoryTransactionId,
                SaleItemId = saleItemId,
                AllocationType = allocationType,
                Quantity = take,
                UnitCost = batch.UnitCost,
                TotalCost = allocTotal,
                ReversedQuantity = 0,
                CreatedAt = now
            };

            await allocationRepo.AddAsync(allocation);
            allocations.Add(allocation);

            totalCost += allocTotal;
            remainingToConsume -= take;
        }

        if (remainingToConsume > 0)
        {
            var safeFallback = Math.Max(0m, fallbackUnitCost);
            totalCost += Math.Round(remainingToConsume * safeFallback, 2);
        }

        totalCost = Math.Round(totalCost, 2);
        var unitCost = Math.Round(totalCost / quantity, 2);
        Guid? singleBatchId = allocations.Count == 1 && remainingToConsume == 0
            ? allocations[0].StockBatchId
            : null;

        return new ConsumptionResult(totalCost, unitCost, singleBatchId, allocations, remainingToConsume);
    }

    /// <summary>
    /// Restores <paramref name="quantity"/> units for a cancelled or partially returned sale item
    /// back into the exact batches that were originally consumed (reverse FIFO order).
    /// If legacy unbatched quantity must be restored, creates a SaleReturn batch using the item's recorded cost.
    /// </summary>
    public static async Task<RestoreResult> RestoreSaleItemBatchesAsync(
        IGenericRepository<StockBatch> batchRepo,
        IGenericRepository<StockBatchAllocation> allocationRepo,
        SaleItem saleItem,
        int quantity,
        decimal fallbackUnitCost,
        Guid saleId,
        string saleNumber,
        Guid? inventoryTransactionId,
        string? createdBy)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity to restore must be greater than zero.");

        var consumedAllocations = await allocationRepo.Query()
            .Include(a => a.StockBatch)
            .Where(a => a.SaleItemId == saleItem.Id
                && a.AllocationType == StockBatchAllocationType.Sale
                && a.ReversedQuantity < a.Quantity)
            .OrderByDescending(a => a.StockBatch != null ? a.StockBatch.ReceivedAt : a.CreatedAt)
            .ThenByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .ToListAsync();

        var remainingToRestore = quantity;
        decimal totalRestoredCost = 0m;
        var touchedBatchIds = new HashSet<Guid>();
        var now = DateTime.UtcNow;

        foreach (var alloc in consumedAllocations)
        {
            if (remainingToRestore <= 0)
                break;

            var reversible = alloc.Quantity - alloc.ReversedQuantity;
            if (reversible <= 0)
                continue;

            var restoreQty = Math.Min(remainingToRestore, reversible);
            alloc.ReversedQuantity += restoreQty;
            await allocationRepo.UpdateAsync(alloc);

            var batch = alloc.StockBatch ?? await batchRepo.GetByIdAsync(alloc.StockBatchId);
            if (batch != null)
            {
                // Clamp defensively against DB check constraint (RemainingQuantity <= InitialQuantity)
                var headroom = batch.InitialQuantity - batch.RemainingQuantity;
                var backToBatch = Math.Min(restoreQty, headroom);
                if (backToBatch > 0)
                {
                    batch.RemainingQuantity += backToBatch;
                    await batchRepo.UpdateAsync(batch);
                    touchedBatchIds.Add(batch.Id);
                }

                var restoredCost = Math.Round(restoreQty * alloc.UnitCost, 2);
                totalRestoredCost += restoredCost;

                await allocationRepo.AddAsync(new StockBatchAllocation
                {
                    Id = Guid.NewGuid(),
                    TenantId = saleItem.TenantId ?? batch.TenantId,
                    StockBatchId = batch.Id,
                    InventoryTransactionId = inventoryTransactionId,
                    SaleItemId = saleItem.Id,
                    AllocationType = StockBatchAllocationType.SaleReturn,
                    Quantity = restoreQty,
                    UnitCost = alloc.UnitCost,
                    TotalCost = restoredCost,
                    ReversedQuantity = 0,
                    CreatedAt = now
                });

                // If headroom was exceeded (extreme legacy edge case), record the overflow in a new return batch
                var overflow = restoreQty - backToBatch;
                if (overflow > 0)
                {
                    var overflowBatch = await CreateBatchAsync(
                        batchRepo,
                        saleItem.TenantId ?? batch.TenantId,
                        saleItem.ProductId,
                        saleItem.ProductVariantId,
                        overflow,
                        alloc.UnitCost,
                        StockBatchSourceType.SaleReturn,
                        $"RET-{saleNumber}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                        now,
                        sourceReferenceId: saleId,
                        notes: $"Restored overflow return from sale {saleNumber}",
                        createdBy: createdBy);
                    touchedBatchIds.Add(overflowBatch.Id);
                }
            }

            remainingToRestore -= restoreQty;
        }

        if (remainingToRestore > 0)
        {
            var unitCost = Math.Max(0m, saleItem.UnitCost ?? fallbackUnitCost);
            var returnBatch = await CreateBatchAsync(
                batchRepo,
                saleItem.TenantId,
                saleItem.ProductId,
                saleItem.ProductVariantId,
                remainingToRestore,
                unitCost,
                StockBatchSourceType.SaleReturn,
                $"RET-{saleNumber}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                now,
                sourceReferenceId: saleId,
                notes: $"Return of legacy/unbatched sale {saleNumber}",
                createdBy: createdBy);

            touchedBatchIds.Add(returnBatch.Id);
            totalRestoredCost += Math.Round(remainingToRestore * unitCost, 2);
        }

        return new RestoreResult(
            Math.Round(totalRestoredCost, 2),
            touchedBatchIds.Count == 1 ? touchedBatchIds.First() : null);
    }
}

