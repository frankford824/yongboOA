using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace YongboOA.App.Platform;

/// <summary>Windows 原生系统通知（Toast）管理器。</summary>
public sealed class WindowsNotifier : IDisposable
{
    private bool _registered;
    private readonly Action<string>? _onActivated;

    public WindowsNotifier(Action<string>? onActivated = null)
    {
        _onActivated = onActivated;
        try
        {
            var mgr = AppNotificationManager.Default;
            mgr.NotificationInvoked += OnNotificationInvoked;
            mgr.Register();
            _registered = true;
        }
        catch { _registered = false; }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        try
        {
            var action = args.Arguments.TryGetValue("action", out var act) ? act : "inbox";
            _onActivated?.Invoke(action);
        }
        catch { }
    }

    public bool ShowNotice(string title, string body, string action = "inbox")
    {
        if (!_registered) return false;
        try
        {
            var builder = new AppNotificationBuilder()
                .AddArgument("action", action)
                .AddText(title)
                .AddText(body);

            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.png");
            if (File.Exists(icoPath) && Uri.TryCreate(icoPath, UriKind.Absolute, out var logoUri))
                builder.SetAppLogoOverride(logoUri, AppNotificationImageCrop.Circle);

            AppNotificationManager.Default.Show(builder.BuildNotification());
            return true;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        if (!_registered) return;
        try
        {
            AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
            AppNotificationManager.Default.Unregister();
        }
        catch { }
        _registered = false;
    }
}
