using Inventory_Management.Domain.Entities;
using Inventory_Management.Application.Interfaces.Repositories;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleTypes.Commands;

public class CreateBottleTypeCommand : IRequest<Guid>
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal DepositAmount { get; set; }
    public string Capacity { get; set; } = string.Empty;
    public string Material { get; set; } = string.Empty;
    public int Quantity { get; set; }
}

public class CreateBottleTypeCommandHandler : IRequestHandler<CreateBottleTypeCommand, Guid>
{
    private readonly IGenericRepository<BottleType> _repository;
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _inventoryRepo;
    private readonly IGenericRepository<BottleTransaction>? _txRepo;
    private readonly IUnitOfWork _unitOfWork;

    public CreateBottleTypeCommandHandler(
        IGenericRepository<BottleType> repository,
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> inventoryRepo,
        IUnitOfWork unitOfWork,
        IGenericRepository<BottleTransaction>? txRepo = null)
    {
        _repository = repository;
        _inventoryRepo = inventoryRepo;
        _unitOfWork = unitOfWork;
        _txRepo = txRepo;
    }

    public async Task<Guid> Handle(CreateBottleTypeCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Bottle type name is required.");
        if (request.DepositAmount < 0)
            throw new ArgumentException("Deposit amount cannot be negative.");
        if (request.Quantity < 0)
            throw new ArgumentException("Opening empty bottle quantity cannot be negative.");

        var trimmedName = request.Name.Trim();
        var duplicate = await _repository.Query()
            .AsNoTracking()
            .AnyAsync(b => b.Name.ToLower() == trimmedName.ToLower(), cancellationToken);
        if (duplicate)
            throw new InvalidOperationException($"A bottle type named '{trimmedName}' already exists.");

        var entity = new BottleType
        {
            Name = trimmedName,
            Description = request.Description,
            DepositAmount = Math.Round(request.DepositAmount, 2),
            Capacity = request.Capacity,
            Material = request.Material,
            IsActive = true
        };

        var inventory = new Inventory_Management.Domain.Entities.BottleInventory
        {
            BottleTypeId = entity.Id,
            EmptyBottles = request.Quantity,
            FullBottles = 0,
            DamagedBottles = 0,
            LostBottles = 0,
            WithCustomers = 0,
            LastUpdatedAt = DateTime.UtcNow
        };

        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async () =>
            {
                await _repository.AddAsync(entity);
                await _inventoryRepo.AddAsync(inventory);

                if (request.Quantity > 0 && _txRepo != null)
                {
                    await _txRepo.AddAsync(new BottleTransaction
                    {
                        BottleTypeId = entity.Id,
                        TransactionType = BottleTransactionType.Adjustment,
                        Quantity = request.Quantity,
                        PreviousFullBottles = 0,
                        NewFullBottles = 0,
                        PreviousEmptyBottles = 0,
                        NewEmptyBottles = request.Quantity,
                        ReferenceType = "OpeningBalance",
                        Notes = $"Opening empty bottle balance (0 -> {request.Quantity})",
                        CreatedBy = "System",
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }, cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw new InvalidOperationException($"A bottle type named '{trimmedName}' already exists.");
        }

        return entity.Id;
    }
}


