using System.Security;
using System.Text;
using Inventory_Management.Application.Common;
using Inventory_Management.Application.DTOs.Expenses;
using Inventory_Management.Application.Interfaces.Repositories.Expenses;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Domain.Entities.Expenses;
using Inventory_Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Inventory_Management.Application.Services.Expenses;

public class ExpenseReportService : IExpenseReportService
{
    private readonly IExpenseRepository<Expense> _expenseRepo;
    private readonly IExpenseRepository<ExpenseSettings> _settingsRepo;
    private readonly IExpenseBudgetService _budgetService;
    private readonly IExpenseAuditService _auditService;
    private readonly ICurrentTenant _currentTenant;

    public ExpenseReportService(
        IExpenseRepository<Expense> expenseRepo,
        IExpenseRepository<ExpenseSettings> settingsRepo,
        IExpenseBudgetService budgetService,
        IExpenseAuditService auditService,
        ICurrentTenant currentTenant)
    {
        _expenseRepo = expenseRepo;
        _settingsRepo = settingsRepo;
        _budgetService = budgetService;
        _auditService = auditService;
        _currentTenant = currentTenant;
    }

    public async Task<ExpenseReportDto> GenerateReportAsync(
        ExpenseReportQueryDto query,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        var tenantId = RequireTenantId();
        var ownerUserId = ExpenseAuthorizationHelper.RequireOwnerUserId(actor);
        var type = (query.ReportType ?? "monthly").Trim().ToLowerInvariant().Replace("-", "_");
        var defaultPreset = type switch
        {
            "daily" => "today",
            "weekly" => "this_week",
            "yearly" => "this_year",
            _ => "this_month"
        };

        var (resolvedStart, resolvedEnd) = ExpenseDateRangeHelper.ResolveRange(
            string.IsNullOrWhiteSpace(query.DateRange) ? defaultPreset : query.DateRange,
            query.StartDate,
            query.EndDate);

        var start = resolvedStart ?? new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = resolvedEnd ?? ExpenseDateRangeHelper.EndOfDay(start.AddMonths(1).AddDays(-1));
        var (prevStart, prevEnd) = ExpenseDateRangeHelper.GetPreviousPeriod(start, end);

        var settings = await _settingsRepo.Query().AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.OwnerUserId == ownerUserId, cancellationToken);
        var currency = settings?.CurrencyCode ?? "ETB";

        var q = _expenseRepo.Query().AsNoTracking()
            .Include(e => e.Category)
            .Include(e => e.PaymentMethod)
            .Include(e => e.RecurringExpense)
            .Include(e => e.Attachments)
            .Where(e => e.TenantId == tenantId && e.OwnerUserId == ownerUserId && e.Status == ExpenseStatus.Paid);

        if (query.CategoryId.HasValue)
            q = q.Where(e => e.CategoryId == query.CategoryId.Value);
        if (query.PaymentMethodId.HasValue)
            q = q.Where(e => e.PaymentMethodId == query.PaymentMethodId.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(e =>
                e.Title.ToLower().Contains(term) ||
                (e.VendorName != null && e.VendorName.ToLower().Contains(term)) ||
                (e.PaidTo != null && e.PaidTo.ToLower().Contains(term)));
        }

        var currentExpenses = await q
            .Where(e => e.ExpenseDate >= start && e.ExpenseDate <= end)
            .OrderByDescending(e => e.ExpenseDate)
            .ToListAsync(cancellationToken);

        var previousTotal = await q
            .Where(e => e.ExpenseDate >= prevStart && e.ExpenseDate <= prevEnd)
            .SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        var totalAmount = currentExpenses.Sum(e => e.Amount);
        var totalCount = currentExpenses.Count;
        var days = Math.Max(1, (end.Date - start.Date).Days + 1);
        var changeAmt = totalAmount - previousTotal;
        var changePct = previousTotal > 0
            ? decimal.Round((changeAmt / previousTotal) * 100m, 2)
            : (totalAmount > 0 ? 100m : 0m);

        var categories = currentExpenses
            .GroupBy(e => new
            {
                e.CategoryId,
                Name = e.Category?.Name ?? "Uncategorized",
                Icon = e.Category?.Icon ?? "category",
                Color = e.Category?.Color ?? "#64748b"
            })
            .Select(g => new ExpenseCategoryBreakdownDto
            {
                CategoryId = g.Key.CategoryId,
                CategoryName = g.Key.Name,
                Icon = g.Key.Icon,
                Color = g.Key.Color,
                Amount = decimal.Round(g.Sum(x => x.Amount), 2),
                Count = g.Count(),
                Percentage = totalAmount > 0 ? decimal.Round((g.Sum(x => x.Amount) / totalAmount) * 100m, 2) : 0m
            })
            .OrderByDescending(c => c.Amount)
            .ToList();

