using System.Security.Claims;
using Inventory_Management.Application.Interfaces.Services.Expenses;

namespace Inventory_Management.Api.Middleware;

public class ExpenseOwnerMiddleware
{
    private readonly RequestDelegate _next;

    public ExpenseOwnerMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ICurrentExpenseOwner expenseOwner)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrWhiteSpace(userId))
            {
                expenseOwner.SetOwner(userId);
            }
        }

        await _next(context);
    }
}

