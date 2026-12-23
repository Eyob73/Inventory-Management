using Inventory_Management.Domain.Entities;

namespace Inventory_Management.Application.Interfaces.Services;

public sealed record BottleSyncResult(
    Guid BottleTypeId,
    int PreviousFullBottles,
    int NewFullBottles,
    int PreviousEmptyBottles,
    int NewEmptyBottles,
    BottleTransaction? Transaction,
    bool SkippedAsDuplicate = false);

public interface IBottleInventorySyncService
{
    Task<bool> IsEnabledForTenantAsync(Guid? tenantId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Synchronizes full and empty bottle balances with an inventory stock delta inside the caller's transaction.
    /// Positive delta (+d): FullBottles += d, EmptyBottles unchanged.
    /// Negative delta (-d): requires FullBottles >= d; FullBottles -= d, EmptyBottles += d.
    /// </summary>
    Task<BottleSyncResult?> ApplyInventoryStockDeltaAsync(
        Product product,
        int delta,
        string referenceType,
        Guid? referenceId,
        string? notes,
        string? createdBy,
        string? idempotencyKey = null,
        BottleTransactionType? transactionTypeOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Preserves the supplier bottle-exchange workflow on purchase completion:
    /// requires EmptyBottles >= quantity; EmptyBottles -= quantity, FullBottles += quantity.
    /// </summary>
    Task<BottleSyncResult> ApplyPurchaseExchangeAsync(
        Guid? tenantId,
        Product product,
        int quantity,
        Guid purchaseId,
        string notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reverses supplier bottle exchange on purchase return/cancellation:
    /// requires FullBottles >= quantity; FullBottles -= quantity, EmptyBottles += quantity.
    /// </summary>
    Task<BottleSyncResult> ReversePurchaseExchangeAsync(
        Guid? tenantId,
        Product product,
        int quantity,
        string referenceType,
        Guid purchaseId,
        string notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deducts full bottles during a sale (exchange adds to EmptyBottles; non-exchange adds to WithCustomers &amp; customer deposit balance).
    /// Prevents negative FullBottles.
    /// </summary>
    Task<BottleSyncResult?> ApplySaleItemOutAsync(
        Guid? tenantId,
        Product product,
        int quantity,
        bool isBottleExchange,
        decimal unitDepositAmount,
        decimal additionalDepositAmount,
        Guid? customerId,
        Guid saleId,
        string? notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reverses returnable bottles when a sale item is returned or a sale is cancelled.
    /// Unopened returned drinks increase FullBottles and reverse either EmptyBottles (exchange) or WithCustomers/deposit balance (issued).
    /// </summary>
    Task<BottleSyncResult?> ReverseSaleItemReturnAsync(
        Guid? tenantId,
        Product product,
        int quantity,
        bool isBottleExchange,
        decimal refundDepositAmount,
        Guid? customerId,
        Guid saleId,
        string? notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies a manual empty-bottle adjustment (Damaged, Lost, Found, Correction) with non-negative guards and balance snapshots.
    /// </summary>
    Task<BottleSyncResult?> ApplyEmptyBottleAdjustmentAsync(
        Guid? tenantId,
        Guid bottleTypeId,
        string adjustmentType,
        int quantity,
        string reason,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Processes a customer empty-bottle return and deposit refund with full validation and balance snapshots.
    /// </summary>
    Task<BottleSyncResult> ApplyCustomerBottleReturnAsync(
        Guid? tenantId,
        Guid? customerId,
        Guid bottleTypeId,
        int quantity,
        decimal refundAmount,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Directly adds full bottles to BottleInventory for a selected returnable product.
    /// Increases FullBottles only, leaves EmptyBottles and Product.QuantityInStock unchanged,
    /// and logs a Received transaction referencing the product.
    /// </summary>
    Task<BottleSyncResult> AddFullBottlesAsync(
        Guid? tenantId,
        Guid productId,
        int quantity,
        string? notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Directly decreases full bottles from BottleInventory while guaranteeing remaining FullBottles
    /// stays greater than or equal to the total current stock of ALL non-deleted returnable products
    /// configured to use that bottle type.
    /// </summary>
    Task<BottleSyncResult> DecreaseFullBottlesAsync(
        Guid? tenantId,
        Guid? bottleTypeId,
        Guid? productId,
        int quantity,
        string? notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether a BottleTransaction with the given idempotency key already exists for the tenant.
    /// </summary>
    Task<bool> HasTransactionWithIdempotencyKeyAsync(
        Guid? tenantId,
        string idempotencyKey,
        CancellationToken cancellationToken = default);
}

