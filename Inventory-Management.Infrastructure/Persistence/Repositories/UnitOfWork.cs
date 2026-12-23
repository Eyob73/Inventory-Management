using System.Security.Cryptography;
using System.Text;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Infrastructure.Persistence.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Infrastructure.Persistence.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _context;

    public UnitOfWork(AppDbContext context)
    {
        _context = context;
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new InvalidOperationException(
                "The stock record was updated by another user. Please retry the operation.");
        }
    }

    public async Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken cancellationToken = default)
    {
        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                await operation();
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken);
                throw;
            }
        });
    }

    public async Task AcquireBottleTypeLockAsync(
        Guid? tenantId,
        Guid bottleTypeId,
        CancellationToken cancellationToken = default)
    {
        if (!_context.Database.IsNpgsql() || _context.Database.CurrentTransaction == null)
            return;

        var rawKey = $"bottle-type:{tenantId?.ToString("N") ?? "global"}:{bottleTypeId:N}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawKey));
        var lockKey = BitConverter.ToInt64(hash, 0);

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({lockKey})",
            cancellationToken);
    }
}
