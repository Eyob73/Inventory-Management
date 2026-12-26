using Inventory_Management.Application.Interfaces.Services.Expenses;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Inventory_Management.Infrastructure.Services.Expenses;

public class ExpenseAttachmentStorageService : IExpenseAttachmentStorageService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".pdf"
    };

    private static readonly Dictionary<string, string> ExtensionToMime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
        [".pdf"] = "application/pdf"
    };

    private static readonly object ClientLock = new();
    private static (string Url, string Key, Supabase.Client Client)? _sharedClient;

    private readonly IConfiguration _config;
    private readonly string _localRoot;
    private readonly string _supabaseBucket;

    public ExpenseAttachmentStorageService(IConfiguration config, IHostEnvironment environment)
    {
        _config = config;
        _localRoot = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "App_Data", "expense-receipts"));
        _supabaseBucket = config["Supabase:ExpenseBucket"] ?? config["Supabase:Bucket"] ?? "products";
    }

    private bool HasSupabaseConfig()
    {
        var url = _config["Supabase:Url"] ?? Environment.GetEnvironmentVariable("SUPABASE_URL");
        var key = _config["Supabase:Key"] ?? Environment.GetEnvironmentVariable("SUPABASE_KEY");
        return !string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(key);
    }

    private Supabase.Client GetSupabaseClient()
    {
        var url = _config["Supabase:Url"] ?? Environment.GetEnvironmentVariable("SUPABASE_URL");
        var key = _config["Supabase:Key"] ?? Environment.GetEnvironmentVariable("SUPABASE_KEY");
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Supabase credentials are not configured.");

        lock (ClientLock)
        {
            if (_sharedClient is { } cached
                && string.Equals(cached.Url, url, StringComparison.Ordinal)
                && string.Equals(cached.Key, key, StringComparison.Ordinal))
            {
                return cached.Client;
            }

            var client = new Supabase.Client(url, key, new Supabase.SupabaseOptions { AutoConnectRealtime = false });
            _sharedClient = (url, key, client);
            return client;
        }
    }

    private static string SanitizeSegment(string ownerUserId)
    {
        var chars = ownerUserId.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray();
        var cleaned = new string(chars).Trim('_');
        if (string.IsNullOrWhiteSpace(cleaned))
            throw new UnauthorizedAccessException("Invalid owner user identifier for receipt storage.");
        return cleaned;
    }

    public async Task<StoredExpenseFile> SaveAsync(
        Guid tenantId,
        string ownerUserId,
        IFormFile file,
        int maxSizeMb,
        CancellationToken cancellationToken = default)
    {
        if (file == null || file.Length == 0)
            throw new ArgumentException("Attachment file is empty or missing.");

        var maxBytes = Math.Clamp(maxSizeMb, 1, 50) * 1024L * 1024L;
        if (file.Length > maxBytes)
            throw new ArgumentException($"Attachment exceeds the maximum allowed size of {maxSizeMb} MB.");

        var safeOriginalName = Path.GetFileName(file.FileName ?? "receipt").Trim();
        if (string.IsNullOrWhiteSpace(safeOriginalName)) safeOriginalName = "receipt";
        var ext = Path.GetExtension(safeOriginalName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            throw new ArgumentException("Invalid file format. Allowed formats are: JPG, JPEG, PNG, WEBP, PDF.");

        var canonicalContentType = ExtensionToMime[ext];
        var generatedFileName = $"{Guid.NewGuid():N}{ext}";
        var userSegment = SanitizeSegment(ownerUserId);

        var useSupabase = HasSupabaseConfig() && !string.Equals(_config["Expenses:StorageProvider"], "local", StringComparison.OrdinalIgnoreCase);

        if (useSupabase)
        {
            // Single exact-size buffer avoids MemoryStream growth + ToArray() double allocation
            var bytes = new byte[file.Length];
            await using (var source = file.OpenReadStream())
            {
                await source.ReadExactlyAsync(bytes, cancellationToken);
            }

            if (!MatchesFileSignature(ext, bytes))
                throw new ArgumentException("Attachment content does not match its file extension.");

            var objectKey = $"expenses/{tenantId:N}/{userSegment}/{generatedFileName}";
            var client = GetSupabaseClient();
            await client.Storage.From(_supabaseBucket).Upload(bytes, objectKey, new Supabase.Storage.FileOptions
            {
                ContentType = canonicalContentType
            });

            return new StoredExpenseFile(
                generatedFileName,
                safeOriginalName,
                canonicalContentType,
                bytes.LongLength,
                "supabase",
                objectKey);
        }

        // Secure local private storage outside wwwroot, scoped by BOTH tenantId and ownerUserId.
        // Validate magic bytes from a tiny 12-byte header and stream straight to disk (near-zero RAM).
        var header = new byte[Math.Min(12, file.Length)];
        await using (var headerStream = file.OpenReadStream())
        {
            await headerStream.ReadExactlyAsync(header, cancellationToken);
        }

        if (!MatchesFileSignature(ext, header))
            throw new ArgumentException("Attachment content does not match its file extension.");

        var ownerFolder = Path.GetFullPath(Path.Combine(_localRoot, tenantId.ToString("N"), userSegment));
        var tenantFolder = Path.GetFullPath(Path.Combine(_localRoot, tenantId.ToString("N")));
        if (!ownerFolder.StartsWith(tenantFolder, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Invalid user storage path.");

        Directory.CreateDirectory(ownerFolder);
        var fullPath = Path.GetFullPath(Path.Combine(ownerFolder, generatedFileName));
        if (!fullPath.StartsWith(ownerFolder, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Invalid attachment storage path.");

        await using (var source = file.OpenReadStream())
        await using (var dest = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await source.CopyToAsync(dest, cancellationToken);
        }

        var relativePath = $"{tenantId:N}/{userSegment}/{generatedFileName}";

        return new StoredExpenseFile(
            generatedFileName,
            safeOriginalName,
            canonicalContentType,
            file.Length,
            "local",
            relativePath);
    }

    public async Task<(Stream Content, string ContentType, string DownloadName)?> OpenReadAsync(
        Guid tenantId,
        string ownerUserId,
        string storageProvider,
        string storagePath,
        string originalFileName,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        var safeDownloadName = Path.GetFileName(originalFileName);
        if (string.IsNullOrWhiteSpace(safeDownloadName)) safeDownloadName = "receipt";
        var normalizedPath = storagePath.Replace('\\', '/');
        var userSegment = SanitizeSegment(ownerUserId);

        if (string.Equals(storageProvider, "supabase", StringComparison.OrdinalIgnoreCase))
        {
            var userPrefix = $"expenses/{tenantId:N}/{userSegment}/";
            var legacyTenantPrefix = $"expenses/{tenantId:N}/";
            // Legacy paths have only 3 segments (expenses/{tenant}/{file}) — user-owned DB check already enforced upstream
            var isLegacySingleLevel = normalizedPath.StartsWith(legacyTenantPrefix, StringComparison.OrdinalIgnoreCase)
                && normalizedPath.Split('/').Length == 3;
            if (!normalizedPath.StartsWith(userPrefix, StringComparison.OrdinalIgnoreCase) && !isLegacySingleLevel)
                throw new UnauthorizedAccessException("Attachment does not belong to the active user.");

            var client = GetSupabaseClient();
            var bytes = await client.Storage.From(_supabaseBucket).Download(storagePath, (Supabase.Storage.TransformOptions?)null, null, cancellationToken);
            if (bytes == null || bytes.Length == 0) return null;
            return (new MemoryStream(bytes), contentType, safeDownloadName);
        }

        var localUserPrefix = $"{tenantId:N}/{userSegment}/";
        var localLegacyTenantPrefix = $"{tenantId:N}/";
        var isLocalLegacy = normalizedPath.StartsWith(localLegacyTenantPrefix, StringComparison.OrdinalIgnoreCase)
            && normalizedPath.Split('/').Length == 2;

        if (!normalizedPath.StartsWith(localUserPrefix, StringComparison.OrdinalIgnoreCase) && !isLocalLegacy)
            throw new UnauthorizedAccessException("Attachment does not belong to the active user.");

        var fullPath = Path.GetFullPath(Path.Combine(_localRoot, normalizedPath.Replace('/', Path.DirectorySeparatorChar)));
        var tenantFolder = Path.GetFullPath(Path.Combine(_localRoot, tenantId.ToString("N")));
        if (!fullPath.StartsWith(tenantFolder, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Invalid attachment path.");

        if (!File.Exists(fullPath)) return null;
        var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return (stream, contentType, safeDownloadName);
    }

    public async Task DeleteAsync(
        string storageProvider,
        string storagePath,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.Equals(storageProvider, "supabase", StringComparison.OrdinalIgnoreCase))
            {
                if (!HasSupabaseConfig()) return;
                var client = GetSupabaseClient();
                await client.Storage.From(_supabaseBucket).Remove([storagePath]);
                return;
            }

            var fullPath = Path.GetFullPath(Path.Combine(_localRoot, storagePath.Replace('/', Path.DirectorySeparatorChar)));
            if (fullPath.StartsWith(_localRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
        catch
        {
            // Keep metadata deletion resilient if underlying blob was already removed.
        }
    }

    private static bool MatchesFileSignature(string ext, byte[] bytes)
    {
        if (bytes.Length < 4) return false;
        return ext switch
        {
            ".pdf" => bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46,
            ".png" => bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47,
            ".jpg" or ".jpeg" => bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            ".webp" => bytes.Length >= 12
                && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
                && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50,
            _ => false
        };
    }
}
