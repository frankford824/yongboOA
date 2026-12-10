using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace YongboOA.App.Platform;

/// <summary>
/// 客户端统一本地多级缓存（内存 LRU + 本机 SSD 磁盘持久化）与 WinRT 原生 PDF 首页缩略图渲染器。
/// - 缩略图：内存硬上限 48 MB（240 条 LRU），磁盘上限 400 MB；
/// - 大预览文件（高清图 / PDF / 任务稿件）：按稳定业务 ID 落盘，磁盘上限 512 MB，二次查看 0 网络/OSS 流量。
/// </summary>
public static class LocalMediaCache
{
    public static readonly string CacheRootDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "YongboOA", "Cache");

    private static readonly string ThumbsDir = Path.Combine(CacheRootDir, "Thumbs");
    private static readonly string PreviewDir = Path.Combine(CacheRootDir, "Preview");

    private sealed class CacheEntry
    {
        public required string Key { get; init; }
        public byte[]? Bytes { get; set; }
        public long Size => Bytes?.Length ?? 0;
    }

    private static readonly object MemLock = new();
    private static readonly Dictionary<string, LinkedListNode<CacheEntry>> MemMap = new(StringComparer.Ordinal);
    private static readonly LinkedList<CacheEntry> MemLru = new();
    private static long _memTotalBytes;

    private const int MaxMemoryThumbEntries = 240;
    private const long MaxMemoryThumbBytes = 48L * 1024 * 1024;       // 缩略图内存硬上限 48 MB
    private const long MaxSingleMemoryThumbBytes = 2L * 1024 * 1024;  // 单张超过 2 MB 仅落盘不常驻内存
    private const long MaxDiskThumbBytes = 400L * 1024 * 1024;        // 缩略图磁盘上限 400 MB
    private const long MaxDiskPreviewBytes = 512L * 1024 * 1024;      // 大预览文件磁盘上限 512 MB
    private static int _pruneCounter;

    static LocalMediaCache()
    {
        try
        {
            Directory.CreateDirectory(ThumbsDir);
            Directory.CreateDirectory(PreviewDir);
        }
        catch { }
    }

    // =========================================================================
    // 1. 缩略图二级缓存（内存 LRU + SSD 磁盘）
    // =========================================================================

    /// <summary>纯内存 O(1) 查询（适合 UI 线程同步渲染，不触碰磁盘 I/O）。</summary>
    public static bool TryGetMemoryThumb(string cacheKey, out byte[]? bytes)
    {
        lock (MemLock)
        {
            if (MemMap.TryGetValue(cacheKey, out var node))
            {
                MemLru.Remove(node);
                MemLru.AddFirst(node);
                bytes = node.Value.Bytes;
                return true;
            }
        }
        bytes = null;
        return false;
    }

    /// <summary>内存 + 磁盘二级查询（用于后台线程池，命中 SSD 磁盘零网络请求）。</summary>
    public static bool TryGetThumb(string cacheKey, out byte[]? bytes)
    {
        if (TryGetMemoryThumb(cacheKey, out bytes))
            return true;

        var path = GetThumbFilePath(cacheKey);
        if (File.Exists(path))
        {
            try
            {
                var data = File.ReadAllBytes(path);
                if (data.Length > 0)
                {
                    if (data.Length <= MaxSingleMemoryThumbBytes)
                        PutMemoryThumb(cacheKey, data);
                    TouchQuiet(path);
                    bytes = data;
                    return true;
                }
            }
            catch { }
        }

        bytes = null;
        return false;
    }

    public static void PutThumb(string cacheKey, byte[]? bytes)
    {
        if (bytes == null || bytes.Length <= MaxSingleMemoryThumbBytes)
            PutMemoryThumb(cacheKey, bytes);

        if (bytes == null || bytes.Length == 0) return;

        var path = GetThumbFilePath(cacheKey);
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(ThumbsDir);
                var tmp = path + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, path, overwrite: true);
                if (Interlocked.Increment(ref _pruneCounter) % 60 == 0)
                    PruneDiskCacheIfNeeded(ThumbsDir, MaxDiskThumbBytes);
            }
            catch { }
        });
    }

    // =========================================================================
    // 2. 大预览文件（高清图 / PDF / 任务稿件）SSD 持久化缓存（按稳定业务 Key 命中）
    // =========================================================================

    public static bool TryGetPreviewFilePath(string? cacheKey, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(cacheKey)) return false;
        try
        {
            if (!Directory.Exists(PreviewDir)) return false;
            var hash = HashShort(cacheKey);
            var match = Directory.EnumerateFiles(PreviewDir, $"*_{hash}.*").FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(match) && File.Exists(match) && new FileInfo(match).Length > 0)
            {
                TouchQuiet(match);
                path = match;
                return true;
            }
        }
        catch { }
        return false;
    }

    public static bool TryReadPreviewFile(string? cacheKey, out byte[] bytes)
    {
        bytes = [];
        if (!TryGetPreviewFilePath(cacheKey, out var path)) return false;
        try
        {
            var data = File.ReadAllBytes(path);
            if (data.Length > 0)
            {
                bytes = data;
                return true;
            }
        }
        catch { }
        return false;
    }

    public static async Task<string> SavePreviewTempFileAsync(string cacheKey, string fileName, byte[] data, CancellationToken ct = default)
    {
        Directory.CreateDirectory(PreviewDir);
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(ext) || ext.Length > 10) ext = ".bin";
        var safeBase = SanitizeName(Path.GetFileNameWithoutExtension(fileName));
        if (safeBase.Length > 40) safeBase = safeBase[..40];
        var hash = HashShort(cacheKey);
        var path = Path.Combine(PreviewDir, $"{safeBase}_{hash}{ext}");
        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, data, ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
        _ = Task.Run(() => PruneDiskCacheIfNeeded(PreviewDir, MaxDiskPreviewBytes));
        return path;
    }

    // =========================================================================
    // 3. 统计与一键清理
    // =========================================================================

    public static (long ThumbBytes, int ThumbCount, long PreviewBytes, int PreviewCount) GetCacheSummary()
    {
        var (tb, tc) = MeasureDir(ThumbsDir);
        var (pb, pc) = MeasureDir(PreviewDir);
        return (tb, tc, pb, pc);
    }

    public static long ClearAllCache()
    {
        lock (MemLock)
        {
            MemMap.Clear();
            MemLru.Clear();
            _memTotalBytes = 0;
        }

        long freed = 0;
        freed += ClearDirFiles(ThumbsDir);
        freed += ClearDirFiles(PreviewDir);
        return freed;
    }

    // =========================================================================
    // 4. WinRT 原生 PDF 首页缩略图与系统打开
    // =========================================================================

    /// <summary>将 PDF 字节流的第一页通过 Windows 原生 PdfDocument 渲染成高清 PNG 缩略图。</summary>
    public static async Task<byte[]?> TryRenderPdfFirstPagePngAsync(byte[] pdfBytes, uint targetWidth = 360)
    {
        if (!LooksLikePdf(pdfBytes)) return null;
        try
        {
            using var ras = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(pdfBytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            ras.Seek(0);

            var doc = await PdfDocument.LoadFromStreamAsync(ras);
            if (doc.PageCount == 0) return null;

            using var page = doc.GetPage(0);
            var size = page.Size;
            var opts = new PdfPageRenderOptions
            {
                DestinationWidth = targetWidth,
                DestinationHeight = size.Width > 0
                    ? Math.Max(1u, (uint)Math.Round(targetWidth * (size.Height / size.Width)))
                    : targetWidth
            };

            using var outStream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(outStream, opts);
            outStream.Seek(0);

            var outLen = (uint)outStream.Size;
            if (outLen == 0) return null;
            var buffer = new byte[outLen];
            using var reader = new DataReader(outStream.GetInputStreamAt(0));
            await reader.LoadAsync(outLen);
            reader.ReadBytes(buffer);
            return buffer;
        }
        catch
        {
            return null;
        }
    }

    public static bool LooksLikePdf(byte[]? data)
        => data is { Length: >= 4 } && data[0] == 0x25 && data[1] == 0x50 && data[2] == 0x44 && data[3] == 0x46; // %PDF

    public static void OpenWithSystemApp(string localPath)
    {
        if (string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath)) return;
        try
        {
            Process.Start(new ProcessStartInfo(localPath) { UseShellExecute = true });
        }
        catch { }
    }

    private static void PutMemoryThumb(string key, byte[]? bytes)
    {
        lock (MemLock)
        {
            if (MemMap.TryGetValue(key, out var existing))
            {
                _memTotalBytes -= existing.Value.Size;
                existing.Value.Bytes = bytes;
                _memTotalBytes += existing.Value.Size;
                MemLru.Remove(existing);
                MemLru.AddFirst(existing);
            }
            else
            {
                var entry = new CacheEntry { Key = key, Bytes = bytes };
                var node = new LinkedListNode<CacheEntry>(entry);
                MemLru.AddFirst(node);
                MemMap[key] = node;
                _memTotalBytes += entry.Size;
            }

            while ((MemMap.Count > MaxMemoryThumbEntries || _memTotalBytes > MaxMemoryThumbBytes) && MemLru.Last is { } tail)
            {
                MemLru.RemoveLast();
                MemMap.Remove(tail.Value.Key);
                _memTotalBytes -= tail.Value.Size;
            }
        }
    }

    private static string GetThumbFilePath(string cacheKey)
        => Path.Combine(ThumbsDir, $"{HashShort(cacheKey)}.thumb");

    private static string HashShort(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash)[..20].ToLowerInvariant();
    }

    private static string SanitizeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var ch in name)
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        return sb.Length == 0 ? "file" : sb.ToString();
    }

    private static void TouchQuiet(string path)
    {
        try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch { }
    }

    private static (long Bytes, int Count) MeasureDir(string dir)
    {
        if (!Directory.Exists(dir)) return (0, 0);
        long bytes = 0;
        int count = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles())
            {
                if (f.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                bytes += f.Length;
                count++;
            }
        }
        catch { }
        return (bytes, count);
    }

    private static long ClearDirFiles(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        long freed = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles())
            {
                try
                {
                    var len = f.Length;
                    f.Delete();
                    freed += len;
                }
                catch { }
            }
        }
        catch { }
        return freed;
    }

    private static void PruneDiskCacheIfNeeded(string dir, long maxBytes)
    {
        try
        {
            var files = new DirectoryInfo(dir).GetFiles()
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            long total = 0;
            foreach (var f in files)
            {
                total += f.Length;
                if (total > maxBytes)
                {
                    try { f.Delete(); } catch { }
                }
            }
        }
        catch { }
    }
}
