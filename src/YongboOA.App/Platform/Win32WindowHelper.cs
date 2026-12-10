using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;
using YongboOA.Core;

namespace YongboOA.App.Platform;

public sealed record WindowBoundsState(int X, int Y, int Width, int Height);

/// <summary>
/// Win32 窗口与系统工具（完整参考 CHH Verge Win32WindowHelper）：
/// DPI 换算、大小屏工作区钳制、拔屏回弹、原生 OverlappedPresenter 最小尺寸约束、
/// Win11 Mica / Win10 DesktopAcrylic 材质、DWM 深浅标题栏按钮色同步、快捷方式与剪贴板工具。
/// </summary>
public static class Win32WindowHelper
{
    public const int DefaultLogicalWidth = 1360;
    public const int DefaultLogicalHeight = 860;
    public const int MinLogicalWidth = 640;
    public const int MinLogicalHeight = 480;

    public static IntPtr GetHwnd(Window window) => WindowNative.GetWindowHandle(window);

    public static double GetScaleFactor(IntPtr hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    public static void SetWindowIcon(AppWindow appWindow)
    {
        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icoPath))
            appWindow.SetIcon(icoPath);
    }

    public static void ApplyDefaultOrSavedBounds(Window window)
    {
        var hwnd = GetHwnd(window);
        var scale = GetScaleFactor(hwnd);
        var appWindow = window.AppWindow;
        var primaryArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
        var primaryWork = primaryArea?.WorkArea ?? new RectInt32(0, 0, (int)(1920 * scale), (int)(1040 * scale));

        var saved = LoadWindowBounds();
        if (saved != null &&
            saved.Width >= (int)Math.Round(MinLogicalWidth * scale) &&
            saved.Height >= (int)Math.Round(MinLogicalHeight * scale))
        {
            var targetArea = FindBestDisplayAreaForRect(saved);
            if (targetArea != null)
            {
                var work = targetArea.WorkArea;
                var clampedW = Math.Min(saved.Width, work.Width);
                var clampedH = Math.Min(saved.Height, work.Height);
                var clampedX = Math.Clamp(saved.X, work.X, work.X + Math.Max(0, work.Width - clampedW));
                var clampedY = Math.Clamp(saved.Y, work.Y, work.Y + Math.Max(0, work.Height - clampedH));
                appWindow.MoveAndResize(new RectInt32(clampedX, clampedY, clampedW, clampedH));
                return;
            }
        }

        var desiredW = (int)Math.Round(DefaultLogicalWidth * scale);
        var desiredH = (int)Math.Round(DefaultLogicalHeight * scale);
        var maxW = (int)Math.Round(primaryWork.Width * 0.92);
        var maxH = (int)Math.Round(primaryWork.Height * 0.90);
        var width = Math.Max((int)Math.Round(MinLogicalWidth * scale), Math.Min(desiredW, maxW));
        var height = Math.Max((int)Math.Round(MinLogicalHeight * scale), Math.Min(desiredH, maxH));
        appWindow.Resize(new SizeInt32(width, height));
        CenterWindow(appWindow);
    }

    private static DisplayArea? FindBestDisplayAreaForRect(WindowBoundsState rect)
    {
        try
        {
            var all = DisplayArea.FindAll();
            if (all == null || all.Count == 0) return null;
            DisplayArea? best = null;
            long bestOverlap = 0;
            for (var i = 0; i < all.Count; i++)
            {
                var area = all[i];
                var w = area.WorkArea;
                var ox = Math.Max(0, Math.Min(rect.X + rect.Width, w.X + w.Width) - Math.Max(rect.X, w.X));
                var oy = Math.Max(0, Math.Min(rect.Y + rect.Height, w.Y + w.Height) - Math.Max(rect.Y, w.Y));
                var overlap = (long)ox * oy;
                if (overlap > bestOverlap && ox >= 180 && oy >= 120 && rect.Y >= w.Y - 20 && rect.Y < w.Y + w.Height - 60)
                {
                    bestOverlap = overlap;
                    best = area;
                }
            }
            return best;
        }
        catch { return null; }
    }

    public static void CenterWindow(AppWindow appWindow)
    {
        var area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
        if (area == null) return;
        var work = area.WorkArea;
        var sz = appWindow.Size;
        var x = work.X + Math.Max(0, (work.Width - sz.Width) / 2);
        var y = work.Y + Math.Max(0, (work.Height - sz.Height) / 2);
        appWindow.Move(new PointInt32(x, y));
    }

    public static void CenterOnOwner(AppWindow child, AppWindow? owner)
    {
        if (owner == null)
        {
            CenterWindow(child);
            return;
        }

        var ownerArea = DisplayArea.GetFromWindowId(owner.Id, DisplayAreaFallback.Primary);
        var work = ownerArea?.WorkArea ?? new RectInt32(0, 0, 1920, 1040);
        var oPos = owner.Position;
        var oSz = owner.Size;
        var sz = child.Size;

        var clampedW = Math.Min(sz.Width, (int)Math.Round(work.Width * 0.92));
        var clampedH = Math.Min(sz.Height, (int)Math.Round(work.Height * 0.90));
        if (clampedW != sz.Width || clampedH != sz.Height)
        {
            child.Resize(new SizeInt32(clampedW, clampedH));
            sz = new SizeInt32(clampedW, clampedH);
        }

        var idealX = oPos.X + (oSz.Width - sz.Width) / 2;
        var idealY = oPos.Y + (oSz.Height - sz.Height) / 2;
        var x = Math.Clamp(idealX, work.X, work.X + Math.Max(0, work.Width - sz.Width));
        var y = Math.Clamp(idealY, work.Y, work.Y + Math.Max(0, work.Height - sz.Height));
        child.Move(new PointInt32(x, y));
    }

    public static void SaveWindowBounds(AppWindow appWindow)
    {
        try
        {
            if (appWindow.Presenter is OverlappedPresenter p && p.State != OverlappedPresenterState.Restored)
                return;
            var pos = appWindow.Position;
            var sz = appWindow.Size;
            if (sz.Width < 400 || sz.Height < 300) return;
            var state = new WindowBoundsState(pos.X, pos.Y, sz.Width, sz.Height);
            File.WriteAllText(AppPaths.WindowStateFile, JsonSerializer.Serialize(state));
        }
        catch { }
    }

    public static WindowBoundsState? LoadWindowBounds()
    {
        try
        {
            if (!File.Exists(AppPaths.WindowStateFile)) return null;
            return JsonSerializer.Deserialize<WindowBoundsState>(File.ReadAllText(AppPaths.WindowStateFile));
        }
        catch { return null; }
    }

    public static void ApplyRenderMode(Window window, YongboOA.Core.Models.RenderPerformanceMode mode)
    {
        try
        {
            if (mode == YongboOA.Core.Models.RenderPerformanceMode.Software)
            {
                window.SystemBackdrop = null;
                return;
            }
            TryEnableMica(window);
        }
        catch { }
    }

    public static int GetMonitorRefreshRateHz(IntPtr hwnd)
    {
        try
        {
            var hMon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (hMon == IntPtr.Zero) return 60;
            var info = new MONITORINFOEXW { cbSize = Marshal.SizeOf<MONITORINFOEXW>() };
            if (!GetMonitorInfoW(hMon, ref info)) return 60;
            var devMode = new DEVMODEW { dmSize = (short)Marshal.SizeOf<DEVMODEW>() };
            if (EnumDisplaySettingsW(info.szDevice, -1 /* ENUM_CURRENT_SETTINGS */, ref devMode) && devMode.dmDisplayFrequency >= 30)
                return devMode.dmDisplayFrequency;
        }
        catch { }
        return 60;
    }

    public static void TryEnableMica(Window window)
    {
        try
        {
            if (MicaController.IsSupported())
            {
                if (window.SystemBackdrop is MicaBackdrop) return;
                window.SystemBackdrop = new MicaBackdrop();
                return;
            }
            if (DesktopAcrylicController.IsSupported())
            {
                if (window.SystemBackdrop is DesktopAcrylicBackdrop) return;
                window.SystemBackdrop = new DesktopAcrylicBackdrop();
            }
        }
        catch { }
    }

    public static void SyncTitleBarTheme(AppWindow appWindow, ElementTheme theme, IntPtr hwnd = default)
    {
        try
        {
            var dark = theme == ElementTheme.Dark ||
                       (theme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);

            if (hwnd != IntPtr.Zero)
            {
                var useDark = dark ? 1 : 0;
                _ = DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int));
            }

            if (!AppWindowTitleBar.IsCustomizationSupported()) return;
            var tb = appWindow.TitleBar;
            tb.ButtonBackgroundColor = Colors.Transparent;
            tb.ButtonInactiveBackgroundColor = Colors.Transparent;
            if (dark)
            {
                tb.ButtonForegroundColor = Color.FromArgb(255, 232, 232, 236);
                tb.ButtonHoverForegroundColor = Colors.White;
                tb.ButtonHoverBackgroundColor = Color.FromArgb(24, 255, 255, 255);
                tb.ButtonPressedBackgroundColor = Color.FromArgb(40, 255, 255, 255);
                tb.ButtonInactiveForegroundColor = Color.FromArgb(140, 220, 220, 226);
            }
            else
            {
                tb.ButtonForegroundColor = Color.FromArgb(255, 32, 32, 36);
                tb.ButtonHoverForegroundColor = Colors.Black;
                tb.ButtonHoverBackgroundColor = Color.FromArgb(18, 0, 0, 0);
                tb.ButtonPressedBackgroundColor = Color.FromArgb(32, 0, 0, 0);
                tb.ButtonInactiveForegroundColor = Color.FromArgb(130, 60, 60, 66);
            }
        }
        catch { }
    }

    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "永箔工作台.lnk");

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "永箔工作台.lnk");

    public static bool CreateShortcut(string shortcutPath, string? targetExePath = null, string description = "永箔工作台 — 永箔 OA Windows 客户端")
    {
        try
        {
            var exe = targetExePath ?? Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return false;

            var dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var ico = Path.Combine(Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory, "Assets", "app.ico");
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return false;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return false;
            try
            {
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                shortcut.TargetPath = exe;
                shortcut.WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory;
                shortcut.Description = description;
                if (File.Exists(ico)) shortcut.IconLocation = $"{ico},0";
                shortcut.Save();
                return true;
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(shell); } catch { }
            }
        }
        catch { return false; }
    }

    public static void RemoveShortcut(string shortcutPath)
    {
        try { if (File.Exists(shortcutPath)) File.Delete(shortcutPath); } catch { }
    }

    public static void BringToFront(IntPtr hwnd)
    {
        ShowWindow(hwnd, 9);
        SetForegroundWindow(hwnd);
    }

    public static void RevealInExplorer(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public static void CopyTextToClipboard(string text)
    {
        try
        {
            var dp = new DataPackage();
            dp.SetText(text);
            Clipboard.SetContent(dp);
        }
        catch (Exception ex) { CrashLogger.Log("Clipboard.CopyText", ex); }
    }

    public static MinSizeConstraint InstallMinSizeConstraint(Window window, int minLogicalW = MinLogicalWidth, int minLogicalH = MinLogicalHeight)
        => new(window, minLogicalW, minLogicalH);

    public sealed class MinSizeConstraint : IDisposable
    {
        private readonly AppWindow _appWindow;
        private readonly IntPtr _hwnd;
        private readonly int _minW;
        private readonly int _minH;
        private double _lastScale;
        private bool _disposed;

        public MinSizeConstraint(Window window, int minW, int minH)
        {
            _appWindow = window.AppWindow;
            _hwnd = GetHwnd(window);
            _minW = minW;
            _minH = minH;
            ApplyMinimumSize();
            _appWindow.Changed += OnAppWindowChanged;
        }

        private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (_disposed) return;
            if (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange)
                ApplyMinimumSize();
        }

        private void ApplyMinimumSize()
        {
            try
            {
                if (_appWindow.Presenter is not OverlappedPresenter presenter) return;
                var scale = GetScaleFactor(_hwnd);
                if (Math.Abs(scale - _lastScale) < 0.01 && presenter.PreferredMinimumWidth.HasValue) return;
                _lastScale = scale;
                presenter.PreferredMinimumWidth = (int)Math.Round(_minW * scale);
                presenter.PreferredMinimumHeight = (int)Math.Round(_minH * scale);
            }
            catch (Exception ex) { CrashLogger.Log("MinSizeConstraint.Apply", ex); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _appWindow.Changed -= OnAppWindowChanged; } catch { }
        }
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    public static bool IsForeground(Window window) => GetForegroundWindow() == GetHwnd(window);

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEXW lpmi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEXW
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODEW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }
}
