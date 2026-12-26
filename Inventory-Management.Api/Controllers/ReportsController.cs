using Inventory_Management.Api.Authorization;
using Inventory_Management.Application.DTOs.Report;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace Inventory_Management.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/reports")]
[Tags("Reports")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status500InternalServerError)]
public class ReportsController : ControllerBase
{
    private readonly IReportService _reports;
    private readonly IPermissionService _permissionService;

    public ReportsController(IReportService reports, IPermissionService permissionService)
    {
        _reports = reports;
        _permissionService = permissionService;
    }

    [HttpGet("dashboard")]
    [RequirePermission(Permissions.Reports.ViewDashboard)]
    [EndpointSummary("Reports dashboard summary")]
    [ProducesResponseType(typeof(DashboardReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<DashboardReportDto>> Dashboard([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetDashboardAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("sales")]
    [RequirePermission(Permissions.Reports.ViewSales)]
    [EndpointSummary("Sales report")]
    [ProducesResponseType(typeof(SalesReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<SalesReportDto>> Sales([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetSalesAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("purchases")]
    [RequirePermission(Permissions.Reports.ViewPurchases)]
    [EndpointSummary("Purchase report")]
    [ProducesResponseType(typeof(PurchasesReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<PurchasesReportDto>> Purchases([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetPurchasesAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("inventory")]
    [RequirePermission(Permissions.Reports.ViewInventory)]
    [EndpointSummary("Inventory report")]
    [ProducesResponseType(typeof(InventoryReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<InventoryReportDto>> Inventory([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetInventoryAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("low-stock")]
    [RequirePermission(Permissions.Reports.ViewInventory)]
    [EndpointSummary("Low stock report")]
    [ProducesResponseType(typeof(LowStockReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<LowStockReportDto>> LowStock([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetLowStockAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("products")]
    [RequirePermission(Permissions.Reports.ViewSales)]
    [EndpointSummary("Product performance report")]
    [ProducesResponseType(typeof(ProductPerformanceReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<ProductPerformanceReportDto>> Products([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetProductsAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("customers")]
    [RequirePermission(Permissions.Reports.ViewSales)]
    [EndpointSummary("Customer report")]
    [ProducesResponseType(typeof(CustomerReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<CustomerReportDto>> Customers([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetCustomersAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("suppliers")]
    [RequirePermission(Permissions.Reports.ViewPurchases)]
    [EndpointSummary("Supplier report")]
    [ProducesResponseType(typeof(SupplierReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<SupplierReportDto>> Suppliers([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetSuppliersAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("profit")]
    [RequirePermission(Permissions.Reports.ViewProfit)]
    [EndpointSummary("Profit report")]
    [ProducesResponseType(typeof(ProfitReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<ProfitReportDto>> Profit([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetProfitAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("stock-transactions")]
    [RequirePermission(Permissions.Reports.ViewDashboard, Permissions.Reports.ViewSales, Permissions.Inventory.ViewMovements)]
    [EndpointSummary("Stock movement report")]
    [ProducesResponseType(typeof(StockMovementReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<StockMovementReportDto>> StockTransactions([FromQuery] ReportFilterDto filter, CancellationToken cancellationToken)
        => Execute(filter, () => _reports.GetStockMovementsAsync(filter, cancellationToken), cancellationToken);

    [HttpGet("export/{reportType}")]
    [RequirePermission(Permissions.Reports.Export)]
    [EnableRateLimiting("ExportLimiter")]
    [EndpointSummary("Export a report as CSV, Excel, or PDF")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Export(
        string reportType,
        [FromQuery] ReportFilterDto filter,
        [FromQuery] string format = "csv",
        CancellationToken cancellationToken = default)
    {
        try
        {
            var tenantName = User.FindFirstValue("TenantName") ?? "TrackStack";
            var userName = User.FindFirstValue(ClaimTypes.Name) ?? "System User";
            var file = await _reports.ExportAsync(reportType, filter, format, tenantName, userName, cancellationToken);
            return File(file.Content, file.ContentType, file.FileName);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }

    [HttpGet("export/composite")]
    [RequirePermission(Permissions.Reports.Export)]
    [EnableRateLimiting("ExportLimiter")]
    [EndpointSummary("Export a highly detailed composite report")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ExportComposite(
        [FromQuery] ReportFilterDto filter,
        [FromQuery] string format = "pdf",
        CancellationToken cancellationToken = default)
    {
        try
        {
            var tenantName = User.FindFirstValue("TenantName") ?? "TrackStack";
            var userName = User.FindFirstValue(ClaimTypes.Name) ?? "System User";
            var file = await _reports.ExportCompositeAsync(tenantName, userName, filter, format, cancellationToken);
            return File(file.Content, file.ContentType, file.FileName);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }

    private async Task<ActionResult<T>> Execute<T>(ReportFilterDto filter, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var canViewAllSales = !string.IsNullOrEmpty(userId)
                              && await _permissionService.HasPermissionAsync(userId, Permissions.Sales.ViewAll, cancellationToken);

        if (!canViewAllSales)
        {
            filter.UserId = userId;
        }

        try
        {
            return Ok(await action());
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }
}
