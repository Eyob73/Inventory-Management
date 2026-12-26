using Inventory_Management.Domain.Enums;

namespace Inventory_Management.Domain.Constants;

public sealed record PermissionDefinition(
    string Code,
    string Name,
    string Description,
    string Category,
    string CategoryKey,
    int CategoryOrder,
    int DisplayOrder,
    string[] DefaultRoles,
    bool IsSystemOnly = false);

public static class AppRoles
{
    public const string SystemAdmin = "SystemAdmin";
    public const string Admin = "Admin";
    public const string Manager = "Manager";
    public const string Sales = "Sales";
    public const string User = "User";

    public static readonly string[] All = [SystemAdmin, Admin, Manager, Sales, User];
    public static readonly string[] TenantRoles = [Admin, Manager, Sales, User];
}

public static class Permissions
{
    public static class Users
    {
        public const string View = "users.view";
        public const string Create = "users.create";
        public const string Edit = "users.edit";
        public const string Deactivate = "users.deactivate";
        public const string Delete = "users.delete";
        public const string AssignRoles = "roles.assign";
        public const string ManagePermissions = "permissions.manage";
    }

    public static class Products
    {
        public const string View = "products.view";
        public const string Create = "products.create";
        public const string Edit = "products.edit";
        public const string Delete = "products.delete";
        public const string ManageImages = "products.images.manage";
        public const string ManageVariants = "products.variants.manage";
        public const string ManagePricing = "products.pricing.manage";
    }

    public static class Categories
    {
        public const string View = "categories.view";
        public const string Create = "categories.create";
        public const string Edit = "categories.edit";
        public const string Delete = "categories.delete";
    }

    public static class Purchases
    {
        public const string View = "purchases.view";
        public const string Create = "purchases.create";
        public const string Edit = "purchases.edit";
        public const string Receive = "purchases.receive";
        public const string Delete = "purchases.delete";
    }

    public static class Sales
    {
        public const string View = "sales.view";
        public const string ViewAll = "sales.view_all";
        public const string Create = "sales.create";
        public const string Cancel = "sales.cancel";
        public const string Return = "sales.return";
        public const string ApplyDiscount = "sales.discount";
    }

    public static class Payments
    {
        public const string Verify = "payments.verify";
        public const string Manage = "payments.manage";
    }

    public static class Inventory
    {
        public const string View = "inventory.view";
        public const string ViewMovements = "inventory.movements.view";
        public const string Adjust = "inventory.adjust";
        public const string AddStock = "inventory.stock.add";
        public const string RemoveStock = "inventory.stock.remove";
    }

    public static class Suppliers
    {
        public const string View = "suppliers.view";
        public const string Create = "suppliers.create";
        public const string Edit = "suppliers.edit";
        public const string Delete = "suppliers.delete";
    }

    public static class Customers
    {
        public const string View = "customers.view";
        public const string Create = "customers.create";
        public const string Edit = "customers.edit";
        public const string Delete = "customers.delete";
    }

    public static class Bottles
    {
        public const string View = "bottles.view";
        public const string ViewReports = "bottles.reports.view";
        public const string AddFull = "bottles.full.add";
        public const string RemoveFull = "bottles.full.remove";
        public const string ManageEmpty = "bottles.empty.manage";
        public const string Adjust = "bottles.adjust";
        public const string ManageDeposits = "bottles.deposits.manage";
    }

    public static class Expenses
    {
        public const string View = ExpensePermissions.View;
        public const string Create = ExpensePermissions.Create;
        public const string Edit = ExpensePermissions.Edit;
        public const string Delete = ExpensePermissions.Delete;
        public const string ManageCategories = ExpensePermissions.ManageCategories;
        public const string ManagePaymentMethods = ExpensePermissions.ManagePaymentMethods;
        public const string ManageRecurring = ExpensePermissions.ManageRecurring;
        public const string ManageBudgets = ExpensePermissions.ManageBudgets;
        public const string ViewReports = ExpensePermissions.ViewReports;
        public const string ExportReports = ExpensePermissions.ExportReports;
        public const string ManageSettings = ExpensePermissions.ManageSettings;
    }

    public static class Reports
    {
        public const string ViewDashboard = "dashboard.view";
        public const string ViewSales = "reports.sales.view";
        public const string ViewPurchases = "reports.purchases.view";
        public const string ViewInventory = "reports.inventory.view";
        public const string ViewProfit = "reports.profit.view";
        public const string Export = "reports.export";
    }

