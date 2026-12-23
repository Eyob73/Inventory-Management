namespace Inventory_Management.Application.Interfaces.Repositories;

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken cancellationToken = default);
    Task AcquireBottleTypeLockAsync(Guid? tenantId, Guid bottleTypeId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
