using Inventory_Management.Domain.Entities;
using Inventory_Management.Application.Interfaces.Repositories;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleTypes.Commands;

public class DeleteBottleTypeCommand : IRequest<bool>
{
    public Guid Id { get; set; }
}

public class DeleteBottleTypeCommandHandler : IRequestHandler<DeleteBottleTypeCommand, bool>
{
    private readonly IGenericRepository<BottleType> _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IGenericRepository<Product>? _productRepository;
    private readonly IGenericRepository<CustomerBottleBalance>? _balanceRepository;

    public DeleteBottleTypeCommandHandler(
        IGenericRepository<BottleType> repository,
        IUnitOfWork unitOfWork,
        IGenericRepository<Product>? productRepository = null,
        IGenericRepository<CustomerBottleBalance>? balanceRepository = null)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _productRepository = productRepository;
        _balanceRepository = balanceRepository;
    }

    public async Task<bool> Handle(DeleteBottleTypeCommand request, CancellationToken cancellationToken)
    {
        var entity = await _repository.Query()
            .FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (entity == null) return false;

        if (_productRepository != null)
        {
            var activeProductCount = await _productRepository.Query()
                .AsNoTracking()
                .CountAsync(p => !p.IsDeleted && p.IsReturnable && p.BottleTypeId == request.Id, cancellationToken);
            if (activeProductCount > 0)
            {
                throw new InvalidOperationException(
                    $"Cannot delete bottle type '{entity.Name}' because it is assigned to {activeProductCount} active product(s). Remove or reassign those products first.");
            }
        }

        if (_balanceRepository != null)
        {
            var unreturnedBottles = await _balanceRepository.Query()
                .AsNoTracking()
                .Where(b => b.BottleTypeId == request.Id && b.Balance > 0)
                .SumAsync(b => b.Balance, cancellationToken);
            if (unreturnedBottles > 0)
            {
                throw new InvalidOperationException(
                    $"Cannot delete bottle type '{entity.Name}' because customers still hold {unreturnedBottles} unreturned bottle(s) of this type.");
            }
        }

        await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            entity.IsActive = false;
            entity.UpdatedAt = DateTime.UtcNow;
            await _repository.SoftDeleteAsync(entity.Id);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        return true;
    }
}
