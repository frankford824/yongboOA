using System.Text.Json;

namespace YongboOA.Core.Services;

public sealed class StickerItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class StickerPack
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<StickerItem> Stickers { get; set; } = [];
}

/// <summary>本地表情包与最近使用表情持久化存储（支持创建/重命名/删除表情包及批量导入本地图片）。</summary>
public sealed class StickerPackStore
{
    private sealed class Manifest
    {
        public List<string> RecentEmojis { get; set; } = [];
        public List<StickerPack> Packs { get; set; } = [];
    }

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"
    };

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _rootDir;
    private readonly string _manifestPath;
    private readonly object _gate = new();
    private Manifest _manifest;

    public StickerPackStore(string? rootDirectory = null)
    {
        _rootDir = rootDirectory ?? Path.Combine(AppPaths.DataDirectory, "stickers");
        _manifestPath = Path.Combine(_rootDir, "manifest.json");
        Directory.CreateDirectory(_rootDir);
        _manifest = Load();
        if (_manifest.Packs.Count == 0)
        {
            _manifest.Packs.Add(new StickerPack { Id = "default", Name = "我的收藏" });
            Save();
        }
    }

    public IReadOnlyList<string> RecentEmojis
    {
        get { lock (_gate) return [.. _manifest.RecentEmojis]; }
    }

    public IReadOnlyList<StickerPack> Packs
    {
        get
        {
            lock (_gate)
            {
                return _manifest.Packs.Select(p => new StickerPack
                {
                    Id = p.Id,
                    Name = p.Name,
                    Stickers = [.. p.Stickers]
                }).ToList();
            }
        }
    }

    public string GetStickerFilePath(StickerItem item) => Path.Combine(_rootDir, item.FileName);

    public void RecordEmoji(string emoji)
    {
        if (string.IsNullOrWhiteSpace(emoji)) return;
        lock (_gate)
        {
            _manifest.RecentEmojis.RemoveAll(x => x == emoji);
            _manifest.RecentEmojis.Insert(0, emoji);
            if (_manifest.RecentEmojis.Count > 24)
                _manifest.RecentEmojis.RemoveRange(24, _manifest.RecentEmojis.Count - 24);
            Save();
        }
    }

    public StickerPack CreatePack(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) throw new ArgumentException("请输入表情包名称。");
        lock (_gate)
        {
            var pack = new StickerPack { Id = Guid.NewGuid().ToString("N")[..12], Name = trimmed };
            _manifest.Packs.Add(pack);
            Save();
            return pack;
        }
    }

    public void RenamePack(string packId, string newName)
    {
        var trimmed = newName.Trim();
        if (trimmed.Length == 0) throw new ArgumentException("请输入新的表情包名称。");
        lock (_gate)
        {
            var pack = _manifest.Packs.FirstOrDefault(p => p.Id == packId);
            if (pack == null) return;
            pack.Name = trimmed;
            Save();
        }
    }

    public void DeletePack(string packId)
    {
        lock (_gate)
        {
            var pack = _manifest.Packs.FirstOrDefault(p => p.Id == packId);
            if (pack == null) return;
            foreach (var sticker in pack.Stickers)
            {
                try
                {
                    var path = GetStickerFilePath(sticker);
                    if (File.Exists(path)) File.Delete(path);
                }
                catch { }
            }
            _manifest.Packs.Remove(pack);
            if (_manifest.Packs.Count == 0)
                _manifest.Packs.Add(new StickerPack { Id = "default", Name = "我的收藏" });
            Save();
        }
    }

    public List<StickerItem> ImportStickers(string packId, IEnumerable<string> sourceFilePaths)
    {
        var added = new List<StickerItem>();
        lock (_gate)
        {
            var pack = _manifest.Packs.FirstOrDefault(p => p.Id == packId)
                ?? _manifest.Packs.First();

            foreach (var src in sourceFilePaths)
            {
                if (string.IsNullOrWhiteSpace(src) || !File.Exists(src)) continue;
                var ext = Path.GetExtension(src);
                if (!SupportedExtensions.Contains(ext)) continue;
                var info = new FileInfo(src);
                if (info.Length <= 0 || info.Length > 20L * 1024 * 1024) continue;

                var id = Guid.NewGuid().ToString("N")[..12];
                var fileName = id + ext.ToLowerInvariant();
                var dest = Path.Combine(_rootDir, fileName);
                File.Copy(src, dest, overwrite: true);

                var item = new StickerItem
                {
                    Id = id,
                    Name = Path.GetFileNameWithoutExtension(src),
                    FileName = fileName,
                    AddedAt = DateTimeOffset.UtcNow
                };
                pack.Stickers.Add(item);
                added.Add(item);
            }

            if (added.Count > 0) Save();
        }
        return added;
    }

    public void RemoveSticker(string packId, string stickerId)
    {
        lock (_gate)
        {
            var pack = _manifest.Packs.FirstOrDefault(p => p.Id == packId);
            var item = pack?.Stickers.FirstOrDefault(s => s.Id == stickerId);
            if (pack == null || item == null) return;
            try
            {
                var path = GetStickerFilePath(item);
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
            pack.Stickers.Remove(item);
            Save();
        }
    }

    private Manifest Load()
    {
        try
        {
            if (File.Exists(_manifestPath))
            {
                var loaded = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(_manifestPath), JsonOptions);
                if (loaded != null) return loaded;
            }
        }
        catch { }
        return new Manifest();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(_rootDir);
            var tmp = _manifestPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_manifest, JsonOptions));
            File.Move(tmp, _manifestPath, overwrite: true);
        }
        catch { }
    }
}
