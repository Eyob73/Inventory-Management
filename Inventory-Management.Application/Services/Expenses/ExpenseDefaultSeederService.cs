using Inventory_Management.Application.Interfaces.Repositories.Expenses;
using Inventory_Management.Application.Interfaces.Services.Expenses;
using Inventory_Management.Domain.Entities.Expenses;
using Microsoft.EntityFrameworkCore;

namespace Inventory_Management.Application.Services.Expenses;

public class ExpenseDefaultSeederService : IExpenseDefaultSeederService
{
    private static readonly (string Name, string Description, string Icon, string Color, int Sort)[] DefaultCategories =
    [
        ("Rent", "Office, shop, or warehouse lease payments", "home", "#4f46e5", 1),
        ("Electricity", "Electric utility bills and power fees", "bolt", "#d97706", 2),
        ("Water", "Water supply and sewage utility bills", "water_drop", "#0284c7", 3),
        ("Food", "Staff meals, refreshments, and catering", "restaurant", "#ea580c", 4),
        ("Internet", "Broadband, fiber, and data plans", "wifi", "#2563eb", 5),
        ("Salaries", "Employee wages, stipends, and payroll", "badge", "#059669", 6),
        ("Transportation", "Taxi, bus, delivery, and local travel fares", "directions_car", "#7c3aed", 7),
        ("Fuel", "Vehicle and generator fuel costs", "local_gas_station", "#dc2626", 8),
        ("Office Supplies", "Stationery, printing paper, and consumables", "edit_note", "#0d9488", 9),
        ("Maintenance and Repairs", "Facility, vehicle, and equipment repairs", "build", "#ca8a04", 10),
        ("Marketing and Advertising", "Promotions, signage, and ad spend", "campaign", "#db2777", 11),
        ("Communication", "Phone airtime, SMS, and courier fees", "call", "#0891b2", 12),
        ("Utilities", "General municipal and shared utilities", "electrical_services", "#65a30d", 13),
        ("Taxes and Government Fees", "Licenses, permits, and statutory levies", "account_balance", "#b91c1c", 14),
        ("Equipment", "Tools, electronics, and operational hardware", "devices", "#4338ca", 15),
        ("Cleaning", "Sanitation supplies and janitorial services", "cleaning_services", "#14b8a6", 16),
        ("Security", "Guard services, locks, and CCTV upkeep", "security", "#475569", 17),
        ("Miscellaneous", "Other operational expenses not listed above", "category", "#64748b", 18)
    ];

    private static readonly (string Name, string Code, string Description, string Icon, bool RequiresRef, int Sort)[] DefaultPaymentMethods =
    [
        ("Cash", "cash", "Physical cash disbursement", "payments", false, 1),
        ("Bank Transfer", "bank_transfer", "Bank wire or account-to-account transfer", "account_balance", true, 2),
        ("Mobile Money", "mobile_money", "General mobile wallet transfer", "smartphone", true, 3),
        ("Telebirr", "telebirr", "Ethio Telecom Telebirr mobile payment", "phone_android", true, 4),
        ("CBE Birr", "cbe_birr", "Commercial Bank of Ethiopia mobile wallet", "account_balance_wallet", true, 5),
        ("Card", "card", "Debit or credit card transaction", "credit_card", true, 6),
        ("Cheque", "cheque", "Bank cheque payment", "receipt_long", true, 7),
        ("Other", "other", "Alternative payment arrangement", "more_horiz", false, 8)
    ];

    private readonly IExpenseRepository<ExpenseCategory> _categoryRepo;
    private readonly IExpenseRepository<ExpensePaymentMethod> _paymentMethodRepo;
    private readonly IExpenseRepository<ExpenseSettings> _settingsRepo;
    private readonly IExpenseUnitOfWork _unitOfWork;

    public ExpenseDefaultSeederService(
        IExpenseRepository<ExpenseCategory> categoryRepo,
        IExpenseRepository<ExpensePaymentMethod> paymentMethodRepo,
        IExpenseRepository<ExpenseSettings> settingsRepo,
        IExpenseUnitOfWork unitOfWork)
    {
        _categoryRepo = categoryRepo;
        _paymentMethodRepo = paymentMethodRepo;
        _settingsRepo = settingsRepo;
        _unitOfWork = unitOfWork;
    }

    public async Task EnsureTenantDefaultsAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty) return;

        var hasChanges = false;
        var now = DateTime.UtcNow;

        var anyCategory = await _categoryRepo.Query()
            .IgnoreQueryFilters()
            .AnyAsync(c => c.TenantId == tenantId, cancellationToken);

        if (!anyCategory)
        {
            var categories = DefaultCategories.Select(c => new ExpenseCategory
            {
                TenantId = tenantId,
                Name = c.Name,
                NormalizedName = c.Name.Trim().ToLowerInvariant(),
                Description = c.Description,
                Icon = c.Icon,
                Color = c.Color,
                IsActive = true,
                IsSystemDefault = true,
                SortOrder = c.Sort,
                CreatedAt = now
            });
            await _categoryRepo.AddRangeAsync(categories, cancellationToken);
            hasChanges = true;
        }

        var anyMethod = await _paymentMethodRepo.Query()
            .IgnoreQueryFilters()
            .AnyAsync(m => m.TenantId == tenantId, cancellationToken);

        if (!anyMethod)
        {
            var methods = DefaultPaymentMethods.Select(m => new ExpensePaymentMethod
            {
                TenantId = tenantId,
                Name = m.Name,
                NormalizedName = m.Name.Trim().ToLowerInvariant(),
                Code = m.Code,
                Description = m.Description,
                Icon = m.Icon,
                RequiresReference = m.RequiresRef,
                IsActive = true,
                IsSystemDefault = true,
                SortOrder = m.Sort,
                CreatedAt = now
            });
            await _paymentMethodRepo.AddRangeAsync(methods, cancellationToken);
            hasChanges = true;
        }

        var anySettings = await _settingsRepo.Query()
            .IgnoreQueryFilters()
            .AnyAsync(s => s.TenantId == tenantId, cancellationToken);

        if (!anySettings)
        {
            await _settingsRepo.AddAsync(new ExpenseSettings
            {
                TenantId = tenantId,
                CurrencyCode = "ETB",
                DefaultWarningThresholdPercent = 75m,
                DefaultCriticalThresholdPercent = 90m,
                AutoGenerateRecurringEnabled = true,
                DefaultRecurringCatchUpMissed = false,
                RequireCategory = false,
                RequirePaymentMethod = false,
                MaxAttachmentSizeMb = 10,
                FiscalYearStartMonth = 1,
                UpdatedAt = now
            }, cancellationToken);
            hasChanges = true;
        }

        if (hasChanges)
        {
            try
            {
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Safe against concurrent first-request seeding races across tabs/devices.
            }
        }
    }
}

