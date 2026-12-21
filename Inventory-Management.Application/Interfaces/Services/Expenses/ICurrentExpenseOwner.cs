namespace Inventory_Management.Application.Interfaces.Services.Expenses;

public interface ICurrentExpenseOwner
{
    string? UserId { get; }
    void SetOwner(string userId);
}

public class CurrentExpenseOwner : ICurrentExpenseOwner
{
    public string? UserId { get; private set; }

    public void SetOwner(string userId)
    {
        UserId = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
    }
}

