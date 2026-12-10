using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Velopack;
using YongboOA.Core.Models;

namespace YongboOA.App;

public sealed class LaunchOptions
{
    public OaModule? InitialModule { get; init; }
    public AppSkin? OverrideSkin { get; init; }
    public AccentTheme? OverrideAccent { get; init; }
    public bool AutoStart { get; init; }

    public static LaunchOptions Parse(string[] args)
    {
        OaModule? mod = null;
        AppSkin? skin = null;
        AccentTheme? accent = null;
        var autoStart = false;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--module" && i + 1 < args.Length && Enum.TryParse<OaModule>(args[i + 1], true, out var m))
                mod = m;
            else if (args[i] == "--skin" && i + 1 < args.Length && Enum.TryParse<AppSkin>(args[i + 1], true, out var s))
                skin = s;
            else if (args[i] == "--accent" && i + 1 < args.Length && Enum.TryParse<AccentTheme>(args[i + 1], true, out var a))
                accent = a;
            else if (string.Equals(args[i], "--autostart", StringComparison.OrdinalIgnoreCase))
                autoStart = true;
        }
        return new LaunchOptions
        {
            InitialModule = mod,
            OverrideSkin = skin,
            OverrideAccent = accent,
            AutoStart = autoStart
        };
    }
}

public static class Program
{
    public const string SingleInstanceMutexName = @"Local\YongboOA_SingleInstance_Mutex";
    public const string GracefulExitEventName = @"Local\YongboOA_GracefulExit_Event";

    private static Mutex? _singleInstanceMutex;
    private static EventWaitHandle? _gracefulExitEvent;

    public static LaunchOptions LaunchOptions { get; private set; } = new();

    /// <summary>供安装器/卸载器通过 Windows 原生命名事件请求优雅退出（避免调用 taskkill 触发安全软件启发式告警）。</summary>
    public static event Action? ExternalExitRequested;

    public static void ReleaseSingleInstanceMutex()
    {
        var m = Interlocked.Exchange(ref _singleInstanceMutex, null);
        if (m != null)
        {
            try { m.ReleaseMutex(); } catch { }
            try { m.Dispose(); } catch { }
        }
    }

    private static void StartGracefulExitListener()
    {
        try
        {
            _gracefulExitEvent = new EventWaitHandle(false, EventResetMode.ManualReset, GracefulExitEventName);
            _gracefulExitEvent.Reset();
            var thread = new Thread(() =>
            {
                try
                {
                    if (_gracefulExitEvent?.WaitOne() == true)
                    {
                        var handler = ExternalExitRequested;
                        if (handler != null)
                        {
                            handler();
                            Thread.Sleep(1500);
                        }
                        ReleaseSingleInstanceMutex();
                        Environment.Exit(0);
                    }
                }
                catch { }
            })
            {
                IsBackground = true,
                Name = "YongboOA.GracefulExitListener"
            };
            thread.Start();
        }
        catch { }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack 安装/卸载/热更新重启生命周期钩子必须在最前执行（兼容 Velopack 渠道）
        try { VelopackApp.Build().Run(); } catch { }

        LaunchOptions = LaunchOptions.Parse(args);

        // 命名互斥锁：标记单实例运行态
        try
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out _);
        }
        catch { }

        // WinUI 3 桌面应用单实例检测
        try
        {
            var mainInstance = AppInstance.FindOrRegisterForKey("YongboOAMainInstance");
            if (!mainInstance.IsCurrent)
            {
                var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                mainInstance.RedirectActivationToAsync(activatedArgs).AsTask().GetAwaiter().GetResult();
                ReleaseSingleInstanceMutex();
                return 0;
            }
        }
        catch { }

        StartGracefulExitListener();

        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
        }
        finally
        {
            try { _gracefulExitEvent?.Dispose(); } catch { }
            _gracefulExitEvent = null;
            ReleaseSingleInstanceMutex();
        }
        return 0;
    }
}
