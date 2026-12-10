using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Models;

namespace YongboOA.App;

public partial class App : Application
{
    public static App CurrentApp => (App)Current;
    public WorkspaceStore Store { get; private set; } = null!;
    public MainWindow MainWindow { get; private set; } = null!;
    private TaskbarBadgeHelper _badgeHelper = null!;

    public App()
    {
        CrashLogger.Install();
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            e.Handled = true;
            CrashLogger.Log("Application.UnhandledException", e.Exception);
            try { Store?.ShowToast($"发生异常：{e.Exception.Message}", "warn"); } catch { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var settings = new AppSettings();
        if (Program.LaunchOptions.OverrideSkin is { } sk) settings.Skin = sk;
        if (Program.LaunchOptions.OverrideAccent is { } ac) settings.Accent = ac;

        _badgeHelper = new TaskbarBadgeHelper();
        Store = new WorkspaceStore(settings);
        if (Program.LaunchOptions.InitialModule is { } mod)
            Store.OpenModule(mod);

        MainWindow = new MainWindow(Store, _badgeHelper);
        var mainDq = MainWindow.DispatcherQueue;

        try
        {
            AppInstance.GetCurrent().Activated += (_, _) =>
            {
                UiDispatch.Enqueue(mainDq, "AppInstance.Activated", () =>
                    MainWindow.RestoreFromTray());
            };
        }
        catch { }

        if (Program.LaunchOptions.AutoStart)
            MainWindow.HideToTrayOnAutoStart();
        else
            MainWindow.Activate();
    }
}
