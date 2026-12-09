using System.Text.Json;
using YongboOA.Core.Models;

namespace YongboOA.Core.Services;

/// <summary>工作台业务数据的本地原子持久化（JSON 读写，损坏自动回退默认演示数据）。</summary>
public sealed class WorkspacePersistence
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;
    private readonly object _lock = new();

    public WorkspacePersistence(string? filePath = null)
    {
        _filePath = filePath ?? AppPaths.WorkspaceFile;
    }

    public WorkspaceSnapshot LoadOrSeed()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(_filePath))
                {
                    var json = File.ReadAllText(_filePath);
                    var snap = JsonSerializer.Deserialize<WorkspaceSnapshot>(json, JsonOpts);
                    if (snap != null && snap.Tasks.Count > 0)
                        return snap;
                }
            }
            catch
            {
                // Fallback to seeded snapshot
            }
            return DemoDataSeeder.CreateInitialSnapshot();
        }
    }

    public void Save(WorkspaceSnapshot snapshot)
    {
        lock (_lock)
        {
            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = _filePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, JsonOpts));
                File.Move(tmp, _filePath, overwrite: true);
            }
            catch
            {
                // Best effort persistence
            }
        }
    }
}
