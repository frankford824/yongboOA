using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using YongboOA.Core.Models;

namespace YongboOA.App;

public sealed class LaunchOptions
{
    public OaModule? InitialModule { get; init; }
    public AppSkin? OverrideSkin { get; init; }
    public AccentTheme? OverrideAccent { get; init; }

    public static LaunchOptions Parse(string[] args)
    {
        OaModule? mod = null;
        AppSkin? skin = null;
        AccentTheme? accent = null;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--module" && i + 1 < args.Length && Enum.TryParse<OaModule>(args[i + 1], true, out var m))
                mod = m;
            else if (args[i] == "--skin" && i + 1 < args.Length && Enum.TryParse<AppSkin>(args[i + 1], true, out var s))
                skin = s;
            else if (args[i] == "--accent" && i + 1 < args.Length && Enum.TryParse<AccentTheme>(args[i + 1], true, out var a))
                accent = a;
        }
        return new LaunchOptions { InitialModule = mod, OverrideSkin = skin, OverrideAccent = accent };
    }
}

public static class Program
{
    public static LaunchOptions LaunchOptions { get; private set; } = new();

    [STAThread]
    public static int Main(string[] args)
    {
        LaunchOptions = LaunchOptions.Parse(args);

        // WinUI 3 桌面应用单实例检测（参考 CHH Verge）
        try
        {
            var mainInstance = AppInstance.FindOrRegisterForKey("YongboOAMainInstance");
            if (!mainInstance.IsCurrent)
            {
                var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                mainInstance.RedirectActivationToAsync(activatedArgs).AsTask().GetAwaiter().GetResult();
                return 0;
            }
        }
        catch { }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }
}