        var methods = currentExpenses
            .GroupBy(e => new
            {
                e.PaymentMethodId,
                Name = e.PaymentMethod?.Name ?? "Unspecified",
                Icon = e.PaymentMethod?.Icon ?? "payments"
            })
            .Select(g => new ExpensePaymentMethodBreakdownDto
            {
                PaymentMethodId = g.Key.PaymentMethodId,
                PaymentMethodName = g.Key.Name,
                Icon = g.Key.Icon,
                Amount = decimal.Round(g.Sum(x => x.Amount), 2),
                Count = g.Count(),
                Percentage = totalAmount > 0 ? decimal.Round((g.Sum(x => x.Amount) / totalAmount) * 100m, 2) : 0m
            })
            .OrderByDescending(m => m.Amount)
            .ToList();

        var trend = BuildTrend(currentExpenses, type, start, end);
        var safePage = Math.Max(1, query.Page);
        var safeSize = Math.Clamp(query.PageSize, 1, 200);

        var report = new ExpenseReportDto
        {
            ReportType = type,
            CurrencyCode = currency,
            StartDate = start,
            EndDate = end,
            PreviousStartDate = prevStart,
            PreviousEndDate = prevEnd,
            TotalAmount = decimal.Round(totalAmount, 2),
            TotalCount = totalCount,
            AveragePerDay = decimal.Round(totalAmount / days, 2),
            AveragePerTransaction = totalCount > 0 ? decimal.Round(totalAmount / totalCount, 2) : 0m,
            HighestTransactionAmount = totalCount > 0 ? decimal.Round(currentExpenses.Max(e => e.Amount), 2) : 0m,
            PreviousPeriodTotal = decimal.Round(previousTotal, 2),
            PeriodChangeAmount = decimal.Round(changeAmt, 2),
            PeriodChangePercent = changePct,
            Trend = trend,
            Categories = categories,
            PaymentMethods = methods,
            Page = safePage,
            PageSize = safeSize,
            TotalRowCount = currentExpenses.Count,
            Transactions = currentExpenses
                .Skip((safePage - 1) * safeSize)
                .Take(safeSize)
                .Select(ExpenseService.MapExpense)
                .ToList()
        };

        if (type == "budget")
        {
            var budgets = await _budgetService.GetAllAsync(actor, categoryId: query.CategoryId, cancellationToken: cancellationToken);
            report.Budgets = budgets.Where(b => b.StartDate <= end && b.EndDate >= start).ToList();
            report.TotalRowCount = report.Budgets.Count;
        }

        if (type == "history")
        {
            var logs = await _auditService.GetLogsAsync(
                actor,
                startDate: start,
                endDate: end,
                page: safePage,
                pageSize: safeSize,
                cancellationToken: cancellationToken);
            report.History = logs.Items;
            report.TotalRowCount = logs.TotalCount;
        }

