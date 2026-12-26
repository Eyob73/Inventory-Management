using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Notification;
using Inventory_Management.Application.DTOs.Sale;
using Inventory_Management.Application.DTOs.SaleItem;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services;

public class SaleService : ISaleService
{
    private readonly ISaleRepository _saleRepository;
    private readonly IGenericRepository<Product> _productRepository;
    private readonly IGenericRepository<ProductVariant>? _variantRepository;
    private readonly IGenericRepository<Customer> _customerRepository;
    private readonly IGenericRepository<PaymentVerification> _verificationRepository;
    private readonly IInventoryService _inventoryService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IBackgroundTaskQueue _taskQueue;
    private readonly ICurrentTenant _currentTenant;
    private readonly MediatR.IMediator _mediator;
    private readonly IGenericRepository<StockBatch>? _stockBatchRepository;
    private readonly IGenericRepository<StockBatchAllocation>? _stockBatchAllocationRepository;
    private readonly IGenericRepository<InventoryTransaction>? _transactionRepository;
    private readonly IBottleInventorySyncService? _bottleSyncService;
    private readonly IGenericRepository<BottleType>? _bottleTypeRepository;

    public SaleService(
        ISaleRepository saleRepository,
        IGenericRepository<Product> productRepository,
        IGenericRepository<Customer> customerRepository,
        IGenericRepository<PaymentVerification> verificationRepository,
        IInventoryService inventoryService,
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IBackgroundTaskQueue taskQueue,
        ICurrentTenant currentTenant,
        MediatR.IMediator mediator,
        IGenericRepository<ProductVariant>? variantRepository = null,
        IGenericRepository<StockBatch>? stockBatchRepository = null,
        IGenericRepository<StockBatchAllocation>? stockBatchAllocationRepository = null,
        IGenericRepository<InventoryTransaction>? transactionRepository = null,
        IBottleInventorySyncService? bottleSyncService = null,
        IGenericRepository<BottleType>? bottleTypeRepository = null)
    {
        _saleRepository = saleRepository;
        _productRepository = productRepository;
        _customerRepository = customerRepository;
        _verificationRepository = verificationRepository;
        _inventoryService = inventoryService;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _taskQueue = taskQueue;
        _currentTenant = currentTenant;
        _mediator = mediator;
        _variantRepository = variantRepository;
        _stockBatchRepository = stockBatchRepository;
        _stockBatchAllocationRepository = stockBatchAllocationRepository;
        _transactionRepository = transactionRepository;
        _bottleSyncService = bottleSyncService;
        _bottleTypeRepository = bottleTypeRepository;
    }

    public Task<SaleDto> CreateSaleAsync(CreateSaleDto dto, string? userId, string? cashierName)
        => CreateSaleAsync(dto, userId, cashierName, includeCost: false);

