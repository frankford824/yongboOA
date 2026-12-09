using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using YongboOA.Core.Api;

namespace YongboOA.Core.Models;

/// <summary>永箔工作台本地偏好设置（持久化到 %LocalAppData%\YongboOA\settings.json；绝不保存密码或会话凭证）。</summary>
public sealed partial class AppSettings : ObservableObject
{
    private readonly object _lock = new();
    private JsonObject _store = new();
    private readonly string? _filePath;
    private bool _loading;

    [ObservableProperty] private AccentTheme _accent = AccentTheme.Red;
    [ObservableProperty] private AppSkin _skin = AppSkin.Light;
    [ObservableProperty] private AppFont _font = AppFont.Hei;
    [ObservableProperty] private int _uiScalePercent = 100;
    [ObservableProperty] private RenderPerformanceMode _renderMode = RenderPerformanceMode.Auto;
    [ObservableProperty] private bool _minimizeToTrayOnClose = true;
    [ObservableProperty] private bool _systemNotificationsEnabled = true;
    [ObservableProperty] private bool _autoCheckUpdates = true;
    [ObservableProperty] private double _sidebarWidth = 220;
    [ObservableProperty] private double _queueWidth = 300;
    [ObservableProperty] private string _currentUserName = "未登录";
    [ObservableProperty] private string _currentUserDept = "永箔工作台";
    [ObservableProperty] private string _currentShopName = "oa.yongbo.cloud";
    [ObservableProperty] private string _apiBaseUrl = "https://oa.yongbo.cloud";
    [ObservableProperty] private ApiAuthMode _apiAuthMode = ApiAuthMode.UnifiedOaCookie;
    [ObservableProperty] private string _lastLoginUsername = "";
    [ObservableProperty] private bool _autoLoginEnabled = false;
    [ObservableProperty] private bool _lanMediaAccelerationEnabled = false;

    public double UiScale => Math.Clamp(UiScalePercent / 100.0, 0.85, 1.25);

    public double ScaleUi(double baseSize) => Math.Round(baseSize * UiScale * 2.0) / 2.0;

    public ThemePalette CurrentPalette => ThemeExtensions.BuildPalette(Skin, Accent);

    public AppSettings(string? filePath = null)
    {
        _filePath = filePath ?? AppPaths.SettingsFile;
        LoadFromDisk();
    }

    public void AdjustScale(int deltaPercent)
    {
        UiScalePercent = Math.Clamp(UiScalePercent + deltaPercent, 85, 125);
    }

    public void ResetAppearance()
    {
        Accent = AccentTheme.Red;
        Skin = AppSkin.Light;
        Font = AppFont.Hei;
        UiScalePercent = 100;
    }

    partial void OnAccentChanged(AccentTheme value)
    {
        SaveValue("oa.accent", value.ToString().ToLowerInvariant());
        OnPropertyChanged(nameof(CurrentPalette));
    }

    partial void OnSkinChanged(AppSkin value)
    {
        SaveValue("oa.skin", value.ToString().ToLowerInvariant());
        OnPropertyChanged(nameof(CurrentPalette));
    }

    partial void OnFontChanged(AppFont value) => SaveValue("oa.font", value.ToString().ToLowerInvariant());
    partial void OnRenderModeChanged(RenderPerformanceMode value) => SaveValue("oa.render.mode", value.ToString().ToLowerInvariant());

    partial void OnUiScalePercentChanged(int value)
    {
        var clamped = Math.Clamp(value, 85, 125);
        if (clamped != value)
        {
            _uiScalePercent = clamped;
        }
        SaveValue("oa.scale", clamped);
        OnPropertyChanged(nameof(UiScale));
    }

