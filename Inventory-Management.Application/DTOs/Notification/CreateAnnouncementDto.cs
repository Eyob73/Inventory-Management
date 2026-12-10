namespace Inventory_Management.Application.DTOs.Notification;

public class CreateAnnouncementDto
{
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Type { get; set; } = "info";
    public string? TargetRole { get; set; }
    public Guid? TenantId { get; set; }
    public string? Link { get; set; }
}

