using System.Text;
using Inventory_Management.Api.Middleware;
using Inventory_Management.Application.Interfaces.Repositories;
using Inventory_Management.Application.Interfaces.Services;
using Inventory_Management.Application.Services;
using Inventory_Management.Infrastructure.Services;
using Inventory_Management.Domain.Entities;
using Inventory_Management.Infrastructure.Persistence.Data;
using Inventory_Management.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using Inventory_Management.Api;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

// Cap request buffering and connection overhead for low-memory (256 MB) hosting plans
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 15 * 1024 * 1024; // 15 MB
    options.Limits.MaxConcurrentConnections = 100;
});
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MemoryBufferThreshold = 64 * 1024; // 64 KB — spill larger uploads to temp disk
    options.MultipartBodyLengthLimit = 15 * 1024 * 1024; // 15 MB
});

builder.Services.AddOpenApi();
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    });
builder.Services.AddAuthorization(options =>
{
    Inventory_Management.Api.Authorization.ExpenseAuthorizationPolicies.Register(options);
});
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider, Inventory_Management.Api.Authorization.PermissionPolicyProvider>();
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, Inventory_Management.Api.Authorization.PermissionAuthorizationHandler>();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<IPermissionChangeNotifier, Inventory_Management.Api.Services.SignalRPermissionChangeNotifier>();
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        if (context.HttpContext.Items.TryGetValue("CorrelationId", out var cid) && cid is string correlationId)
        {
            context.ProblemDetails.Extensions["correlationId"] = correlationId;
        }
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;

        var exceptionFeature = context.HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        if (exceptionFeature?.Error is Exception ex)
        {
            var env = context.HttpContext.RequestServices.GetService<IHostEnvironment>();
            context.ProblemDetails.Detail = env?.IsDevelopment() == true
                ? ex.Message
                : "An unexpected server error occurred. Please retry or share the correlationId with support.";
        }
    };
});

var connectionString = ConnectionStringResolver.EnsurePoolBounds(
    ConnectionStringResolver.Resolve(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        builder.Configuration["DATABASE_URL"] ?? Environment.GetEnvironmentVariable("DATABASE_URL")));

builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseNpgsql(connectionString);
    options.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
});

var allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>() ?? ["http://localhost:4200"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngular", policy =>
    {
        policy.WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()

        .SetPreflightMaxAge(TimeSpan.FromMinutes(10));
    });
});

// Multi-Tenant Services
builder.Services.AddScoped<ICurrentTenant, CurrentTenant>();

// Repositories
builder.Services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
builder.Services.AddScoped<ISaleRepository, SaleRepository>();
builder.Services.AddScoped<IPurchaseRepository, PurchaseRepository>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// Application Services & MediatR
builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(CategoryService).Assembly));
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<ISupplierService, SupplierService>();
builder.Services.AddScoped<ISaleService, SaleService>();
builder.Services.AddScoped<ISaleItemService, SaleItemService>();
builder.Services.AddScoped<IPurchaseService, PurchaseService>();
builder.Services.AddScoped<IWebPushService, WebPushService>();

builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.AddScoped<IPurchaseItemService, PurchaseItemService>();
builder.Services.AddScoped<IProductVariantService, ProductVariantService>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<IBottleInventorySyncService, BottleInventorySyncService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<INotificationDispatcher, Inventory_Management.Api.Services.SignalRNotificationDispatcher>();
builder.Services.AddScoped<IEmailService, Inventory_Management.Infrastructure.Services.EmailService>();

builder.Services.AddHttpClient<IChekiVerificationService, ChekiVerificationService>();
builder.Services.AddScoped<IPaymentDestinationService, PaymentDestinationService>();
builder.Services.AddScoped<IPaymentVerificationService, PaymentVerificationService>();

builder.Services.AddSingleton<Inventory_Management.Api.Services.INotificationConnectionTracker, Inventory_Management.Api.Services.NotificationConnectionTracker>();
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
});

// Background Queuing
builder.Services.AddSingleton<IBackgroundTaskQueue, Inventory_Management.Infrastructure.Services.BackgroundTaskQueue>();
builder.Services.AddHostedService<Inventory_Management.Api.Services.BackgroundWorkerService>();

// Independent Expense Tracking & Management Module
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.ICurrentExpenseOwner,
    Inventory_Management.Application.Interfaces.Services.Expenses.CurrentExpenseOwner>();
