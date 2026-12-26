using Inventory_Management.Application.DTOs.Common;
using Inventory_Management.Application.DTOs.Sale;

namespace Inventory_Management.Application.Interfaces.Services;

public interface ISaleService
{
    Task<SaleDto> CreateSaleAsync(CreateSaleDto dto, string? userId, string? cashierName);
    Task<SaleDto> CreateSaleAsync(CreateSaleDto dto, string? userId, string? cashierName, bool includeCost);
    Task<PagedResponse<SaleDto>> GetPagedSalesAsync(SaleFilterDto filter, string? currentUserId, string? currentRole);
    Task<PagedResponse<SaleDto>> GetPagedSalesAsync(SaleFilterDto filter, string? currentUserId, bool canViewAllSales, bool includeCost);
    Task<SaleDto> GetByIdAsync(Guid id);
    Task<SaleDto> GetByIdAsync(Guid id, bool includeCost);
    Task<SaleDto> ReturnItemsAsync(Guid id, SaleReturnRequestDto dto, string? currentUserId, string? currentRole);
    Task CancelSaleAsync(Guid id, string? currentUserId, string? currentRole);
}
