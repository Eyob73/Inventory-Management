namespace Inventory_Management.Application.DTOs.Notification;

public class NotificationDto
{
    public Guid Id { get; set; }
    public Guid NotificationId => Id;
    public Guid? TenantId { get; set; }
    public string? UserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public bool Read { get; set; }
    public bool IsRead => Read;
    public Guid? RelatedEntityId { get; set; }
    public Guid? EntityId => RelatedEntityId;
    public string? RelatedEntityType { get; set; }
    public string? EntityType => RelatedEntityType;
    public string? Link { get; set; }
    public string Icon { get; set; } = "notifications";
    public DateTime Timestamp { get; set; }
    public DateTime CreatedAt => Timestamp;
}
