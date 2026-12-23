using Inventory_Management.Domain.Entities;
using Inventory_Management.Application.Features.BottleReports.DTOs;
using Inventory_Management.Application.Interfaces.Repositories;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Features.BottleReports.Queries;

public class GetBottleDashboardStatsQuery : IRequest<BottleDashboardStatsDto>
{
}

public class GetBottleDashboardStatsQueryHandler : IRequestHandler<GetBottleDashboardStatsQuery, BottleDashboardStatsDto>
{
    private readonly IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> _invRepo;
    private readonly IGenericRepository<CustomerBottleBalance> _balRepo;
    private readonly IGenericRepository<BottleType> _btRepo;

    public GetBottleDashboardStatsQueryHandler(
        IGenericRepository<Inventory_Management.Domain.Entities.BottleInventory> invRepo,
        IGenericRepository<CustomerBottleBalance> balRepo,
        IGenericRepository<BottleType> btRepo)
    {
        _invRepo = invRepo;
        _balRepo = balRepo;
        _btRepo = btRepo;
    }

    public async Task<BottleDashboardStatsDto> Handle(GetBottleDashboardStatsQuery request, CancellationToken cancellationToken)
    {
        var activeBottleTypeIds = await _btRepo.Query()
            .AsNoTracking()
            .Select(bt => bt.Id)
            .ToListAsync(cancellationToken);

        var inventory = activeBottleTypeIds.Count == 0
            ? new List<Inventory_Management.Domain.Entities.BottleInventory>()
            : await _invRepo.Query()
                .AsNoTracking()
                .Where(x => activeBottleTypeIds.Contains(x.BottleTypeId))
                .ToListAsync(cancellationToken);

        var balances = await _balRepo.Query().AsNoTracking().ToListAsync(cancellationToken);

        var totalFull = inventory.Sum(x => x.FullBottles);
        var totalEmpty = inventory.Sum(x => x.EmptyBottles);

        return new BottleDashboardStatsDto
        {
            TotalBottleTypes = activeBottleTypeIds.Count,
            TotalFullBottles = totalFull,
            TotalEmptyBottles = totalEmpty,
            TotalBottles = totalFull + totalEmpty,
            TotalBottlesWithCustomers = inventory.Sum(x => x.WithCustomers),
            TotalDamagedBottles = inventory.Sum(x => x.DamagedBottles),
            TotalLostBottles = inventory.Sum(x => x.LostBottles),
            TotalPendingDepositLiability = balances.Sum(x => x.TotalDeposit)
        };
    }
}

