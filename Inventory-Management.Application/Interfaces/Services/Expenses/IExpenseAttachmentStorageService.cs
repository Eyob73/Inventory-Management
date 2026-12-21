using Microsoft.AspNetCore.Http;

namespace Inventory_Management.Application.Interfaces.Services.Expenses;

public sealed record StoredExpenseFile(
    string FileName,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    string StorageProvider,
    string StoragePath);

public interface IExpenseAttachmentStorageService
{
    Task<StoredExpenseFile> SaveAsync(
        Guid tenantId,
        string ownerUserId,
        IFormFile file,
        int maxSizeMb,
        CancellationToken cancellationToken = default);

    Task<(Stream Content, string ContentType, string DownloadName)?> OpenReadAsync(
        Guid tenantId,
        string ownerUserId,
        string storageProvider,
        string storagePath,
        string originalFileName,
        string contentType,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string storageProvider,
        string storagePath,
        CancellationToken cancellationToken = default);
}