    public async Task<SaleDto> CreateSaleAsync(CreateSaleDto dto, string? userId, string? cashierName, bool includeCost)
    {
        if (dto.Items == null || dto.Items.Count == 0)
            throw new InvalidOperationException("A sale cannot be completed with an empty cart.");

        foreach (var item in dto.Items)
        {
            if (item.Quantity <= 0)
                throw new InvalidOperationException($"Invalid item quantity: {item.Quantity}. Quantity must be greater than zero.");
            if (item.UnitPrice < 0)
                throw new InvalidOperationException($"Invalid unit price: {item.UnitPrice}. Price cannot be negative.");
        }

        var idempotencyKey = NormalizeIdempotencyKey(dto.IdempotencyKey);
        if (idempotencyKey != null)
        {
            var existing = await _saleRepository.Query()
                .AsNoTracking()
                .Include(s => s.SaleItems)
                    .ThenInclude(si => si.ProductVariant)
                        .ThenInclude(v => v!.VariantAttributeValues.Where(l => !l.IsDeleted))
                            .ThenInclude(l => l.VariantAttributeValue!)
                                .ThenInclude(val => val.VariantAttribute)
                .Include(s => s.PaymentVerification)
                    .ThenInclude(pv => pv!.PaymentDestination)
                .FirstOrDefaultAsync(s => s.IdempotencyKey == idempotencyKey);
            if (existing != null)
                return MapToDto(existing, includeCost);
        }

        Sale? created = null;
        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async () =>
            {
            var productsDict = new Dictionary<Guid, Product>();
            var variantsDict = new Dictionary<Guid, ProductVariant>();
            var variantRequestedQty = new Dictionary<Guid, int>();
            var simpleRequestedQty = new Dictionary<Guid, int>();

            foreach (var item in dto.Items)
            {
                if (!productsDict.ContainsKey(item.ProductId))
                {
                    var product = await _productRepository.GetByIdAsync(item.ProductId)
                        ?? throw new KeyNotFoundException($"Product with ID {item.ProductId} was not found.");
                    productsDict[item.ProductId] = product;
                }

                var prod = productsDict[item.ProductId];
                if (prod.HasVariants)
                {
                    if (!item.ProductVariantId.HasValue || item.ProductVariantId.Value == Guid.Empty)
                    {
                        throw new InvalidOperationException(
                            $"Product '{prod.Name}' has variants. Please select a variant before completing the sale.");
                    }

                    if (_variantRepository == null)
                        throw new InvalidOperationException("Variant repository is not configured.");

                    if (!variantsDict.TryGetValue(item.ProductVariantId.Value, out var variant))
                    {
                        variant = await _variantRepository.Query()
                            .Include(v => v.VariantAttributeValues.Where(l => !l.IsDeleted))
                                .ThenInclude(l => l.VariantAttributeValue!)
                                    .ThenInclude(val => val.VariantAttribute)
                            .FirstOrDefaultAsync(v => v.Id == item.ProductVariantId.Value && v.ProductId == prod.Id)
                            ?? throw new KeyNotFoundException($"Variant with ID {item.ProductVariantId} was not found for '{prod.Name}'.");

                        variantsDict[variant.Id] = variant;
                    }

                    if (!variant.IsActive)
                    {
                        throw new InvalidOperationException(
                            $"Variant '{prod.Name} - {variant.Name}' is inactive and cannot be sold.");
                    }

                    var cumulativeQty = variantRequestedQty.GetValueOrDefault(variant.Id, 0) + item.Quantity;
                    variantRequestedQty[variant.Id] = cumulativeQty;
                    if (variant.StockQuantity < cumulativeQty)
                    {
                        throw new InvalidOperationException(
                            $"Insufficient stock for variant '{prod.Name} - {variant.Name}' ({variant.SKU}). Available: {variant.StockQuantity}, Requested: {cumulativeQty}.");
                    }
                }
                else
                {
                    if (item.ProductVariantId.HasValue && item.ProductVariantId.Value != Guid.Empty)
                    {
                        throw new InvalidOperationException(
                            $"Product '{prod.Name}' is a simple product and does not accept variant IDs.");
                    }

                    var cumulativeQty = simpleRequestedQty.GetValueOrDefault(prod.Id, 0) + item.Quantity;
                    simpleRequestedQty[prod.Id] = cumulativeQty;
                    if (prod.QuantityInStock < cumulativeQty)
                    {
                        throw new InvalidOperationException(
                            $"Insufficient stock for product '{prod.Name}'. Available: {prod.QuantityInStock}, Requested: {cumulativeQty}.");
                    }
                }
            }

            string? customerName = dto.CustomerName;
            if (dto.CustomerId.HasValue)
            {
                var customer = await _customerRepository.GetByIdAsync(dto.CustomerId.Value);
                if (customer != null)
                    customerName = customer.Name;
            }

            if (dto.AdditionalBottleDeposit < 0)
                throw new InvalidOperationException("Additional bottle deposit cannot be negative.");

            var tenantId = _currentTenant?.TenantId;
            var bottleEnabled = _bottleSyncService == null
                || await _bottleSyncService.IsEnabledForTenantAsync(tenantId);

            // Resolve authoritative bottle deposit amounts from BottleType in deterministic lock order
            var bottleDepositsByType = new Dictionary<Guid, decimal>();
            if (bottleEnabled && _bottleTypeRepository != null)
            {
                var bottleTypeIds = productsDict.Values
                    .Where(p => p.IsReturnable && p.BottleTypeId.HasValue)
                    .Select(p => p.BottleTypeId!.Value)
                    .Distinct()
                    .OrderBy(id => id)
                    .ToList();

                foreach (var btId in bottleTypeIds)
                {
                    await _unitOfWork.AcquireBottleTypeLockAsync(tenantId, btId);
                    var authoritativeDeposit = await _bottleTypeRepository.Query()
                        .AsNoTracking()
                        .Where(b => b.Id == btId && !b.IsDeleted)
                        .Select(b => (decimal?)b.DepositAmount)
                        .FirstOrDefaultAsync();
                    if (authoritativeDeposit.HasValue)
                    {
                        bottleDepositsByType[btId] = Math.Round(Math.Max(0m, authoritativeDeposit.Value), 2);
                    }
                }
            }

            decimal ResolveItemBottleDeposit(Product prod, decimal clientDeposit)
            {
                if (!bottleEnabled)
                    return 0m;

                if (prod.IsReturnable && prod.BottleTypeId.HasValue)
                {
                    if (bottleDepositsByType.TryGetValue(prod.BottleTypeId.Value, out var authoritative))
                        return authoritative;
                    return Math.Round(Math.Max(0m, prod.BottleDepositAmount), 2);
                }

                return Math.Max(0m, clientDeposit);
            }

            var sale = new Sale
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                SaleNumber = await _saleRepository.GenerateUniqueSaleNumberAsync(),
                SaleDate = DateTime.UtcNow,
                CustomerId = dto.CustomerId,
                CustomerName = customerName,
                UserId = userId,
                CashierName = cashierName,
                PaymentMethod = (!string.IsNullOrWhiteSpace(dto.PaymentMethod) && dto.PaymentMethod.Equals("Mobile Banking", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(dto.BankName))
                    ? $"Mobile Banking ({dto.BankName.Trim()})"
                    : (string.IsNullOrWhiteSpace(dto.PaymentMethod) ? "Cash" : dto.PaymentMethod),
                Notes = dto.Notes,
                Status = "Completed",
                IdempotencyKey = idempotencyKey,
                CreatedAt = DateTime.UtcNow
            };

            decimal subtotal = 0m;

            foreach (var itemDto in dto.Items)
            {
                var product = productsDict[itemDto.ProductId];
                var variant = itemDto.ProductVariantId.HasValue && itemDto.ProductVariantId.Value != Guid.Empty
                    ? variantsDict[itemDto.ProductVariantId.Value]
                    : null;

                decimal lineSubtotal = itemDto.Quantity * itemDto.UnitPrice;
                decimal lineDiscount = Math.Max(0m, itemDto.DiscountAmount);
                decimal lineTotal = Math.Max(0m, lineSubtotal - lineDiscount);

                var saleItemId = Guid.NewGuid();
                var fallbackCost = variant != null
                    ? StockBatchHelper.GetDefaultVariantCost(variant, product)
                    : product.Cost;

                decimal snapshotUnitCost = Math.Round(Math.Max(0m, fallbackCost), 2);
                decimal snapshotTotalCost = Math.Round(itemDto.Quantity * snapshotUnitCost, 2);
                Guid? singleBatchId = null;
                List<StockBatchAllocation>? allocations = null;

                if (_stockBatchRepository != null && _stockBatchAllocationRepository != null)
                {
                    var consumed = await StockBatchHelper.ConsumeBatchesFifoAsync(
                        _stockBatchRepository,
                        _stockBatchAllocationRepository,
                        tenantId ?? product.TenantId,
                        product.Id,
                        variant?.Id,
                        itemDto.Quantity,
                        fallbackCost,
                        StockBatchAllocationType.Sale,
                        saleItemId: saleItemId);

                    snapshotUnitCost = consumed.UnitCost;
                    snapshotTotalCost = consumed.TotalCost;
                    singleBatchId = consumed.SingleBatchId;
                    allocations = consumed.Allocations;
                }

                var txNotes = variant != null
                    ? $"Sale {sale.SaleNumber} ({variant.Name})"
                    : $"Sale {sale.SaleNumber}";

                var txId = await _inventoryService.ApplyStockChangeAsync(
                    product.Id,
                    variant?.Id,
                    -itemDto.Quantity,
                    InventoryTransactionType.Sale,
                    sale.Id,
                    "Sale",
                    txNotes,
                    userId,
                    unitCost: snapshotUnitCost,
                    totalCost: snapshotTotalCost,
                    stockBatchId: singleBatchId);

                if (allocations != null && txId != Guid.Empty)
                {
                    foreach (var alloc in allocations)
                        alloc.InventoryTransactionId = txId;
                }

                subtotal += lineSubtotal;

                string? attrsJson = null;
                if (variant != null)
                {
                    var mappedVariant = ProductDtoMapper.MapVariant(variant);
                    attrsJson = ProductDtoMapper.SerializeAttributesSnapshot(mappedVariant.Attributes);
                }

                sale.SaleItems.Add(new SaleItem
                {
                    Id = saleItemId,
                    TenantId = tenantId ?? product.TenantId,
                    SaleId = sale.Id,
                    ProductId = product.Id,
                    ProductVariantId = variant?.Id,
                    ProductName = product.Name,
                    VariantName = variant?.Name,
                    VariantAttributesJson = attrsJson,
                    SKU = variant?.SKU ?? product.SKU,
                    Quantity = itemDto.Quantity,
                    ReturnedQuantity = 0,
                    UnitPrice = itemDto.UnitPrice,
                    DiscountAmount = lineDiscount,
                    Subtotal = lineSubtotal,
                    TotalPrice = lineTotal,
                    UnitCost = snapshotUnitCost,
                    TotalCost = snapshotTotalCost,
                    ReturnedTotalCost = 0m,
                    IsBottleExchange = bottleEnabled && itemDto.IsBottleExchange,
                    BottleDepositAmount = ResolveItemBottleDeposit(product, itemDto.BottleDepositAmount)
                });
            }

            sale.Subtotal = subtotal;
            sale.DiscountAmount = Math.Max(0m, dto.DiscountAmount);
            sale.TaxAmount = Math.Max(0m, dto.TaxAmount);
            sale.AdditionalBottleDeposit = bottleEnabled ? Math.Max(0m, dto.AdditionalBottleDeposit) : 0m;
            sale.TotalBottleDeposit = bottleEnabled
                ? sale.SaleItems
                    .Where(si => !si.IsBottleExchange)
                    .Sum(si => si.BottleDepositAmount * si.Quantity)
                : 0m;
            sale.TotalAmount = Math.Max(0m, subtotal - sale.DiscountAmount + sale.TaxAmount);
            sale.AmountReceived = dto.AmountReceived;

            decimal totalCustomerPayable = sale.TotalAmount + sale.TotalBottleDeposit + sale.AdditionalBottleDeposit;
            sale.ChangeAmount = sale.PaymentMethod.Equals("Cash", StringComparison.OrdinalIgnoreCase)
                ? Math.Max(0m, dto.AmountReceived - totalCustomerPayable)
                : 0m;

            if (dto.PaymentVerificationId.HasValue && dto.PaymentVerificationId.Value != Guid.Empty)
            {
                var verification = await _verificationRepository.GetByIdAsync(dto.PaymentVerificationId.Value)
                    ?? throw new KeyNotFoundException($"Payment verification with ID '{dto.PaymentVerificationId.Value}' was not found.");

                if (verification.Status != PaymentVerificationStatus.Verified && verification.IsManualReviewApproved != true)
                {
                    throw new InvalidOperationException($"Cannot link unverified payment transaction (status: {verification.Status}).");
                }

                if (verification.SaleId.HasValue && verification.SaleId.Value != Guid.Empty && verification.SaleId.Value != sale.Id)
                {
                    throw new InvalidOperationException("This verification record has already been associated with another sale.");
                }

                sale.PaymentVerificationId = verification.Id;
                sale.IsPaymentVerified = true;
                sale.PaymentVerificationStatus = "Verified";
                verification.SaleId = sale.Id;
                await _verificationRepository.UpdateAsync(verification);

                var bank = verification.PaymentDestination?.BankName ?? verification.PaymentDestination?.Name ?? verification.BankCode ?? verification.Provider;
                if (!string.IsNullOrWhiteSpace(bank))
                {
                    if (bank.Equals("Telebirr", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(verification.BankCode, "telebirr", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(verification.Provider, "telebirr", StringComparison.OrdinalIgnoreCase))
                    {
                        sale.PaymentMethod = "Telebirr";
                    }
                    else if (sale.PaymentMethod.StartsWith("Mobile Banking", StringComparison.OrdinalIgnoreCase) || sale.PaymentMethod == "Mobile Payment")
                    {
                        sale.PaymentMethod = $"Mobile Banking ({bank})";
                    }
                }
            }
            else if (dto.VerificationSkipped)
            {
                sale.IsPaymentVerified = false;
                sale.PaymentVerificationStatus = "Skipped";
                var auditNote = $"[Payment Verification Skipped by {cashierName ?? userId ?? "Cashier"} at {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC]";
                sale.Notes = string.IsNullOrWhiteSpace(sale.Notes) ? auditNote : $"{sale.Notes}\n{auditNote}";
            }
            else
            {
                sale.IsPaymentVerified = false;
                sale.PaymentVerificationStatus = "Unverified";
            }

            await _saleRepository.AddAsync(sale);
            await _unitOfWork.SaveChangesAsync();
            created = sale;

            var bottleCmd = new Inventory_Management.Application.Features.Sales.Commands.ProcessSaleBottlesCommand
            {
                SaleId = sale.Id,
                CustomerId = sale.CustomerId,
                User = cashierName ?? userId ?? "System",
                AdditionalBottleDeposit = sale.AdditionalBottleDeposit,
                Items = dto.Items.Select(x => new Inventory_Management.Application.Features.Sales.Commands.ProcessSaleBottleItem
                {
                    ProductId = x.ProductId,
                    Quantity = x.Quantity,
                    IsBottleExchange = x.IsBottleExchange,
                    BottleDepositAmount = ResolveItemBottleDeposit(productsDict[x.ProductId], x.BottleDepositAmount)
                }).ToList()
            };
                await _mediator.Send(bottleCmd);
            });
        }
        catch (DbUpdateException) when (idempotencyKey != null)
        {
            var existing = await _saleRepository.Query()
                .AsNoTracking()
                .Include(s => s.SaleItems)
                    .ThenInclude(si => si.ProductVariant)
                        .ThenInclude(v => v!.VariantAttributeValues.Where(l => !l.IsDeleted))
                            .ThenInclude(l => l.VariantAttributeValue!)
                                .ThenInclude(val => val.VariantAttribute)
                .Include(s => s.PaymentVerification)
                    .ThenInclude(pv => pv!.PaymentDestination)
                .FirstOrDefaultAsync(s => s.IdempotencyKey == idempotencyKey);
            if (existing != null)
                return MapToDto(existing, includeCost);
            throw;
        }

        if (created != null)
        {
            var tenantId = _currentTenant?.TenantId;
            await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                _taskQueue,
                _notificationService,
                tenantId,
                new[] { "Admin", "Manager" },
                new NotificationDto
                {
                    Title = "Sale Completed",
                    Message = $"Sale {created.SaleNumber} was completed successfully ({created.TotalAmount:N2} ETB).",
                    Type = "info",
                    Icon = "receipt",
                    RelatedEntityId = created.Id,
                    RelatedEntityType = "Sale",
                    Link = $"/sales-history/{created.Id}"
                });

            if (created.IsPaymentVerified)
            {
                await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                    _taskQueue,
                    _notificationService,
                    tenantId,
                    new[] { "Admin", "Manager" },
                    new NotificationDto
                    {
                        Title = "Payment Received",
                        Message = $"Verified {created.PaymentMethod} payment of {created.AmountReceived:N2} ETB received for Sale {created.SaleNumber}.",
                        Type = "success",
                        Icon = "payments",
                        RelatedEntityId = created.Id,
                        RelatedEntityType = "Sale",
                        Link = $"/sales-history/{created.Id}"
                    });
            }
            else if (dto.VerificationSkipped)
            {
                await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
                    _taskQueue,
                    _notificationService,
                    tenantId,
                    new[] { "Admin", "Manager" },
                    new NotificationDto
                    {
                        Title = "Payment Verification Skipped",
                        Message = $"Payment verification was skipped on Sale {created.SaleNumber} by {cashierName ?? "Cashier"}.",
                        Type = "warning",
                        Icon = "warning_amber",
                        RelatedEntityId = created.Id,
                        RelatedEntityType = "Sale",
                        Link = $"/sales-history/{created.Id}"
                    });
            }
        }

        return MapToDto(created!, includeCost);
    }

    public Task<PagedResponse<SaleDto>> GetPagedSalesAsync(SaleFilterDto filter, string? currentUserId, string? currentRole)
    {
        var privileged = IsPrivilegedRole(currentRole);
        return GetPagedSalesAsync(filter, currentUserId, canViewAllSales: privileged, includeCost: privileged);
    }

    public async Task<PagedResponse<SaleDto>> GetPagedSalesAsync(SaleFilterDto filter, string? currentUserId, bool canViewAllSales, bool includeCost)
    {
        var repoRole = canViewAllSales ? "Admin" : "Sales";
        var pagedSales = await _saleRepository.GetPagedSalesAsync(filter, currentUserId, repoRole);
        return new PagedResponse<SaleDto>
        {
            Items = pagedSales.Items.Select(s => MapToDto(s, includeCost)).ToList(),
            TotalCount = pagedSales.TotalCount,
            Page = pagedSales.Page,
            PageSize = pagedSales.PageSize
        };
    }

    public Task<SaleDto> GetByIdAsync(Guid id) => GetByIdAsync(id, includeCost: false);

    public async Task<SaleDto> GetByIdAsync(Guid id, bool includeCost)
    {
        var sale = await _saleRepository.GetWithItemsByIdAsync(id)
            ?? throw new KeyNotFoundException($"Sale transaction with ID '{id}' was not found.");

        return MapToDto(sale, includeCost);
    }

    public async Task<SaleDto> ReturnItemsAsync(Guid id, SaleReturnRequestDto dto, string? currentUserId, string? currentRole)
    {
        if (!IsPrivilegedRole(currentRole))
            throw new UnauthorizedAccessException("Only Administrators and Managers can process sales returns.");

        if (dto.Items == null || dto.Items.Count == 0)
            throw new ArgumentException("Please specify at least one item to return.");

        if (dto.Items.Any(i => i.Quantity <= 0))
            throw new ArgumentException("Return quantity must be greater than zero.");

        if (dto.Items.Select(i => i.SaleItemId).Distinct().Count() != dto.Items.Count)
            throw new ArgumentException("Duplicate sale items are not allowed in a single return request.");

        string saleNumber = string.Empty;
        decimal returnedRevenueTotal = 0m;

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var sale = await _saleRepository.Query()
                .Include(s => s.SaleItems)
                    .ThenInclude(si => si.Product)
                .Include(s => s.SaleItems)
                    .ThenInclude(si => si.ProductVariant)
                .FirstOrDefaultAsync(s => s.Id == id)
                ?? throw new KeyNotFoundException($"Sale transaction with ID '{id}' was not found.");

            if (!sale.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Only completed sales can have items returned.");

            var reasonSuffix = string.IsNullOrWhiteSpace(dto.Notes) ? string.Empty : $" - {dto.Notes.Trim()}";

            foreach (var req in dto.Items)
            {
                var item = sale.SaleItems.FirstOrDefault(si => si.Id == req.SaleItemId)
                    ?? throw new KeyNotFoundException($"Sale item with ID '{req.SaleItemId}' was not found on sale '{sale.SaleNumber}'.");

                var returnableQty = item.Quantity - item.ReturnedQuantity;
                if (req.Quantity > returnableQty)
                {
                    throw new InvalidOperationException(
                        $"Cannot return {req.Quantity} unit(s) of '{item.ProductName}'. Maximum returnable: {returnableQty}.");
                }

                var newReturnedQty = item.ReturnedQuantity + req.Quantity;
                var prevReturnedRev = item.ReturnedQuantity == 0
                    ? 0m
                    : Math.Round(item.TotalPrice * item.ReturnedQuantity / item.Quantity, 2);
                var nextReturnedRev = newReturnedQty == item.Quantity
                    ? item.TotalPrice
                    : Math.Round(item.TotalPrice * newReturnedQty / item.Quantity, 2);
                var lineReturnedRev = Math.Max(0m, nextReturnedRev - prevReturnedRev);

                var notes = item.ProductVariantId.HasValue
                    ? $"Return of sale {sale.SaleNumber} ({item.VariantName ?? item.SKU}){reasonSuffix}"
                    : $"Return of sale {sale.SaleNumber}{reasonSuffix}";

                var txId = await _inventoryService.ApplyStockChangeAsync(
                    item.ProductId,
                    item.ProductVariantId,
                    req.Quantity,
                    InventoryTransactionType.SaleReturn,
                    sale.Id,
                    "SaleReturn",
                    notes,
                    currentUserId);

                var fallbackCost = item.ProductVariant != null
                    ? StockBatchHelper.GetDefaultVariantCost(item.ProductVariant, item.Product)
                    : (item.Product?.Cost ?? 0m);

                decimal restoredCost = Math.Round(req.Quantity * (item.UnitCost ?? fallbackCost), 2);
                Guid? singleBatchId = null;

                if (_stockBatchRepository != null && _stockBatchAllocationRepository != null)
                {
                    var restored = await StockBatchHelper.RestoreSaleItemBatchesAsync(
                        _stockBatchRepository,
                        _stockBatchAllocationRepository,
                        item,
                        req.Quantity,
                        fallbackCost,
                        sale.Id,
                        sale.SaleNumber,
                        txId != Guid.Empty ? txId : null,
                        currentUserId);

                    restoredCost = restored.TotalRestoredCost;
                    singleBatchId = restored.SingleBatchId;
                }

                if (_transactionRepository != null && txId != Guid.Empty)
                {
                    var tx = await _transactionRepository.GetByIdAsync(txId);
                    if (tx != null)
                    {
                        tx.UnitCost = Math.Round(restoredCost / req.Quantity, 2);
                        tx.TotalCost = restoredCost;
                        tx.StockBatchId = singleBatchId;
                    }
                }

                item.ReturnedQuantity = newReturnedQty;
                item.ReturnedTotalCost = Math.Round(item.ReturnedTotalCost + restoredCost, 2);

                if (_bottleSyncService != null && item.Product != null && item.Product.IsReturnable && item.Product.BottleTypeId.HasValue)
                {
                    var refundDeposit = item.IsBottleExchange
                        ? 0m
                        : Math.Round(req.Quantity * item.BottleDepositAmount, 2);
                    await _bottleSyncService.ReverseSaleItemReturnAsync(
                        _currentTenant?.TenantId ?? sale.TenantId,
                        item.Product,
                        req.Quantity,
                        item.IsBottleExchange,
                        refundDeposit,
                        sale.CustomerId,
                        sale.Id,
                        notes,
                        currentUserId,
                        idempotencyKey: $"sale:{sale.Id}:item:{item.Id}:ret:{newReturnedQty}");
                }

                sale.ReturnedAmount = Math.Round(Math.Min(sale.TotalAmount, sale.ReturnedAmount + lineReturnedRev), 2);
                returnedRevenueTotal += lineReturnedRev;
            }

            if (sale.SaleItems.All(si => si.ReturnedQuantity >= si.Quantity))
            {
                sale.Status = "Cancelled";
                sale.ReturnedAmount = sale.TotalAmount;
            }

            await _saleRepository.UpdateAsync(sale);
            await _unitOfWork.SaveChangesAsync();
            saleNumber = sale.SaleNumber;
        });

        await NotificationDispatchHelper.TryQueueRolesNotificationAsync(
            _taskQueue,
            _notificationService,
            _currentTenant?.TenantId,
            new[] { "Admin", "Manager" },
            new NotificationDto
            {
                Title = "Sale Return Processed",
                Message = $"Returned items worth {returnedRevenueTotal:N2} ETB from sale {saleNumber} and restored stock.",
                Type = "warning",
                Icon = "assignment_return",
                RelatedEntityId = id,
                RelatedEntityType = "Sale",
                Link = $"/sales-history/{id}"
            });

        return await GetByIdAsync(id, includeCost: true);
    }

    public async Task CancelSaleAsync(Guid id, string? currentUserId, string? currentRole)
    {
        if (!IsPrivilegedRole(currentRole))
        {
            throw new UnauthorizedAccessException("Only Administrators and Managers can cancel sales.");
        }

        Sale? cancelledSale = null;
        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var sale = ((_stockBatchRepository != null || _bottleSyncService != null)
                ? await _saleRepository.Query()
                    .Include(s => s.SaleItems)
                        .ThenInclude(si => si.Product)
                    .Include(s => s.SaleItems)
                        .ThenInclude(si => si.ProductVariant)
                    .FirstOrDefaultAsync(s => s.Id == id)
                : await _saleRepository.GetWithItemsByIdAsync(id))
                ?? throw new KeyNotFoundException($"Sale transaction with ID '{id}' was not found.");

            if (sale.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Sale '{sale.SaleNumber}' is already cancelled.");

            foreach (var item in sale.SaleItems)
            {
                var unreturnedQty = item.Quantity - item.ReturnedQuantity;
                if (unreturnedQty <= 0)
                    continue;

                var notes = item.ProductVariantId.HasValue
                    ? $"Return of sale {sale.SaleNumber} ({item.VariantName ?? item.SKU})"
                    : $"Return of sale {sale.SaleNumber}";

                var txId = await _inventoryService.ApplyStockChangeAsync(
                    item.ProductId,
                    item.ProductVariantId,
                    unreturnedQty,
                    InventoryTransactionType.SaleReturn,
                    sale.Id,
                    "SaleReturn",
                    notes,
                    currentUserId);

                var fallbackCost = item.ProductVariant != null
                    ? StockBatchHelper.GetDefaultVariantCost(item.ProductVariant, item.Product)
                    : (item.Product?.Cost ?? 0m);

                decimal restoredCost = Math.Round(unreturnedQty * (item.UnitCost ?? fallbackCost), 2);
                Guid? singleBatchId = null;

                if (_stockBatchRepository != null && _stockBatchAllocationRepository != null)
                {
                    var restored = await StockBatchHelper.RestoreSaleItemBatchesAsync(
                        _stockBatchRepository,
                        _stockBatchAllocationRepository,
                        item,
                        unreturnedQty,
                        fallbackCost,
                        sale.Id,
                        sale.SaleNumber,
                        txId != Guid.Empty ? txId : null,
                        currentUserId);

                    restoredCost = restored.TotalRestoredCost;
                    singleBatchId = restored.SingleBatchId;
                }

                if (_transactionRepository != null && txId != Guid.Empty)
                {
                    var tx = await _transactionRepository.GetByIdAsync(txId);
                    if (tx != null)
                    {
                        tx.UnitCost = Math.Round(restoredCost / unreturnedQty, 2);
                        tx.TotalCost = restoredCost;
                        tx.StockBatchId = singleBatchId;
                    }
                }

                item.ReturnedQuantity = item.Quantity;
                item.ReturnedTotalCost = item.TotalCost ?? Math.Round(item.ReturnedTotalCost + restoredCost, 2);

                if (_bottleSyncService != null && item.Product != null && item.Product.IsReturnable && item.Product.BottleTypeId.HasValue)
                {
                    var refundDeposit = item.IsBottleExchange
                        ? 0m
                        : Math.Round(unreturnedQty * item.BottleDepositAmount, 2);
                    await _bottleSyncService.ReverseSaleItemReturnAsync(
                        _currentTenant?.TenantId ?? sale.TenantId,
                        item.Product,
                        unreturnedQty,
                        item.IsBottleExchange,
                        refundDeposit,
                        sale.CustomerId,
                        sale.Id,
                        notes,
                        currentUserId,
                        idempotencyKey: $"sale:{sale.Id}:item:{item.Id}:cancel");
                }
            }

            var trackedSale = (_stockBatchRepository != null || _bottleSyncService != null) ? sale : (await _saleRepository.GetByIdAsync(id) ?? sale);
            trackedSale.Status = "Cancelled";
            trackedSale.ReturnedAmount = trackedSale.TotalAmount;
            await _saleRepository.UpdateAsync(trackedSale);
            await _unitOfWork.SaveChangesAsync();
            cancelledSale = trackedSale;
        });

        if (cancelledSale != null)
        {
            await NotificationDispatchHelper.TryQueueRolesAndUserNotificationAsync(
                _taskQueue,
                _notificationService,
                _currentTenant?.TenantId,
                new[] { "Admin", "Manager" },
                cancelledSale.UserId,
                new NotificationDto
                {
                    Title = "Sale Cancelled",
                    Message = $"Sale {cancelledSale.SaleNumber} was cancelled and stock was restored.",
                    Type = "danger",
                    Icon = "cancel",
                    RelatedEntityId = cancelledSale.Id,
                    RelatedEntityType = "Sale",
                    Link = $"/sales-history/{cancelledSale.Id}"
                });
        }
    }

    private static bool IsPrivilegedRole(string? role)
        => !string.IsNullOrEmpty(role) &&
           (role.Equals("Admin", StringComparison.OrdinalIgnoreCase) ||
            role.Equals("Manager", StringComparison.OrdinalIgnoreCase));

    private static string? NormalizeIdempotencyKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;
        var trimmed = key.Trim();
        return trimmed.Length > 128 ? trimmed[..128] : trimmed;
    }

    private static SaleDto MapToDto(Sale s, bool includeCost)
    {
        var pv = s.PaymentVerification;
        var bankName = pv?.PaymentDestination?.BankName ?? pv?.PaymentDestination?.Name ?? pv?.BankCode;
        var provider = pv?.Provider;

        var paymentMethod = s.PaymentMethod;

        if (paymentMethod.Equals("Telebirr", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(provider, "telebirr", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(bankName, "telebirr", StringComparison.OrdinalIgnoreCase))
        {
            paymentMethod = "Telebirr";
            if (string.IsNullOrWhiteSpace(bankName)) bankName = "Telebirr";
            if (string.IsNullOrWhiteSpace(provider)) provider = "telebirr";
        }
        else if (paymentMethod.StartsWith("Mobile Banking (", StringComparison.OrdinalIgnoreCase) && paymentMethod.EndsWith(")"))
        {
            if (string.IsNullOrWhiteSpace(bankName))
            {
                bankName = paymentMethod["Mobile Banking (".Length..^1].Trim();
            }
        }
        else if (paymentMethod.Equals("Mobile Banking", StringComparison.OrdinalIgnoreCase) ||
                 paymentMethod.Equals("Mobile Payment", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(bankName))
            {
                paymentMethod = $"Mobile Banking ({bankName})";
            }
            else
            {
                paymentMethod = "Mobile Banking";
            }
        }

        return new()
        {
            Id = s.Id,
            TenantId = s.TenantId,
            SaleNumber = s.SaleNumber,
            SaleDate = s.SaleDate,
            CustomerId = s.CustomerId,
            CustomerName = s.CustomerName,
            UserId = s.UserId,
            CashierName = s.CashierName,
            Subtotal = s.Subtotal,
            DiscountAmount = s.DiscountAmount,
            TaxAmount = s.TaxAmount,
            AdditionalBottleDeposit = s.AdditionalBottleDeposit,
            TotalBottleDeposit = s.TotalBottleDeposit > 0
                ? s.TotalBottleDeposit
                : s.SaleItems.Where(si => !si.IsBottleExchange).Sum(si => si.BottleDepositAmount * si.Quantity),
            TotalAmount = s.TotalAmount,
            ReturnedAmount = s.ReturnedAmount,
            PaymentMethod = paymentMethod,
            BankName = bankName,
            PaymentProvider = provider,
            AmountReceived = s.AmountReceived,
            ChangeAmount = s.ChangeAmount,
            Notes = s.Notes,
            Status = s.Status,
            PaymentVerificationId = s.PaymentVerificationId,
            IsPaymentVerified = s.IsPaymentVerified,
            PaymentVerificationStatus = s.PaymentVerificationStatus,
            CreatedAt = s.CreatedAt,
            Items = s.SaleItems.Select(si => new SaleItemDto
            {
                Id = si.Id,
                TenantId = si.TenantId,
                SaleId = si.SaleId,
                ProductId = si.ProductId,
                ProductName = si.ProductName,
                ProductVariantId = si.ProductVariantId,
                VariantName = si.VariantName ?? si.ProductVariant?.Name,
                SKU = si.SKU,
                VariantAttributes = si.ProductVariant != null
                    ? ProductDtoMapper.MapVariant(si.ProductVariant).Attributes
                    : ProductDtoMapper.DeserializeAttributesSnapshot(si.VariantAttributesJson),
                Quantity = si.Quantity,
                ReturnedQuantity = si.ReturnedQuantity,
                UnitPrice = si.UnitPrice,
                DiscountAmount = si.DiscountAmount,
                Subtotal = si.Subtotal,
                TotalPrice = si.TotalPrice,
                UnitCost = includeCost ? si.UnitCost : null,
                TotalCost = includeCost ? si.TotalCost : null,
                ReturnedTotalCost = includeCost ? si.ReturnedTotalCost : null,
                IsBottleExchange = si.IsBottleExchange,
                BottleDepositAmount = si.BottleDepositAmount
            }).ToList()
        };
    }
}
