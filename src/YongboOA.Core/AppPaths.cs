namespace YongboOA.Core;

public static class AppPaths
{
    private static string? _overrideDataDir;

    public static void SetOverrideDataDir(string? path) => _overrideDataDir = path;

    public static string DataDirectory
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_overrideDataDir))
            {
                Directory.CreateDirectory(_overrideDataDir);
                return _overrideDataDir;
            }
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var dir = Path.Combine(root, "YongboOA");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string AutoLoginFile => Path.Combine(DataDirectory, "autologin.dat");
    public static string OnboardingPreviewFile => Path.Combine(DataDirectory, "onboarding-preview.json");
    public static string WorkspaceFile => Path.Combine(DataDirectory, "workspace.json");
    public static string WindowStateFile => Path.Combine(DataDirectory, "window-state.json");
    public static string LogsDirectory => Path.Combine(DataDirectory, "Logs");
    public static string CrashLogFile => Path.Combine(LogsDirectory, "crash.log");
}
