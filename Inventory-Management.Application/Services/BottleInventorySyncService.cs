using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

/// <summary>
/// Single source of truth for all bottle inventory math, non-negative guards,
/// idempotency checks, and previous/new balance movement logging.
/// Callers own the database transaction and SaveChangesAsync boundary.
/// </summary>
public class BottleInventorySyncService : IBottleInventorySyncService
{
    private readonly IGenericRepository<BottleInventory> _invRepo;
    private readonly IGenericRepository<BottleTransaction> _txRepo;
    private readonly IGenericRepository<CustomerBottleBalance> _balRepo;
    private readonly IGenericRepository<Tenant> _tenantRepo;
    private readonly ICurrentTenant? _currentTenant;
    private readonly IGenericRepository<Product>? _productRepo;
    private readonly IUnitOfWork? _unitOfWork;

    public BottleInventorySyncService(
        IGenericRepository<BottleInventory> invRepo,
        IGenericRepository<BottleTransaction> txRepo,
        IGenericRepository<CustomerBottleBalance> balRepo,
        IGenericRepository<Tenant> tenantRepo,
        ICurrentTenant? currentTenant = null,
        IGenericRepository<Product>? productRepo = null,
        IUnitOfWork? unitOfWork = null)
    {
        _invRepo = invRepo;
        _txRepo = txRepo;
        _balRepo = balRepo;
        _tenantRepo = tenantRepo;
        _currentTenant = currentTenant;
        _productRepo = productRepo;
        _unitOfWork = unitOfWork;
    }

    public async Task<bool> IsEnabledForTenantAsync(Guid? tenantId, CancellationToken cancellationToken = default)
    {
        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId;
        if (!effectiveTenantId.HasValue)
            return false;

        var tenant = await _tenantRepo.GetByIdAsync(effectiveTenantId.Value);
        return tenant?.EnableBottleManagement == true;
    }