    partial void OnMinimizeToTrayOnCloseChanged(bool value) => SaveValue("oa.tray.minimizeOnClose", value);
    partial void OnSystemNotificationsEnabledChanged(bool value) => SaveValue("oa.notifications", value);
    partial void OnAutoCheckUpdatesChanged(bool value) => SaveValue("oa.update.autoCheck", value);
    partial void OnSidebarWidthChanged(double value) => SaveValue("oa.layout.sidebarWidth", Math.Clamp(value, 180, 300));
    partial void OnQueueWidthChanged(double value) => SaveValue("oa.layout.queueWidth", Math.Clamp(value, 240, 460));
    partial void OnApiBaseUrlChanged(string value) => SaveValue("oa.api.baseUrl", value);
    partial void OnApiAuthModeChanged(ApiAuthMode value) => SaveValue("oa.api.authMode", value.ToString());
    partial void OnLastLoginUsernameChanged(string value) => SaveValue("oa.api.lastUsername", value);
    partial void OnAutoLoginEnabledChanged(bool value) => SaveValue("oa.api.autoLogin", value);
    partial void OnLanMediaAccelerationEnabledChanged(bool value) => SaveValue("oa.media.lanEnabled", value);

    private void LoadFromDisk()
    {
        _loading = true;
        try
        {
            if (_filePath != null && File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                if (JsonNode.Parse(json) is JsonObject obj)
                    _store = obj;
            }

            Accent = ParseEnum(GetRawString("oa.accent"), AccentTheme.Red);
            Skin = ParseEnum(GetRawString("oa.skin"), AppSkin.Light);
            Font = ParseEnum(GetRawString("oa.font"), AppFont.Hei);
            RenderMode = ParseEnum(GetRawString("oa.render.mode"), RenderPerformanceMode.Auto);
            UiScalePercent = Math.Clamp(GetInt("oa.scale", 100), 85, 125);
            MinimizeToTrayOnClose = GetBool("oa.tray.minimizeOnClose", true);
            SystemNotificationsEnabled = GetBool("oa.notifications", true);
            AutoCheckUpdates = GetBool("oa.update.autoCheck", true);
            SidebarWidth = Math.Clamp(GetDouble("oa.layout.sidebarWidth", 220), 180, 300);
            QueueWidth = Math.Clamp(GetDouble("oa.layout.queueWidth", 300), 240, 460);
            ApiBaseUrl = string.IsNullOrWhiteSpace(GetRawString("oa.api.baseUrl"))
                ? "https://oa.yongbo.cloud"
                : GetRawString("oa.api.baseUrl")!;
            var parsedMode = ParseEnum(GetRawString("oa.api.authMode"), ApiAuthMode.UnifiedOaCookie);
            ApiAuthMode = parsedMode == ApiAuthMode.DemoOffline ? ApiAuthMode.UnifiedOaCookie : parsedMode;
            LastLoginUsername = GetRawString("oa.api.lastUsername") ?? "";
            AutoLoginEnabled = GetBool("oa.api.autoLogin", false);
            LanMediaAccelerationEnabled = GetBool("oa.media.lanEnabled", false);
        }
        catch
        {
            // Keep defaults on corrupted config
        }
        finally
        {
            _loading = false;
        }
    }

    private string? GetRawString(string key) => _store[key]?.GetValue<string>();
    private bool GetBool(string key, bool fallback) => _store[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;
    private int GetInt(string key, int fallback) => _store[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : fallback;
    private double GetDouble(string key, double fallback) => _store[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : fallback;

    private static TEnum ParseEnum<TEnum>(string? raw, TEnum fallback) where TEnum : struct, Enum
        => !string.IsNullOrWhiteSpace(raw) && Enum.TryParse<TEnum>(raw, ignoreCase: true, out var parsed) ? parsed : fallback;

    private void SaveValue<T>(string key, T value)
    {
        if (_loading || string.IsNullOrWhiteSpace(_filePath)) return;
        lock (_lock)
        {
            _store[key] = JsonValue.Create(value);
            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = _filePath + ".tmp";
                File.WriteAllText(tmp, _store.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, _filePath, overwrite: true);
            }
            catch { }
        }
    }
}