builder.Services.AddScoped(typeof(Inventory_Management.Application.Interfaces.Repositories.Expenses.IExpenseRepository<>),
    typeof(Inventory_Management.Infrastructure.Persistence.Repositories.Expenses.ExpenseRepository<>));
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Repositories.Expenses.IExpenseUnitOfWork,
    Inventory_Management.Infrastructure.Persistence.Repositories.Expenses.ExpenseUnitOfWork>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpenseAttachmentStorageService,
    Inventory_Management.Infrastructure.Services.Expenses.ExpenseAttachmentStorageService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpenseDefaultSeederService,
    Inventory_Management.Application.Services.Expenses.ExpenseDefaultSeederService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpenseAuditService,
    Inventory_Management.Application.Services.Expenses.ExpenseAuditService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpenseSettingsService,
    Inventory_Management.Application.Services.Expenses.ExpenseSettingsService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpenseCategoryService,
    Inventory_Management.Application.Services.Expenses.ExpenseCategoryService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpensePaymentMethodService,
    Inventory_Management.Application.Services.Expenses.ExpensePaymentMethodService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpenseBudgetService,
    Inventory_Management.Application.Services.Expenses.ExpenseBudgetService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpenseService,
    Inventory_Management.Application.Services.Expenses.ExpenseService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IRecurringExpenseService,
    Inventory_Management.Application.Services.Expenses.RecurringExpenseService>();
builder.Services.AddScoped<Inventory_Management.Application.Interfaces.Services.Expenses.IExpenseReportService,
    Inventory_Management.Application.Services.Expenses.ExpenseReportService>();
builder.Services.AddHostedService<Inventory_Management.Api.Services.RecurringExpenseBackgroundService>();

builder.Services.AddIdentityCore<AppUser>(options =>
{
    // Flexible Password Policy: minimum 6 characters, any letters/numbers/characters allowed
    options.Password.RequiredLength = 6;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireDigit = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredUniqueChars = 1;
    // Brute-Force Lockout Protection
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.AllowedForNewUsers = true;
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme =
    JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!))
    };

    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
            {
                context.Token = accessToken;
            }
            else if (!context.Request.Headers.ContainsKey("Authorization") &&
                     context.Request.Cookies.TryGetValue("ims_auth", out var token))
            {
                context.Token = token;
            }
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = "application/json";

        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            detail = "Too many requests. Please try again later."
        }, cancellationToken: token);
    };

    options.AddFixedWindowLimiter("AuthLimiter", opt =>
    {
        opt.PermitLimit = 5;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueLimit = 0;
    });

    options.AddConcurrencyLimiter("ExportLimiter", opt =>
    {
        // Serialize heavy PDF/Excel/CSV exports so concurrent renders cannot OOM a 256 MB container
        opt.PermitLimit = 1;
        opt.QueueLimit = 4;
        opt.QueueProcessingOrder = System.Threading.RateLimiting.QueueProcessingOrder.OldestFirst;
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    // Avoid loading Bogus and seeding demo rows in production unless explicitly opted in
    var seedDemoData = builder.Configuration.GetValue<bool?>("Database:SeedDemoData")
        ?? builder.Environment.IsDevelopment();
    await DatabaseSeeder.SeedAsync(dbContext, userManager, roleManager, seedDemoData);
}

// Release one-time startup migration/seeding buffers before handling live traffic
System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);

var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
forwardedHeadersOptions.KnownIPNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();

app.UseForwardedHeaders(forwardedHeadersOptions);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseExceptionHandler();

app.UseStatusCodePages();

app.UseMiddleware<RequestLoggingMiddleware>();

app.Use(
    async (context, next) =>
    {
        context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
        context.Response.Headers.Append("X-Frame-Options", "DENY");
        context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");

        var csp =
            context.Request.Path.StartsWithSegments("/scalar")
            || context.Request.Path.StartsWithSegments("/openapi")
                ? "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https://*.supabase.co; connect-src 'self';"
                : "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: https://*.supabase.co; connect-src 'self';";

        context.Response.Headers.Append("Content-Security-Policy", csp);
        await next();
    }
);

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseRateLimiter();

app.UseCors("AllowAngular");

app.UseAuthentication();

app.UseMiddleware<TenantResolverMiddleware>();
app.UseMiddleware<ExpenseOwnerMiddleware>();

app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true || context.Request.Cookies.ContainsKey("ims_auth"))
    {
        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        var tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false,
            Secure = !builder.Environment.IsDevelopment(),
            SameSite = SameSiteMode.None,
        });
    }

    await next(context);
});

app.UseAuthorization();

app.MapControllers();
app.MapHub<Inventory_Management.Api.Hubs.NotificationHub>("/hubs/notifications");

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "Healthy",
    timestamp = DateTime.UtcNow
})).AllowAnonymous();

app.MapGet("/api/error", () =>
{
    throw new Exception("Simulated database failure for ProblemDetails testing");
});

app.Run();