    public static class Settings
    {
        public const string ManageCompany = "settings.company.manage";
        public const string ManageFinancial = "settings.financial.manage";
    }
}

public static class PermissionCatalog
{
    public const string PolicyPrefix = "Permission:";

    /// <summary>
    /// Critical permissions that tenant administrators must not strip from their own Admin role
    /// to prevent accidental permanent lockout from permission management.
    /// </summary>
    public static readonly HashSet<string> ProtectedAdminPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        Permissions.Users.View,
        Permissions.Users.AssignRoles,
        Permissions.Users.ManagePermissions
    };

    private static readonly string[] AdminOnly = [AppRoles.SystemAdmin, AppRoles.Admin];
    private static readonly string[] AdminManager = [AppRoles.SystemAdmin, AppRoles.Admin, AppRoles.Manager];
    private static readonly string[] AdminManagerSales = [AppRoles.SystemAdmin, AppRoles.Admin, AppRoles.Manager, AppRoles.Sales];
    private static readonly string[] AllTenantRoles = [AppRoles.SystemAdmin, AppRoles.Admin, AppRoles.Manager, AppRoles.Sales, AppRoles.User];

    public static readonly IReadOnlyList<PermissionDefinition> All =
    [
        // A. User Management
        new(Permissions.Users.View, "View users", "View registered users and user details.", "User Management", "users", 1, 1, AdminManager),
        new(Permissions.Users.Create, "Create users", "Register new user accounts within the organization.", "User Management", "users", 1, 2, AdminOnly),
        new(Permissions.Users.Edit, "Edit users", "Update user profile details and contact information.", "User Management", "users", 1, 3, AdminOnly),
        new(Permissions.Users.Deactivate, "Deactivate users", "Lock or unlock user accounts to control access.", "User Management", "users", 1, 4, AdminOnly),
        new(Permissions.Users.Delete, "Delete users", "Permanently remove user accounts.", "User Management", "users", 1, 5, AdminOnly),
        new(Permissions.Users.AssignRoles, "Assign roles", "Change the role assigned to a user account.", "User Management", "users", 1, 6, AdminOnly),
        new(Permissions.Users.ManagePermissions, "Manage permissions", "Grant, revoke, and audit role and user permissions.", "User Management", "users", 1, 7, AdminOnly),

        // B. Product Management
        new(Permissions.Products.View, "View products", "Browse products, barcodes, stock levels, and details.", "Product Management", "products", 2, 1, AllTenantRoles),
        new(Permissions.Products.Create, "Add products", "Create new products in the catalog.", "Product Management", "products", 2, 2, AdminManager),
        new(Permissions.Products.Edit, "Edit products", "Update existing product information.", "Product Management", "products", 2, 3, AdminManager),
        new(Permissions.Products.Delete, "Delete products", "Delete products from the catalog.", "Product Management", "products", 2, 4, AdminOnly),
        new(Permissions.Products.ManageImages, "Manage product images", "Upload, replace, or remove product and variant images.", "Product Management", "products", 2, 5, AdminManager),
        new(Permissions.Products.ManageVariants, "Manage product variants", "Create, edit, activate, or remove product variants.", "Product Management", "products", 2, 6, AdminManager),
        new(Permissions.Products.ManagePricing, "Manage product costs and prices", "View product costs/margins and update product costs and selling prices.", "Product Management", "products", 2, 7, AdminManager),

        // C. Category Management
        new(Permissions.Categories.View, "View categories", "View product categories and category details.", "Category Management", "categories", 3, 1, AllTenantRoles),
        new(Permissions.Categories.Create, "Add categories", "Create new product categories.", "Category Management", "categories", 3, 2, AdminOnly),
        new(Permissions.Categories.Edit, "Edit categories", "Modify existing product categories.", "Category Management", "categories", 3, 3, AdminManager),
        new(Permissions.Categories.Delete, "Delete categories", "Remove unused product categories.", "Category Management", "categories", 3, 4, AdminOnly),

        // D. Purchase Management
        new(Permissions.Purchases.View, "View purchases", "View purchase orders and purchase line items.", "Purchase Management", "purchases", 4, 1, AdminManager),
        new(Permissions.Purchases.Create, "Create purchases", "Create new draft purchase orders.", "Purchase Management", "purchases", 4, 2, AdminManager),
        new(Permissions.Purchases.Edit, "Edit purchases", "Update draft purchases, process returns, or cancel purchases.", "Purchase Management", "purchases", 4, 3, AdminManager),
        new(Permissions.Purchases.Receive, "Receive purchased stock", "Complete draft purchases and receive stock into inventory.", "Purchase Management", "purchases", 4, 4, AdminManager),
        new(Permissions.Purchases.Delete, "Delete purchases", "Delete draft purchase orders.", "Purchase Management", "purchases", 4, 5, AdminOnly),

        // E. Sales Management
        new(Permissions.Sales.View, "View sales", "View sales history and receipt details.", "Sales Management", "sales", 5, 1, AdminManagerSales),
        new(Permissions.Sales.ViewAll, "View all sales", "View sales created by all users instead of only own sales.", "Sales Management", "sales", 5, 2, AdminManager),
        new(Permissions.Sales.Create, "Create sales", "Complete sales transactions via the POS terminal.", "Sales Management", "sales", 5, 3, AdminManagerSales),
        new(Permissions.Sales.Cancel, "Cancel sales", "Cancel completed sales and restore stock.", "Sales Management", "sales", 5, 4, AdminManager),
        new(Permissions.Sales.Return, "Process returns", "Process partial or full customer sales returns.", "Sales Management", "sales", 5, 5, AdminManager),
        new(Permissions.Sales.ApplyDiscount, "Apply discounts", "Apply item-level or order-level discounts during checkout.", "Sales Management", "sales", 5, 6, AdminManagerSales),
        new(Permissions.Payments.Verify, "Verify payments", "Verify customer mobile/bank payments and view verification logs.", "Sales Management", "sales", 5, 7, AdminManagerSales),
        new(Permissions.Payments.Manage, "Manage payment destinations & reviews", "Manage receiving payment accounts and manually approve or reject verifications.", "Sales Management", "sales", 5, 8, AdminManager),

        // F. Inventory Management
        new(Permissions.Inventory.View, "View inventory", "View product stock summaries and cost batches.", "Inventory Management", "inventory", 6, 1, AdminManager),
        new(Permissions.Inventory.ViewMovements, "View stock movements", "View inventory transaction history and movements.", "Inventory Management", "inventory", 6, 2, AdminManager),
        new(Permissions.Inventory.Adjust, "Adjust stock", "Create positive or negative stock quantity adjustments.", "Inventory Management", "inventory", 6, 3, AdminManager),
        new(Permissions.Inventory.AddStock, "Add stock", "Increase stock quantities via positive adjustments.", "Inventory Management", "inventory", 6, 4, AdminManager),
        new(Permissions.Inventory.RemoveStock, "Remove stock", "Decrease stock quantities via negative adjustments.", "Inventory Management", "inventory", 6, 5, AdminManager),

        // G. Supplier Management
        new(Permissions.Suppliers.View, "View suppliers", "View suppliers and supplier details.", "Supplier Management", "suppliers", 7, 1, AdminManagerSales),
        new(Permissions.Suppliers.Create, "Add suppliers", "Create new supplier records.", "Supplier Management", "suppliers", 7, 2, AdminManager),
        new(Permissions.Suppliers.Edit, "Edit suppliers", "Update existing supplier information.", "Supplier Management", "suppliers", 7, 3, AdminManager),
        new(Permissions.Suppliers.Delete, "Delete suppliers", "Delete supplier records.", "Supplier Management", "suppliers", 7, 4, AdminOnly),

        // H. Customer Management
        new(Permissions.Customers.View, "View customers", "View customers and customer purchase history.", "Customer Management", "customers", 8, 1, AdminManagerSales),
        new(Permissions.Customers.Create, "Add customers", "Create new customer records.", "Customer Management", "customers", 8, 2, AdminManagerSales),
        new(Permissions.Customers.Edit, "Edit customers", "Update existing customer information.", "Customer Management", "customers", 8, 3, AdminManager),
        new(Permissions.Customers.Delete, "Delete customers", "Delete customer records.", "Customer Management", "customers", 8, 4, AdminOnly),

        // I. Bottle Management
        new(Permissions.Bottles.View, "View bottle inventory", "View bottle inventory, bottle types, and bottle transaction history.", "Bottle Management", "bottles", 9, 1, AdminManagerSales),
        new(Permissions.Bottles.ViewReports, "View bottle reports", "View bottle management dashboard and analytics reports.", "Bottle Management", "bottles", 9, 2, AdminManager),
        new(Permissions.Bottles.AddFull, "Add full bottles", "Record additions to full bottle inventory.", "Bottle Management", "bottles", 9, 3, AdminManager),
        new(Permissions.Bottles.RemoveFull, "Remove full bottles", "Decrease full bottle quantities.", "Bottle Management", "bottles", 9, 4, AdminManager),
        new(Permissions.Bottles.ManageEmpty, "Manage empty bottles", "View customer bottle balances and record empty bottle returns.", "Bottle Management", "bottles", 9, 5, AdminManagerSales),
        new(Permissions.Bottles.Adjust, "Adjust bottle stock", "Adjust bottle stock levels and opening balances.", "Bottle Management", "bottles", 9, 6, AdminManager),
        new(Permissions.Bottles.ManageDeposits, "Manage bottle deposits", "Create, edit, or delete bottle types and deposit amounts.", "Bottle Management", "bottles", 9, 7, AdminManager),

        // J. Expense Management (reuses existing ExpensePermissions codes)
        new(Permissions.Expenses.View, "View expenses", "View own expense dashboard, expenses, categories, and payment methods.", "Expense Management", "expenses", 10, 1, AllTenantRoles),
        new(Permissions.Expenses.Create, "Add expenses", "Create new personal expense records and upload attachments.", "Expense Management", "expenses", 10, 2, AllTenantRoles),
        new(Permissions.Expenses.Edit, "Edit expenses", "Edit personal expenses and mark expenses as paid.", "Expense Management", "expenses", 10, 3, AllTenantRoles),
        new(Permissions.Expenses.Delete, "Delete expenses", "Delete personal expense records.", "Expense Management", "expenses", 10, 4, AllTenantRoles),
        new(Permissions.Expenses.ManageCategories, "Manage expense categories", "Create, edit, toggle, or delete personal expense categories.", "Expense Management", "expenses", 10, 5, AllTenantRoles),
        new(Permissions.Expenses.ManagePaymentMethods, "Manage expense payment methods", "Create, edit, toggle, or delete personal expense payment methods.", "Expense Management", "expenses", 10, 6, AllTenantRoles),
        new(Permissions.Expenses.ManageRecurring, "Manage recurring expenses", "Create and manage recurring expense schedules.", "Expense Management", "expenses", 10, 7, AllTenantRoles),
        new(Permissions.Expenses.ManageBudgets, "Manage expense budgets", "Create and track personal expense budgets.", "Expense Management", "expenses", 10, 8, AllTenantRoles),
        new(Permissions.Expenses.ViewReports, "View expense reports", "View personal expense reports and audit history.", "Expense Management", "expenses", 10, 9, AllTenantRoles),
        new(Permissions.Expenses.ExportReports, "Export expense reports", "Export personal expense reports.", "Expense Management", "expenses", 10, 10, AllTenantRoles),
        new(Permissions.Expenses.ManageSettings, "Manage expense settings", "Update personal expense module settings.", "Expense Management", "expenses", 10, 11, AllTenantRoles),

        // K. Reports and Analytics
        new(Permissions.Reports.ViewDashboard, "View dashboard", "Access the main overview dashboard and summary metrics.", "Reports and Analytics", "reports", 11, 1, AdminManagerSales),
        new(Permissions.Reports.ViewSales, "View sales reports", "View sales, product performance, and customer reports.", "Reports and Analytics", "reports", 11, 2, AdminManagerSales),
        new(Permissions.Reports.ViewPurchases, "View purchase reports", "View purchase and supplier reports.", "Reports and Analytics", "reports", 11, 3, AdminManager),
        new(Permissions.Reports.ViewInventory, "View inventory reports", "View inventory valuation and low-stock reports.", "Reports and Analytics", "reports", 11, 4, AdminManager),
        new(Permissions.Reports.ViewProfit, "View profit and loss reports", "View profit, margin, and COGS reports.", "Reports and Analytics", "reports", 11, 5, AdminManager),
        new(Permissions.Reports.Export, "Export reports", "Export reports to PDF, Excel, or CSV.", "Reports and Analytics", "reports", 11, 6, AdminManager),

        // L. System Settings
        new(Permissions.Settings.ManageCompany, "Manage company settings", "Update company profile, low stock threshold, and store settings.", "System Settings", "settings", 12, 1, AdminManager),
        new(Permissions.Settings.ManageFinancial, "Manage financial settings", "Enable or disable financial integrations such as POS payment verification.", "System Settings", "settings", 12, 2, AdminManager),
    ];

    public static readonly IReadOnlyDictionary<string, PermissionDefinition> ByCode =
        All.ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<string> AllCodes =
        All.Select(p => p.Code).ToList();

    public static bool IsValid(string code) =>
        !string.IsNullOrWhiteSpace(code) && ByCode.ContainsKey(code.Trim());

    public static string PolicyFor(string permissionCode) => $"{PolicyPrefix}{permissionCode}";
}