    public async Task<BottleSyncResult?> ApplyInventoryStockDeltaAsync(
        Product product,
        int delta,
        string referenceType,
        Guid? referenceId,
        string? notes,
        string? createdBy,
        string? idempotencyKey = null,
        BottleTransactionType? transactionTypeOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (delta == 0 || !product.IsReturnable || !product.BottleTypeId.HasValue)
            return null;

        var tenantId = _currentTenant?.TenantId ?? product.TenantId;
        if (!await IsEnabledForTenantAsync(tenantId, cancellationToken))
            return null;

        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(tenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(product.BottleTypeId.Value, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var bottleTypeId = product.BottleTypeId.Value;
        await AcquireLockAsync(tenantId, bottleTypeId, cancellationToken);
        if (normalizedKey != null && await TransactionExistsAsync(tenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var inventory = await GetOrCreateInventoryAsync(tenantId, bottleTypeId, cancellationToken);

        var prevFull = inventory.FullBottles;
        var prevEmpty = inventory.EmptyBottles;
        BottleTransactionType txType;

        if (delta > 0)
        {
            inventory.FullBottles = checked(inventory.FullBottles + delta);
            txType = transactionTypeOverride ?? BottleTransactionType.Adjustment;
        }
        else
        {
            var absDelta = Math.Abs(delta);
            if (inventory.FullBottles < absDelta)
            {
                throw new InvalidOperationException(
                    $"Insufficient full bottles for '{product.Name}'. Available: {inventory.FullBottles}, Requested removal: {absDelta}.");
            }

            inventory.FullBottles -= absDelta;
            inventory.EmptyBottles = checked(inventory.EmptyBottles + absDelta);
            txType = transactionTypeOverride ?? BottleTransactionType.Adjustment;
        }

        inventory.LastUpdatedAt = DateTime.UtcNow;

        var tx = new BottleTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BottleTypeId = bottleTypeId,
            TransactionType = txType,
            Quantity = delta,
            PreviousFullBottles = prevFull,
            NewFullBottles = inventory.FullBottles,
            PreviousEmptyBottles = prevEmpty,
            NewEmptyBottles = inventory.EmptyBottles,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            IdempotencyKey = normalizedKey,
            Notes = Truncate(notes, 500),
            CreatedBy = Truncate(createdBy, 100),
            CreatedAt = DateTime.UtcNow
        };

        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(
            bottleTypeId,
            prevFull,
            inventory.FullBottles,
            prevEmpty,
            inventory.EmptyBottles,
            tx);
    }

    public async Task<BottleSyncResult> ApplyPurchaseExchangeAsync(
        Guid? tenantId,
        Product product,
        int quantity,
        Guid purchaseId,
        string notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new ArgumentException("Purchase bottle exchange quantity must be greater than zero.");

        var bottleTypeId = product.BottleTypeId
            ?? throw new InvalidOperationException($"Returnable product '{product.Name}' is missing a bottle type.");

        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId ?? product.TenantId;
        await AcquireLockAsync(effectiveTenantId, bottleTypeId, cancellationToken);
        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var bInv = await _invRepo.Query()
            .FirstOrDefaultAsync(x => x.BottleTypeId == bottleTypeId, cancellationToken)
            ?? throw new InvalidOperationException($"Bottle inventory not found for type {bottleTypeId}");

        if (bInv.EmptyBottles < quantity)
        {
            throw new InvalidOperationException(
                $"Not enough empty bottles for '{product.Name}'. Required: {quantity}, Available: {bInv.EmptyBottles}. Shortage: {quantity - bInv.EmptyBottles}");
        }

        var prevFull = bInv.FullBottles;
        var prevEmpty = bInv.EmptyBottles;

        bInv.EmptyBottles -= quantity;
        bInv.FullBottles = checked(bInv.FullBottles + quantity);
        bInv.LastUpdatedAt = DateTime.UtcNow;

        var tx = new BottleTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId,
            BottleTypeId = bottleTypeId,
            TransactionType = BottleTransactionType.Received,
            Quantity = quantity,
            PreviousFullBottles = prevFull,
            NewFullBottles = bInv.FullBottles,
            PreviousEmptyBottles = prevEmpty,
            NewEmptyBottles = bInv.EmptyBottles,
            ReferenceType = "Purchase",
            ReferenceId = purchaseId,
            IdempotencyKey = normalizedKey,
            Notes = Truncate(notes, 500),
            CreatedBy = Truncate(createdBy, 100),
            CreatedAt = DateTime.UtcNow
        };

        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(bottleTypeId, prevFull, bInv.FullBottles, prevEmpty, bInv.EmptyBottles, tx);
    }

    public async Task<BottleSyncResult> ReversePurchaseExchangeAsync(
        Guid? tenantId,
        Product product,
        int quantity,
        string referenceType,
        Guid purchaseId,
        string notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new ArgumentException("Purchase bottle reversal quantity must be greater than zero.");

        var bottleTypeId = product.BottleTypeId
            ?? throw new InvalidOperationException($"Returnable product '{product.Name}' is missing a bottle type.");

        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId ?? product.TenantId;
        await AcquireLockAsync(effectiveTenantId, bottleTypeId, cancellationToken);
        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var bInv = await _invRepo.Query()
            .FirstOrDefaultAsync(x => x.BottleTypeId == bottleTypeId, cancellationToken)
            ?? throw new InvalidOperationException($"Bottle inventory not found for type {bottleTypeId}");

        if (bInv.FullBottles < quantity)
        {
            throw new InvalidOperationException(
                $"Not enough full bottles to reverse for '{product.Name}'. Required: {quantity}, Available: {bInv.FullBottles}");
        }

        var prevFull = bInv.FullBottles;
        var prevEmpty = bInv.EmptyBottles;

        bInv.FullBottles -= quantity;
        bInv.EmptyBottles = checked(bInv.EmptyBottles + quantity);
        bInv.LastUpdatedAt = DateTime.UtcNow;

        var tx = new BottleTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId,
            BottleTypeId = bottleTypeId,
            TransactionType = BottleTransactionType.Adjustment,
            Quantity = -quantity,
            PreviousFullBottles = prevFull,
            NewFullBottles = bInv.FullBottles,
            PreviousEmptyBottles = prevEmpty,
            NewEmptyBottles = bInv.EmptyBottles,
            ReferenceType = referenceType,
            ReferenceId = purchaseId,
            IdempotencyKey = normalizedKey,
            Notes = Truncate(notes, 500),
            CreatedBy = Truncate(createdBy, 100),
            CreatedAt = DateTime.UtcNow
        };

        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(bottleTypeId, prevFull, bInv.FullBottles, prevEmpty, bInv.EmptyBottles, tx);
    }

    public async Task<BottleSyncResult?> ApplySaleItemOutAsync(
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
        CancellationToken cancellationToken = default)
    {
        if (!product.IsReturnable || !product.BottleTypeId.HasValue || quantity <= 0)
            return null;

        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId ?? product.TenantId;
        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(product.BottleTypeId.Value, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var bottleTypeId = product.BottleTypeId.Value;
        await AcquireLockAsync(effectiveTenantId, bottleTypeId, cancellationToken);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var inventory = await GetOrCreateInventoryAsync(effectiveTenantId, bottleTypeId, cancellationToken);

        if (inventory.FullBottles < quantity)
        {
            throw new InvalidOperationException(
                $"Insufficient full bottles for '{product.Name}'. Available: {inventory.FullBottles}, Requested: {quantity}.");
        }

        var prevFull = inventory.FullBottles;
        var prevEmpty = inventory.EmptyBottles;
        inventory.FullBottles -= quantity;

        BottleTransaction tx;
        if (isBottleExchange)
        {
            inventory.EmptyBottles = checked(inventory.EmptyBottles + quantity);
            tx = new BottleTransaction
            {
                Id = Guid.NewGuid(),
                TenantId = effectiveTenantId,
                BottleTypeId = bottleTypeId,
                CustomerId = customerId,
                TransactionType = BottleTransactionType.Exchanged,
                Quantity = quantity,
                PreviousFullBottles = prevFull,
                NewFullBottles = inventory.FullBottles,
                PreviousEmptyBottles = prevEmpty,
                NewEmptyBottles = inventory.EmptyBottles,
                ReferenceType = "Sale",
                ReferenceId = saleId,
                IdempotencyKey = normalizedKey,
                Notes = Truncate(notes, 500),
                CreatedBy = Truncate(createdBy, 100),
                CreatedAt = DateTime.UtcNow
            };
        }
        else
        {
            inventory.WithCustomers = checked(inventory.WithCustomers + quantity);

            var balance = await _balRepo.Query()
                .FirstOrDefaultAsync(x => x.CustomerId == customerId && x.BottleTypeId == bottleTypeId, cancellationToken);
            if (balance == null)
            {
                balance = new CustomerBottleBalance
                {
                    Id = Guid.NewGuid(),
                    TenantId = effectiveTenantId,
                    CustomerId = customerId,
                    BottleTypeId = bottleTypeId
                };
                await _balRepo.AddAsync(balance);
            }

            var safeUnitDeposit = Math.Max(0m, unitDepositAmount);
            var safeAdditional = Math.Max(0m, additionalDepositAmount);
            var itemTotalDeposit = Math.Round((quantity * safeUnitDeposit) + safeAdditional, 2);

            balance.Balance = checked(balance.Balance + quantity);
            balance.TotalDeposit = Math.Round(balance.TotalDeposit + itemTotalDeposit, 2);
            balance.LastUpdatedAt = DateTime.UtcNow;

            tx = new BottleTransaction
            {
                Id = Guid.NewGuid(),
                TenantId = effectiveTenantId,
                BottleTypeId = bottleTypeId,
                CustomerId = customerId,
                TransactionType = BottleTransactionType.Issued,
                Quantity = quantity,
                PreviousFullBottles = prevFull,
                NewFullBottles = inventory.FullBottles,
                PreviousEmptyBottles = prevEmpty,
                NewEmptyBottles = inventory.EmptyBottles,
                DepositAmount = itemTotalDeposit,
                ReferenceType = "Sale",
                ReferenceId = saleId,
                IdempotencyKey = normalizedKey,
                Notes = Truncate(notes, 500),
                CreatedBy = Truncate(createdBy, 100),
                CreatedAt = DateTime.UtcNow
            };
        }

        inventory.LastUpdatedAt = DateTime.UtcNow;
        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(bottleTypeId, prevFull, inventory.FullBottles, prevEmpty, inventory.EmptyBottles, tx);
    }

    public async Task<BottleSyncResult?> ReverseSaleItemReturnAsync(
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
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0 || !product.IsReturnable || !product.BottleTypeId.HasValue)
            return null;

        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId ?? product.TenantId;
        if (!await IsEnabledForTenantAsync(effectiveTenantId, cancellationToken))
            return null;

        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(product.BottleTypeId.Value, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var bottleTypeId = product.BottleTypeId.Value;
        await AcquireLockAsync(effectiveTenantId, bottleTypeId, cancellationToken);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var inventory = await _invRepo.Query()
            .FirstOrDefaultAsync(x => x.BottleTypeId == bottleTypeId, cancellationToken);
        if (inventory == null)
        {
            throw new InvalidOperationException(
                $"Bottle inventory not found for returnable product '{product.Name}'.");
        }

        var prevFull = inventory.FullBottles;
        var prevEmpty = inventory.EmptyBottles;
        decimal actualRefund = 0m;
        BottleTransactionType txType;

        if (isBottleExchange)
        {
            if (inventory.EmptyBottles < quantity)
            {
                throw new InvalidOperationException(
                    $"Cannot reverse exchanged bottles for '{product.Name}'. Required empty bottles: {quantity}, Available: {inventory.EmptyBottles}.");
            }

            inventory.EmptyBottles -= quantity;
            inventory.FullBottles = checked(inventory.FullBottles + quantity);
            txType = BottleTransactionType.Adjustment;
        }
        else
        {
            if (inventory.WithCustomers < quantity)
            {
                throw new InvalidOperationException(
                    $"Cannot reverse issued bottles for '{product.Name}'. Required bottles with customers: {quantity}, Available: {inventory.WithCustomers}.");
            }

            var balance = await _balRepo.Query()
                .FirstOrDefaultAsync(x => x.CustomerId == customerId && x.BottleTypeId == bottleTypeId, cancellationToken);
            if (balance == null || balance.Balance < quantity)
            {
                throw new InvalidOperationException(
                    $"Customer bottle balance is insufficient to reverse '{product.Name}' return. Required: {quantity}, Available: {balance?.Balance ?? 0}.");
            }

            actualRefund = Math.Round(Math.Clamp(refundDepositAmount, 0m, balance.TotalDeposit), 2);
            balance.Balance -= quantity;
            balance.TotalDeposit = Math.Round(balance.TotalDeposit - actualRefund, 2);
            balance.LastUpdatedAt = DateTime.UtcNow;

            inventory.WithCustomers -= quantity;
            inventory.FullBottles = checked(inventory.FullBottles + quantity);
            txType = BottleTransactionType.Returned;
        }

        inventory.LastUpdatedAt = DateTime.UtcNow;

        var tx = new BottleTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId,
            BottleTypeId = bottleTypeId,
            CustomerId = customerId,
            TransactionType = txType,
            Quantity = quantity,
            PreviousFullBottles = prevFull,
            NewFullBottles = inventory.FullBottles,
            PreviousEmptyBottles = prevEmpty,
            NewEmptyBottles = inventory.EmptyBottles,
            DepositAmount = actualRefund > 0 ? -actualRefund : 0m,
            ReferenceType = "SaleReturn",
            ReferenceId = saleId,
            IdempotencyKey = normalizedKey,
            Notes = Truncate(notes, 500),
            CreatedBy = Truncate(createdBy, 100),
            CreatedAt = DateTime.UtcNow
        };

        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(bottleTypeId, prevFull, inventory.FullBottles, prevEmpty, inventory.EmptyBottles, tx);
    }

    public async Task<BottleSyncResult?> ApplyEmptyBottleAdjustmentAsync(
        Guid? tenantId,
        Guid bottleTypeId,
        string adjustmentType,
        int quantity,
        string reason,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId;
        await AcquireLockAsync(effectiveTenantId, bottleTypeId, cancellationToken);
        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var inventory = await _invRepo.Query()
            .FirstOrDefaultAsync(x => x.BottleTypeId == bottleTypeId, cancellationToken);
        if (inventory == null)
            return null;

        var prevFull = inventory.FullBottles;
        var prevEmpty = inventory.EmptyBottles;
        var txType = BottleTransactionType.Adjustment;

        switch (adjustmentType)
        {
            case "Damaged":
                if (quantity <= 0)
                    throw new ArgumentException("Damaged quantity must be greater than zero.");
                if (inventory.EmptyBottles < quantity)
                    throw new InvalidOperationException($"Not enough empty bottles to mark damaged. Available: {inventory.EmptyBottles}, Requested: {quantity}.");
                inventory.EmptyBottles -= quantity;
                inventory.DamagedBottles = checked(inventory.DamagedBottles + quantity);
                txType = BottleTransactionType.Damaged;
                break;

            case "Lost":
                if (quantity <= 0)
                    throw new ArgumentException("Lost quantity must be greater than zero.");
                if (inventory.EmptyBottles < quantity)
                    throw new InvalidOperationException($"Not enough empty bottles to mark lost. Available: {inventory.EmptyBottles}, Requested: {quantity}.");
                inventory.EmptyBottles -= quantity;
                inventory.LostBottles = checked(inventory.LostBottles + quantity);
                txType = BottleTransactionType.Lost;
                break;

            case "Found":
                if (quantity <= 0)
                    throw new ArgumentException("Found quantity must be greater than zero.");
                inventory.EmptyBottles = checked(inventory.EmptyBottles + quantity);
                txType = BottleTransactionType.Adjustment;
                break;

            case "Correction":
                if (quantity == 0)
                    throw new ArgumentException("Correction quantity cannot be zero.");
                if (inventory.EmptyBottles + quantity < 0)
                    throw new InvalidOperationException($"Correction would result in negative empty bottles. Available: {inventory.EmptyBottles}, Adjustment: {quantity}.");
                inventory.EmptyBottles += quantity;
                txType = BottleTransactionType.Adjustment;
                break;

            default:
                throw new ArgumentException($"Unsupported bottle adjustment type '{adjustmentType}'.");
        }

        inventory.LastUpdatedAt = DateTime.UtcNow;

        var tx = new BottleTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId ?? inventory.TenantId,
            BottleTypeId = bottleTypeId,
            TransactionType = txType,
            Quantity = quantity,
            PreviousFullBottles = prevFull,
            NewFullBottles = inventory.FullBottles,
            PreviousEmptyBottles = prevEmpty,
            NewEmptyBottles = inventory.EmptyBottles,
            ReferenceType = "BottleAdjustment",
            IdempotencyKey = normalizedKey,
            Notes = Truncate($"[{adjustmentType}] {reason}".Trim(), 500),
            CreatedBy = Truncate(createdBy, 100),
            CreatedAt = DateTime.UtcNow
        };

        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(bottleTypeId, prevFull, inventory.FullBottles, prevEmpty, inventory.EmptyBottles, tx);
    }

