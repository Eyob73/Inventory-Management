using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Inventory;
using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Application.Interfaces.Services;

public interface IInventoryService
{
    Task IncreaseStockAsync(
        Guid productId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy);

    Task IncreaseStockAsync(
        Guid productId,
        Guid? productVariantId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy);

    Task DecreaseStockAsync(
        Guid productId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy);

    Task DecreaseStockAsync(
        Guid productId,
        Guid? productVariantId,
        int quantity,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy);

    Task AdjustStockAsync(
        Guid productId,
        int delta,
        string? notes,
        string? createdBy);

    Task AdjustStockAsync(
        Guid productId,
        Guid? productVariantId,
        int delta,
        string? notes,
        string? createdBy);

    Task AdjustStockAsync(
        Guid productId,
        Guid? productVariantId,
        int delta,
        string? notes,
        string? createdBy,
        decimal? unitCost,
        Guid? stockBatchId = null,
        string? batchNumber = null,
        string? idempotencyKey = null);

    Task<Guid> ApplyStockChangeAsync(
        Guid productId,
        Guid? productVariantId,
        int delta,
        InventoryTransactionType type,
        Guid? referenceId,
        string? referenceType,
        string? notes,
        string? createdBy,
        decimal? unitCost = null,
        decimal? totalCost = null,
        Guid? stockBatchId = null,
        string? idempotencyKey = null);

    Task<PagedResponse<InventoryTransactionDto>> GetTransactionsAsync(InventoryTransactionFilterDto filter);

    Task<ProductStockDto> GetProductStockAsync(Guid productId);

    Task<PagedResponse<StockBatchDto>> GetBatchesAsync(StockBatchFilterDto filter);

    Task<ProductStockBatchesSummaryDto> GetProductBatchesAsync(
        Guid productId,
        Guid? productVariantId = null,
        bool includeDepleted = false);
}
