using QuestPDF.Infrastructure;

namespace Inventory_Management.Application.Common;

/// <summary>
/// Serializes native QuestPDF document rendering and disables unbounded internal caching
/// so concurrent PDF exports cannot exhaust a 256 MB container.
/// </summary>
public static class PdfMemoryGuard
{
    private static readonly object InitLock = new();
    private static readonly SemaphoreSlim RenderLock = new(1, 1);
    private static bool _initialized;

    public static byte[] Render(Func<byte[]> renderPdf)
    {
        EnsureConfigured();

        RenderLock.Wait();
        try
        {
            return renderPdf();
        }
        finally
        {
            RenderLock.Release();
            // Gently release large native/managed export buffers after each PDF render
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
        }
    }

    private static void EnsureConfigured()
    {
        if (_initialized) return;
        lock (InitLock)
        {
            if (_initialized) return;
            QuestPDF.Settings.License = LicenseType.Community;
            QuestPDF.Settings.EnableCaching = false;
            _initialized = true;
        }
    }
}