    public async Task<BottleSyncResult> ApplyCustomerBottleReturnAsync(
        Guid? tenantId,
        Guid? customerId,
        Guid bottleTypeId,
        int quantity,
        decimal refundAmount,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new ArgumentException("Return quantity must be greater than zero.");

        if (refundAmount < 0)
            throw new ArgumentException("Refund amount cannot be negative.");

        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId;
        await AcquireLockAsync(effectiveTenantId, bottleTypeId, cancellationToken);
        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var balance = await _balRepo.Query()
            .FirstOrDefaultAsync(x => x.CustomerId == customerId && x.BottleTypeId == bottleTypeId, cancellationToken);

        if (balance == null || balance.Balance < quantity)
            throw new InvalidOperationException("Customer does not have enough bottles to return.");

        if (refundAmount > balance.TotalDeposit)
            throw new InvalidOperationException($"Refund amount ({refundAmount:N2}) cannot exceed the customer's deposit balance ({balance.TotalDeposit:N2}).");

        var inventory = await _invRepo.Query()
            .FirstOrDefaultAsync(x => x.BottleTypeId == bottleTypeId, cancellationToken)
            ?? throw new InvalidOperationException($"Bottle inventory not found for type {bottleTypeId}.");

        if (inventory.WithCustomers < quantity)
            throw new InvalidOperationException($"Bottle inventory with-customers balance ({inventory.WithCustomers}) is less than return quantity ({quantity}).");

        var prevFull = inventory.FullBottles;
        var prevEmpty = inventory.EmptyBottles;

        balance.Balance -= quantity;
        balance.TotalDeposit = Math.Round(balance.TotalDeposit - refundAmount, 2);
        balance.LastUpdatedAt = DateTime.UtcNow;

        inventory.WithCustomers -= quantity;
        inventory.EmptyBottles = checked(inventory.EmptyBottles + quantity);
        inventory.LastUpdatedAt = DateTime.UtcNow;

        var tx = new BottleTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId ?? balance.TenantId,
            BottleTypeId = bottleTypeId,
            CustomerId = customerId,
            TransactionType = BottleTransactionType.Returned,
            Quantity = quantity,
            PreviousFullBottles = prevFull,
            NewFullBottles = inventory.FullBottles,
            PreviousEmptyBottles = prevEmpty,
            NewEmptyBottles = inventory.EmptyBottles,
            DepositAmount = refundAmount == 0 ? 0m : -Math.Round(refundAmount, 2),
            ReferenceType = "CustomerReturn",
            IdempotencyKey = normalizedKey,
            CreatedBy = Truncate(createdBy, 100),
            CreatedAt = DateTime.UtcNow
        };

        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(bottleTypeId, prevFull, inventory.FullBottles, prevEmpty, inventory.EmptyBottles, tx);
    }

    public async Task<BottleSyncResult> AddFullBottlesAsync(
        Guid? tenantId,
        Guid productId,
        int quantity,
        string? notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity of full bottles to add must be a positive number greater than zero.");

        if (_productRepo == null)
            throw new InvalidOperationException("Product repository is not configured for BottleInventorySyncService.");

        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId;
        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(Guid.Empty, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var product = await _productRepo.Query()
            .Include(p => p.BottleType)
            .FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted, cancellationToken)
            ?? throw new KeyNotFoundException("Selected product was not found.");

        if (!product.IsReturnable || !product.BottleTypeId.HasValue || product.BottleType == null || product.BottleType.IsDeleted)
            throw new InvalidOperationException($"Product '{product.Name}' is not configured to use bottle management.");

        var bottleTypeId = product.BottleTypeId.Value;
        effectiveTenantId ??= product.TenantId;

        await AcquireLockAsync(effectiveTenantId, bottleTypeId, cancellationToken);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var inventory = await GetOrCreateInventoryAsync(effectiveTenantId, bottleTypeId, cancellationToken);
        var prevFull = inventory.FullBottles;
        var prevEmpty = inventory.EmptyBottles;

        inventory.FullBottles = checked(inventory.FullBottles + quantity);
        inventory.LastUpdatedAt = DateTime.UtcNow;

        var reasonPart = string.IsNullOrWhiteSpace(notes) ? string.Empty : $" Note: {notes.Trim()}";
        var tx = new BottleTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId ?? inventory.TenantId,
            BottleTypeId = bottleTypeId,
            TransactionType = BottleTransactionType.Received,
            Quantity = quantity,
            PreviousFullBottles = prevFull,
            NewFullBottles = inventory.FullBottles,
            PreviousEmptyBottles = prevEmpty,
            NewEmptyBottles = inventory.EmptyBottles,
            ReferenceType = "FullBottleAdd",
            ReferenceId = product.Id,
            IdempotencyKey = normalizedKey,
            Notes = Truncate($"Added {quantity} full bottle(s) for {product.Name} ({product.SKU}).{reasonPart}", 500),
            CreatedBy = Truncate(createdBy, 100),
            CreatedAt = DateTime.UtcNow
        };

        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(bottleTypeId, prevFull, inventory.FullBottles, prevEmpty, inventory.EmptyBottles, tx);
    }

    public async Task<BottleSyncResult> DecreaseFullBottlesAsync(
        Guid? tenantId,
        Guid? bottleTypeId,
        Guid? productId,
        int quantity,
        string? notes,
        string? createdBy,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new ArgumentException("Quantity of full bottles to decrease must be a positive number greater than zero.");

        if (_productRepo == null)
            throw new InvalidOperationException("Product repository is not configured for BottleInventorySyncService.");

        var effectiveTenantId = tenantId ?? _currentTenant?.TenantId;
        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(bottleTypeId ?? Guid.Empty, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        Product? selectedProduct = null;
        if (productId.HasValue && productId.Value != Guid.Empty)
        {
            selectedProduct = await _productRepo.Query()
                .Include(p => p.BottleType)
                .FirstOrDefaultAsync(p => p.Id == productId.Value && !p.IsDeleted, cancellationToken)
                ?? throw new KeyNotFoundException("Selected product was not found.");

            if (!selectedProduct.IsReturnable || !selectedProduct.BottleTypeId.HasValue)
                throw new InvalidOperationException($"Product '{selectedProduct.Name}' is not configured to use bottle management.");

            if (bottleTypeId.HasValue && bottleTypeId.Value != Guid.Empty && bottleTypeId.Value != selectedProduct.BottleTypeId.Value)
                throw new ArgumentException("Selected product does not use the specified bottle type.");

            bottleTypeId = selectedProduct.BottleTypeId.Value;
            effectiveTenantId ??= selectedProduct.TenantId;
        }

        if (!bottleTypeId.HasValue || bottleTypeId.Value == Guid.Empty)
            throw new ArgumentException("A valid bottle type or returnable product must be specified.");

        var resolvedBottleTypeId = bottleTypeId.Value;
        await AcquireLockAsync(effectiveTenantId, resolvedBottleTypeId, cancellationToken);
        if (normalizedKey != null && await TransactionExistsAsync(effectiveTenantId, normalizedKey, cancellationToken))
            return new BottleSyncResult(resolvedBottleTypeId, 0, 0, 0, 0, null, SkippedAsDuplicate: true);

        var inventory = await _invRepo.Query()
            .Include(x => x.BottleType)
            .FirstOrDefaultAsync(x => x.BottleTypeId == resolvedBottleTypeId, cancellationToken);
        if (inventory == null)
            throw new InvalidOperationException("Bottle inventory record not found for the selected bottle type.");

        // Validate against ALL non-deleted returnable products configured to use this bottle type.
        var linkedProducts = await _productRepo.Query()
            .AsNoTracking()
            .Where(p => !p.IsDeleted && p.IsReturnable && p.BottleTypeId == resolvedBottleTypeId)
            .Select(p => new { p.Id, p.Name, p.SKU, p.QuantityInStock })
            .ToListAsync(cancellationToken);

        var totalRequiredByProducts = linkedProducts.Sum(p => Math.Max(0, p.QuantityInStock));
        var currentFull = inventory.FullBottles;
        var maxRemovable = Math.Max(0, currentFull - totalRequiredByProducts);
        var remainingAfterDecrease = currentFull - quantity;
        var bottleTypeName = inventory.BottleType?.Name ?? "Selected bottle type";

        if (quantity > currentFull || remainingAfterDecrease < totalRequiredByProducts)
        {
            throw new InvalidOperationException(
                $"Cannot decrease {quantity} full bottle(s) for '{bottleTypeName}'. " +
                $"Current full bottles: {currentFull}. " +
                $"Required by product stock ({linkedProducts.Count} product(s)): {totalRequiredByProducts}. " +
                $"Maximum removable: {maxRemovable}. " +
                $"Remaining full bottles ({remainingAfterDecrease}) would be lower than the required product stock ({totalRequiredByProducts}).");
        }

        var prevFull = inventory.FullBottles;
        var prevEmpty = inventory.EmptyBottles;
        inventory.FullBottles = remainingAfterDecrease;
        inventory.LastUpdatedAt = DateTime.UtcNow;

        var productPart = selectedProduct != null
            ? $" (Product: {selectedProduct.Name} ({selectedProduct.SKU}))"
            : string.Empty;
        var reasonPart = string.IsNullOrWhiteSpace(notes) ? string.Empty : $" Note: {notes.Trim()}";

        var tx = new BottleTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId ?? inventory.TenantId,
            BottleTypeId = resolvedBottleTypeId,
            TransactionType = BottleTransactionType.Adjustment,
            Quantity = -quantity,
            PreviousFullBottles = prevFull,
            NewFullBottles = inventory.FullBottles,
            PreviousEmptyBottles = prevEmpty,
            NewEmptyBottles = inventory.EmptyBottles,
            ReferenceType = "FullBottleDecrease",
            ReferenceId = selectedProduct?.Id,
            IdempotencyKey = normalizedKey,
            Notes = Truncate($"Decreased {quantity} full bottle(s){productPart}.{reasonPart}", 500),
            CreatedBy = Truncate(createdBy, 100),
            CreatedAt = DateTime.UtcNow
        };

        await _txRepo.AddAsync(tx);
        return new BottleSyncResult(resolvedBottleTypeId, prevFull, inventory.FullBottles, prevEmpty, inventory.EmptyBottles, tx);
    }

    public Task<bool> HasTransactionWithIdempotencyKeyAsync(
        Guid? tenantId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var normalizedKey = NormalizeKey(idempotencyKey);
        if (normalizedKey == null)
            return Task.FromResult(false);

        return TransactionExistsAsync(tenantId ?? _currentTenant?.TenantId, normalizedKey, cancellationToken);
    }

    private Task AcquireLockAsync(Guid? tenantId, Guid bottleTypeId, CancellationToken cancellationToken)
        => _unitOfWork != null
            ? _unitOfWork.AcquireBottleTypeLockAsync(tenantId, bottleTypeId, cancellationToken)
            : Task.CompletedTask;

    private async Task<BottleInventory> GetOrCreateInventoryAsync(
        Guid? tenantId,
        Guid bottleTypeId,
        CancellationToken cancellationToken)
    {
        var inventory = await _invRepo.Query()
            .FirstOrDefaultAsync(x => x.BottleTypeId == bottleTypeId, cancellationToken);
        if (inventory != null)
            return inventory;

        inventory = new BottleInventory
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BottleTypeId = bottleTypeId,
            FullBottles = 0,
            EmptyBottles = 0,
            DamagedBottles = 0,
            LostBottles = 0,
            WithCustomers = 0,
            LastUpdatedAt = DateTime.UtcNow
        };
        await _invRepo.AddAsync(inventory);
        return inventory;
    }

    private async Task<bool> TransactionExistsAsync(
        Guid? tenantId,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        return await _txRepo.Query()
            .AsNoTracking()
            .AnyAsync(t => t.IdempotencyKey == idempotencyKey && (!tenantId.HasValue || t.TenantId == tenantId), cancellationToken);
    }

    private static string? NormalizeKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;
        var trimmed = key.Trim();
        return trimmed.Length > 128 ? trimmed[..128] : trimmed;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return value;
        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}

