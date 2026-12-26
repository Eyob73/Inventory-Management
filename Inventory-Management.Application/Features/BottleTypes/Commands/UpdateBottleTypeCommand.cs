using Inventory_Management.Domain.Entities;
using Inventory_Management.Application.Interfaces.Repositories;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleTypes.Commands;

public class UpdateBottleTypeCommand : IRequest<bool>
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal DepositAmount { get; set; }
    public string Capacity { get; set; } = string.Empty;
    public string Material { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int Quantity { get; set; }
}

public class UpdateBottleTypeCommandHandler : IRequestHandler<UpdateBottleTypeCommand, bool>
{
    private readonly IGenericRepository<BottleType> _repository;
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _inventoryRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IGenericRepository<Product>? _productRepository;

    public UpdateBottleTypeCommandHandler(
        IGenericRepository<BottleType> repository,
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> inventoryRepo,
        IUnitOfWork unitOfWork,
        IGenericRepository<Product>? productRepository = null)
    {
        _repository = repository;
        _inventoryRepo = inventoryRepo;
        _unitOfWork = unitOfWork;
        _productRepository = productRepository;
    }

    public async Task<bool> Handle(UpdateBottleTypeCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Bottle type name is required.");
        if (request.DepositAmount < 0)
            throw new ArgumentException("Deposit amount cannot be negative.");

        var trimmedName = request.Name.Trim();
        var newDepositAmount = Math.Round(request.DepositAmount, 2);
        var found = true;

        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async () =>
            {
                var targetMeta = await _repository.Query()
                    .AsNoTracking()
                    .Where(x => x.Id == request.Id)
                    .Select(x => new { x.Id, x.TenantId })
                    .FirstOrDefaultAsync(cancellationToken);
                if (targetMeta == null)
                {
                    found = false;
                    return;
                }

                await _unitOfWork.AcquireBottleTypeLockAsync(targetMeta.TenantId, targetMeta.Id, cancellationToken);

                var entity = await _repository.Query().FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
                if (entity == null)
                {
                    found = false;
                    return;
                }

                var duplicate = await _repository.Query()
                    .AsNoTracking()
                    .AnyAsync(x => x.Id != request.Id && x.Name.ToLower() == trimmedName.ToLower(), cancellationToken);
                if (duplicate)
                    throw new InvalidOperationException($"Another bottle type named '{trimmedName}' already exists.");

                var bottleChanged =
                    !string.Equals(entity.Name, trimmedName, StringComparison.Ordinal)
                    || !string.Equals(entity.Description, request.Description, StringComparison.Ordinal)
                    || entity.DepositAmount != newDepositAmount
                    || !string.Equals(entity.Capacity, request.Capacity, StringComparison.Ordinal)
                    || !string.Equals(entity.Material, request.Material, StringComparison.Ordinal)
                    || entity.IsActive != request.IsActive;

                var now = DateTime.UtcNow;

                var inventory = await _inventoryRepo.Query().FirstOrDefaultAsync(x => x.BottleTypeId == request.Id, cancellationToken);
                var createdInventory = false;
                if (inventory == null)
                {
                    var newInventory = new Inventory_Management.Domain.Entities.BottleInventory
                    {
                        BottleTypeId = entity.Id,
                        EmptyBottles = 0,
                        FullBottles = 0,
                        DamagedBottles = 0,
                        LostBottles = 0,
                        WithCustomers = 0,
                        LastUpdatedAt = now
                    };
                    await _inventoryRepo.AddAsync(newInventory);
                    createdInventory = true;
                }

                // Synchronize deposit amounts to currently associated returnable products whose value differs.
                // Historical sales, purchase records, bottle transactions, and customer balances are intentionally untouched.
                var productsToUpdate = _productRepository != null
                    ? await _productRepository.Query()
                        .Where(p => !p.IsDeleted
                            && p.IsReturnable
                            && p.BottleTypeId == entity.Id
                            && (!entity.TenantId.HasValue || p.TenantId == entity.TenantId)
                            && p.BottleDepositAmount != newDepositAmount)
                        .ToListAsync(cancellationToken)
                    : [];

                if (!bottleChanged && !createdInventory && productsToUpdate.Count == 0)
                {
                    return;
                }

                if (bottleChanged)
                {
                    entity.Name = trimmedName;
                    entity.Description = request.Description;
                    entity.DepositAmount = newDepositAmount;
                    entity.Capacity = request.Capacity;
                    entity.Material = request.Material;
                    entity.IsActive = request.IsActive;
                    entity.UpdatedAt = now;
                }

                foreach (var product in productsToUpdate)
                {
                    product.BottleDepositAmount = newDepositAmount;
                    product.UpdatedAt = now;
                }

                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }, cancellationToken);
        }
        catch (DbUpdateException ex) when (IsBottleTypeDuplicateNameException(ex))
        {
            throw new InvalidOperationException($"Another bottle type named '{trimmedName}' already exists.");
        }

        return found;
    }

    private static bool IsBottleTypeDuplicateNameException(DbUpdateException ex)
    {
        var msg = ex.InnerException?.Message ?? ex.Message;
        return msg.Contains("IX_BottleTypes", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("BottleTypes_TenantId_Name", StringComparison.OrdinalIgnoreCase);
    }
}

