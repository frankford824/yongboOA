using System.Reflection;
using System.Text;
using YongboOA.Core;

namespace YongboOA.App.Platform;

/// <summary>
/// 全局异常与崩溃诊断日志（%LocalAppData%\YongboOA\Logs\crash.log）。
/// 线程安全写入，自动滚动截断（最大 512 KB），任何 I/O 失败静默忽略绝不引发二次崩溃。
/// </summary>
public static class CrashLogger
{
    private static readonly object _lock = new();
    private const long MaxLogBytes = 512 * 1024;
    private static bool _installed;

    public static string LogDir => AppPaths.LogsDirectory;
    public static string LogFile => AppPaths.CrashLogFile;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Log(e.IsTerminating ? "AppDomain.UnhandledException (Terminating)" : "AppDomain.UnhandledException", ex);
            else
                LogMessage("AppDomain.UnhandledException", e.ExceptionObject?.ToString() ?? "(null)");
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            Log("TaskScheduler.UnobservedTaskException", e.Exception);
        };
    }

    public static void Log(string source, Exception ex)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] [{source}] v{GetVersion()} OS={Environment.OSVersion}");
            sb.AppendLine(ex.ToString());
            sb.AppendLine(new string('-', 72));
            AppendLocked(sb.ToString());
        }
        catch { }
    }

    public static void LogMessage(string source, string message)
    {
        try
        {
            var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] [{source}] v{GetVersion()} {message}{Environment.NewLine}";
            AppendLocked(line);
        }
        catch { }
    }

    private static void AppendLocked(string text)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(LogDir);
            if (File.Exists(LogFile) && new FileInfo(LogFile).Length > MaxLogBytes)
            {
                var bak = Path.Combine(LogDir, "crash.prev.log");
                try { File.Copy(LogFile, bak, overwrite: true); } catch { }
                try { File.WriteAllText(LogFile, string.Empty, Encoding.UTF8); } catch { }
            }
            File.AppendAllText(LogFile, text, Encoding.UTF8);
        }
    }

    private static string GetVersion()
    {
        try { return Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0"; }
        catch { return "1.0.0"; }
    }
}
