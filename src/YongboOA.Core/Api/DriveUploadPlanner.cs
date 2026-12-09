namespace YongboOA.Core.Api;

public sealed record LocalUploadCandidate(
    string DisplayName,
    string RelativePath,
    long SizeBytes,
    string FullPath,
    bool IsFolderUpload);

public interface IPieceworkGroupSource
{
    string? Id { get; }
    string RelativePath { get; }
    string? SessionId { get; }
    string? UploadBatchId { get; }
    string? FolderSelectionId { get; }
}

public sealed record PieceworkUploadGroup<T>(string Key, bool IsFolder, List<T> Items);

/// <summary>
/// 资产网盘上传路径安全校验、无限层级递归扫描、按顶层作品文件夹计件分组算法（精确对齐 useDriveUpload.ts）。
/// </summary>
public static class DriveUploadPlanner
{
    private static readonly HashSet<string> BlockedSegmentNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".", "..", "@eaDir", "#recycle", "__MACOSX", "Thumbs.db", "desktop.ini", ".DS_Store"
    };

    public static string NormalizeRelativePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return value.Replace('\\', '/').TrimStart('/');
    }

    /// <summary>校验上传相对路径是否安全，自动过滤隐藏文件、MacOS/NAS 脏目录、绝对路径和路径穿越。</summary>
    public static bool IsSafeDriveUploadPath(string? relativePath)
    {
        var normalized = NormalizeRelativePath(relativePath);
        if (string.IsNullOrWhiteSpace(normalized)) return false;
        if (normalized.Contains('\0') || normalized.Contains(':')) return false;

        var parts = normalized.Split('/');
        foreach (var rawPart in parts)
        {
            var part = rawPart.Trim();
            if (string.IsNullOrEmpty(part)) return false;
            if (part.StartsWith('.')) return false;
            if (BlockedSegmentNames.Contains(part)) return false;
        }
        return true;
    }

    /// <summary>
    /// 递归枚举本地文件夹下全部可上传文件（不限层级、不截断数量），
    /// 自动保留顶层文件夹名作为相对路径前缀（如 "作品A/细节/01.psd"）以便按作品计件分组。
    /// </summary>
    public static (List<LocalUploadCandidate> Valid, int SkippedCount) EnumerateLocalFolderRecursive(string folderPath)
    {
        var valid = new List<LocalUploadCandidate>();
        var skipped = 0;

        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return (valid, 0);

        var rootDir = new DirectoryInfo(folderPath);
        var rootName = rootDir.Name.Trim();
        var rootFull = Path.GetFullPath(rootDir.FullName);

        var stack = new Stack<DirectoryInfo>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();

            IEnumerable<FileInfo> files;
            try { files = dir.EnumerateFiles(); }
            catch { skipped++; continue; }

            foreach (var fi in files)
            {
                if (fi.Length <= 0)
                {
                    skipped++;
                    continue;
                }

                var subRel = Path.GetRelativePath(rootFull, fi.FullName).Replace('\\', '/');
                var fullRel = NormalizeRelativePath(string.IsNullOrEmpty(rootName) ? subRel : $"{rootName}/{subRel}");
                if (!IsSafeDriveUploadPath(fullRel))
                {
                    skipped++;
                    continue;
                }

                valid.Add(new LocalUploadCandidate(
                    fi.Name,
                    fullRel,
                    fi.Length,
                    fi.FullName,
                    fullRel.Contains('/')));
            }

            IEnumerable<DirectoryInfo> subDirs;
            try { subDirs = dir.EnumerateDirectories(); }
            catch { continue; }

            foreach (var sub in subDirs)
            {
                var name = sub.Name.Trim();
                if (string.IsNullOrEmpty(name) || name.StartsWith('.') || BlockedSegmentNames.Contains(name))
                {
                    skipped++;
                    continue;
                }
                stack.Push(sub);
            }
        }

        valid.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        return (valid, skipped);
    }

    /// <summary>从多个本地文件（或拖拽混合文件/文件夹）构造统一上传候选项。</summary>
    public static (List<LocalUploadCandidate> Valid, int SkippedCount) EnumerateLocalPaths(IEnumerable<string> paths)
    {
        var valid = new List<LocalUploadCandidate>();
        var skipped = 0;

        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (Directory.Exists(raw))
            {
                var (dirValid, dirSkipped) = EnumerateLocalFolderRecursive(raw);
                valid.AddRange(dirValid);
                skipped += dirSkipped;
            }
            else if (File.Exists(raw))
            {
                var fi = new FileInfo(raw);
                var rel = NormalizeRelativePath(fi.Name);
                if (fi.Length <= 0 || !IsSafeDriveUploadPath(rel))
                {
                    skipped++;
                    continue;
                }
                valid.Add(new LocalUploadCandidate(fi.Name, rel, fi.Length, fi.FullName, false));
            }
        }
        return (valid, skipped);
    }

    /// <summary>
    /// 按顶层作品文件夹分组计件：
    /// - 含斜杠路径的文件按 "folder:{selectionId}:{topFolderLower}" 聚合为一个作品（一条 submission item，page_count=1, item_count=1）；
    /// - 独立散文件各自独立为一条 submission item。
    /// </summary>
    public static List<PieceworkUploadGroup<T>> GroupPieceworkItems<T>(IEnumerable<T> items)
        where T : IPieceworkGroupSource
    {
        var groups = new List<PieceworkUploadGroup<T>>();
        var byKey = new Dictionary<string, PieceworkUploadGroup<T>>(StringComparer.Ordinal);
        var idx = 0;

        foreach (var item in items)
        {
            var normalized = NormalizeRelativePath(item.RelativePath);
            var slashIndex = normalized.IndexOf('/');
            var isFolder = slashIndex > 0;
            var selectionId = !string.IsNullOrWhiteSpace(item.FolderSelectionId)
                ? item.FolderSelectionId
                : item.UploadBatchId;

            var key = isFolder
                ? $"folder:{(string.IsNullOrWhiteSpace(selectionId) ? "" : selectionId + ":")}{normalized[..slashIndex].ToLowerInvariant()}"
                : $"file:{(!string.IsNullOrWhiteSpace(item.SessionId) ? item.SessionId : (!string.IsNullOrWhiteSpace(item.Id) ? item.Id : idx.ToString()))}";

            if (!byKey.TryGetValue(key, out var group))
            {
                group = new PieceworkUploadGroup<T>(key, isFolder, []);
                byKey[key] = group;
                groups.Add(group);
            }
            group.Items.Add(item);
            idx++;
        }

        return groups;
    }

    /// <summary>识别后端跨月提交二次确认错误（需提示用户确认 month_rollover_ack=true）。</summary>
    public static bool IsMonthRolloverConfirmationRequired(YongboApiException ex)
    {
        var code = (ex.Info.Code ?? "").Trim();
        var msg = (ex.Info.Message ?? "").Trim();
        return code.Contains("MONTH_ROLLOVER", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("跨月", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("month_rollover", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>当前业务月份（东八区 YYYY-MM）。</summary>
    public static string CurrentBusinessMonth()
    {
        var cst = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        return cst.ToString("yyyy-MM");
    }
}