        return report;
    }

    public async Task<(byte[] Content, string ContentType, string FileName)> ExportReportAsync(
        ExpenseReportQueryDto query,
        string format,
        ExpenseAuthorizationHelper.ExpenseUserContext actor,
        CancellationToken cancellationToken = default)
    {
        query.Page = 1;
        query.PageSize = 200;
        var report = await GenerateReportAsync(query, actor, cancellationToken);
        var fmt = (format ?? "csv").Trim().ToLowerInvariant();
        var stem = $"expense-report-{report.ReportType}-{report.StartDate:yyyyMMdd}-{report.EndDate:yyyyMMdd}";

        return fmt switch
        {
            "xlsx" or "excel" => (
                BuildSpreadsheetMl(report, actor.DisplayName),
                "application/vnd.ms-excel",
                $"{stem}.xls"),
            "pdf" => (
                BuildPdf(report, actor.DisplayName),
                "application/pdf",
                $"{stem}.pdf"),
            _ => (
                BuildCsv(report),
                "text/csv",
                $"{stem}.csv")
        };
    }

    private static List<ExpenseTrendPointDto> BuildTrend(List<Expense> expenses, string type, DateTime start, DateTime end)
    {
        var days = (end.Date - start.Date).Days + 1;
        if (type == "yearly" || days > 92)
        {
            var result = new List<ExpenseTrendPointDto>();
            var cursor = new DateTime(start.Year, start.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            while (cursor <= end)
            {
                var next = cursor.AddMonths(1);
                var items = expenses.Where(e => e.ExpenseDate >= cursor && e.ExpenseDate < next).ToList();
                result.Add(new ExpenseTrendPointDto
                {
                    Label = cursor.ToString("MMM yyyy"),
                    PeriodStart = cursor,
                    Amount = decimal.Round(items.Sum(x => x.Amount), 2),
                    Count = items.Count
                });
                cursor = next;
            }
            return result;
        }

        if (days > 35)
        {
            var result = new List<ExpenseTrendPointDto>();
            var cursor = ExpenseDateRangeHelper.GetStartOfWeekMonday(start);
            while (cursor <= end)
            {
                var next = cursor.AddDays(7);
                var items = expenses.Where(e => e.ExpenseDate >= cursor && e.ExpenseDate < next).ToList();
                result.Add(new ExpenseTrendPointDto
                {
                    Label = $"{cursor:MMM dd}",
                    PeriodStart = cursor,
                    Amount = decimal.Round(items.Sum(x => x.Amount), 2),
                    Count = items.Count
                });
                cursor = next;
            }
            return result;
        }

        var daily = new List<ExpenseTrendPointDto>();
        for (var d = start.Date; d <= end.Date; d = d.AddDays(1))
        {
            var items = expenses.Where(e => e.ExpenseDate.Date == d).ToList();
            daily.Add(new ExpenseTrendPointDto
            {
                Label = d.ToString("MMM dd"),
                PeriodStart = DateTime.SpecifyKind(d, DateTimeKind.Utc),
                Amount = decimal.Round(items.Sum(x => x.Amount), 2),
                Count = items.Count
            });
        }
        return daily;
    }

    private static byte[] BuildCsv(ExpenseReportDto report)
    {
        var sb = new StringBuilder();
        static string Esc(string? val)
        {
            var s = val ?? string.Empty;
            if (s.Contains('"') || s.Contains(',') || s.Contains('\n') || s.Contains('\r'))
                return $"\"{s.Replace("\"", "\"\"")}\"";
            return s;
        }

        sb.AppendLine("Date,Title,Category,Payment Method,Reference,Vendor,Paid To,Amount,Status,Notes");
        foreach (var e in report.Transactions)
        {
            sb.AppendLine(string.Join(",",
                e.ExpenseDate.ToString("yyyy-MM-dd"),
                Esc(e.Title),
                Esc(e.CategoryName ?? "Uncategorized"),
                Esc(e.PaymentMethodName ?? "Unspecified"),
                Esc(e.PaymentReference),
                Esc(e.VendorName),
                Esc(e.PaidTo),
                e.Amount.ToString("0.00"),
                e.Status.ToString(),
                Esc(e.Notes)));
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static byte[] BuildSpreadsheetMl(ExpenseReportDto report, string generatedBy)
    {
        var sb = new StringBuilder();
        sb.Append("""
            <?xml version="1.0"?>
            <?mso-application progid="Excel.Sheet"?>
            <Workbook xmlns="urn:schemas-microsoft-com:office:spreadsheet" xmlns:ss="urn:schemas-microsoft-com:office:spreadsheet">
            """);

        void Row(IEnumerable<string> cells)
        {
            sb.Append("<Row>");
            foreach (var cell in cells)
                sb.Append($"<Cell><Data ss:Type=\"String\">{SecurityElement.Escape(cell ?? "")}</Data></Cell>");
            sb.Append("</Row>");
        }

        sb.Append("<Worksheet ss:Name=\"Summary\"><Table>");
        Row(["Expense Tracker Report"]);
        Row(["Report Type", report.ReportType.ToUpperInvariant()]);
        Row(["Period", $"{report.StartDate:yyyy-MM-dd} to {report.EndDate:yyyy-MM-dd}"]);
        Row(["Generated By", generatedBy]);
        Row(["Total Expenses", $"{report.CurrencyCode} {report.TotalAmount:N2}"]);
        Row(["Transactions", report.TotalCount.ToString()]);
        Row(["Average Per Day", $"{report.CurrencyCode} {report.AveragePerDay:N2}"]);
        Row(["Previous Period Total", $"{report.CurrencyCode} {report.PreviousPeriodTotal:N2}"]);
        Row(["Change (%)", $"{report.PeriodChangePercent:N2}%"]);
        sb.Append("</Table></Worksheet>");

        sb.Append("<Worksheet ss:Name=\"Categories\"><Table>");
        Row(["Category", "Transactions", "Amount", "Share (%)"]);
        foreach (var c in report.Categories)
            Row([c.CategoryName, c.Count.ToString(), $"{c.Amount:N2}", $"{c.Percentage:N2}%"]);
        sb.Append("</Table></Worksheet>");

        sb.Append("<Worksheet ss:Name=\"Expenses\"><Table>");
        Row(["Date", "Title", "Category", "Payment Method", "Reference", "Vendor", "Paid To", "Amount", "Status"]);
        foreach (var e in report.Transactions)
            Row([e.ExpenseDate.ToString("yyyy-MM-dd"), e.Title, e.CategoryName ?? "Uncategorized", e.PaymentMethodName ?? "Unspecified", e.PaymentReference ?? "", e.VendorName ?? "", e.PaidTo ?? "", $"{e.Amount:N2}", e.Status.ToString()]);
        sb.Append("</Table></Worksheet>");

        sb.Append("</Workbook>");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static byte[] BuildPdf(ExpenseReportDto report, string generatedBy)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor(Colors.Grey.Darken3));

                page.Header().Column(col =>
                {
                    col.Item().Text($"Expense Tracker — {report.ReportType.ToUpperInvariant()} Report")
                        .FontSize(16).Bold().FontColor(Colors.Green.Darken3);
                    col.Item().Text($"Period: {report.StartDate:yyyy-MM-dd} to {report.EndDate:yyyy-MM-dd}  |  Generated by: {generatedBy}  |  {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC")
                        .FontSize(8).FontColor(Colors.Grey.Darken1);
                    col.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                });

                page.Content().PaddingTop(10).Column(col =>
                {
                    col.Spacing(10);
                    col.Item().Row(row =>
                    {
                        void StatBox(string label, string value)
                        {
                            row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(8).Column(c =>
                            {
                                c.Item().Text(label).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                                c.Item().Text(value).FontSize(11).Bold();
                            });
                        }
                        StatBox("Total Spent", $"{report.CurrencyCode} {report.TotalAmount:N2}");
                        StatBox("Transactions", report.TotalCount.ToString());
                        StatBox("Avg / Day", $"{report.CurrencyCode} {report.AveragePerDay:N2}");
                        StatBox("vs Previous Period", $"{report.PeriodChangePercent:+#0.##;-#0.##;0}%");
                    });

                    if (report.Categories.Count > 0)
                    {
                        col.Item().Text("Category Breakdown").FontSize(11).Bold();
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(c =>
                            {
                                c.RelativeColumn(3);
                                c.RelativeColumn(1);
                                c.RelativeColumn(1.5f);
                                c.RelativeColumn(1);
                            });
                            table.Header(h =>
                            {
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Category").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Count").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Amount").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Share").Bold();
                            });
                            foreach (var cat in report.Categories.Take(20))
                            {
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(4).Text(cat.CategoryName);
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(4).AlignRight().Text(cat.Count.ToString());
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(4).AlignRight().Text($"{report.CurrencyCode} {cat.Amount:N2}");
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(4).AlignRight().Text($"{cat.Percentage:N1}%");
                            }
                        });
                    }

                    if (report.Transactions.Count > 0)
                    {
                        col.Item().Text("Expense Transactions").FontSize(11).Bold();
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(c =>
                            {
                                c.RelativeColumn(1.2f);
                                c.RelativeColumn(2.6f);
                                c.RelativeColumn(1.6f);
                                c.RelativeColumn(1.4f);
                                c.RelativeColumn(1.4f);
                            });
                            table.Header(h =>
                            {
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Date").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Title").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Category").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text("Method").Bold();
                                h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignRight().Text("Amount").Bold();
                            });
                            foreach (var e in report.Transactions.Take(100))
                            {
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(3).Text(e.ExpenseDate.ToString("yyyy-MM-dd"));
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(3).Text(e.Title);
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(3).Text(e.CategoryName ?? "Uncategorized");
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(3).Text(e.PaymentMethodName ?? "Unspecified");
                                table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(3).AlignRight().Text($"{e.Amount:N2}");
                            }
                        });
                    }
                });

                page.Footer().AlignCenter().Text(text =>
                {
                    text.Span("Independent Expense Tracking Module  •  Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        });

        return doc.GeneratePdf();
    }

    private Guid RequireTenantId()
    {
        if (!_currentTenant.TenantId.HasValue || _currentTenant.TenantId.Value == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant context is required.");
        return _currentTenant.TenantId.Value;
    }
}

