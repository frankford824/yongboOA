using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using YongboOA.Core.Models;

namespace YongboOA.App.Platform;

/// <summary>
/// Windows 本机字体探测与全局树同步解析器（参考 CHH Verge FontCatalog）：
/// 通过 Win32 GDI EnumFontFamiliesExW + 注册表扫描获取真实已安装字体名，确保黑体/宋体/楷体/圆体 100% 精确生效。
/// </summary>
public static class FontCatalog
{
    public const string KeepFontTag = "KeepFont";

    private static readonly Lazy<HashSet<string>> InstalledFontsLazy = new(LoadInstalledFonts);
    private static readonly HashSet<string> ProtectedFontNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Segoe Fluent Icons",
        "Segoe MDL2 Assets",
        "Cascadia Mono",
        "Consolas",
        "Courier New"
    };

    public static IReadOnlySet<string> InstalledFonts => InstalledFontsLazy.Value;

    public static string CurrentFontName { get; private set; } = "Microsoft YaHei UI";

    public static string ResolveName(AppFont font) => font.ResolveFontFamilyName(InstalledFonts);

    public static FontFamily Resolve(AppFont font) => new(ResolveName(font));

    public static string ResolveDisplayLabel(AppFont font) => $"{font.Label()}（{ResolveName(font)}）";

    public static FontFamily IconFont =>
        new(ResolveFirst(["Segoe Fluent Icons", "Segoe MDL2 Assets"], "Segoe MDL2 Assets"));

    public static FontFamily MonospaceFont =>
        new(ResolveFirst(["Cascadia Mono", "Consolas", "Courier New"], "Consolas"));

    public static FontFamily ApplyGlobalResource(AppFont font)
    {
        var name = ResolveName(font);
        CurrentFontName = name;
        var ff = new FontFamily(name);
        try
        {
            if (Application.Current?.Resources != null)
                Application.Current.Resources["ContentControlThemeFontFamily"] = ff;
        }
        catch { }
        return ff;
    }

    public static void ApplyToElementTree(DependencyObject? root, AppFont font)
    {
        if (root == null) return;
        var name = ResolveName(font);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        ApplyRecursive(root, name, visited);
    }

    private static bool IsProtectedFont(FontFamily? ff)
    {
        var src = ff?.Source;
        return !string.IsNullOrWhiteSpace(src) && ProtectedFontNames.Contains(src.Trim());
    }

    private static void ApplyRecursive(DependencyObject obj, string fontName, HashSet<object> visited)
    {
        if (!visited.Add(obj)) return;
        if (obj is FontIcon) return;
        if (obj is FrameworkElement fe && Equals(fe.Tag, KeepFontTag)) return;

        switch (obj)
        {
            case TextBlock tb:
                if (!IsProtectedFont(tb.FontFamily))
                {
                    tb.FontFamily = new FontFamily(fontName);
                    if (tb.Inlines.Count > 0) ApplyInlines(tb.Inlines, fontName);
                }
                break;
            case RichTextBlock rtb:
                if (!IsProtectedFont(rtb.FontFamily))
                    rtb.FontFamily = new FontFamily(fontName);
                break;
            case Control ctrl:
                if (!IsProtectedFont(ctrl.FontFamily))
                    ctrl.FontFamily = new FontFamily(fontName);
                break;
        }

        switch (obj)
        {
            case Panel panel:
                foreach (var child in panel.Children) ApplyRecursive(child, fontName, visited);
                break;
            case Border border when border.Child != null:
                ApplyRecursive(border.Child, fontName, visited);
                break;
            case ContentControl cc when cc.Content is DependencyObject contentObj:
                ApplyRecursive(contentObj, fontName, visited);
                break;
            case ContentPresenter cp when cp.Content is DependencyObject presenterObj:
                ApplyRecursive(presenterObj, fontName, visited);
                break;
            case ScrollViewer sv when sv.Content is DependencyObject svObj:
                ApplyRecursive(svObj, fontName, visited);
                break;
            case ItemsControl ic:
                foreach (var item in ic.Items)
                    if (item is DependencyObject itemObj) ApplyRecursive(itemObj, fontName, visited);
                break;
        }

        var visualCount = 0;
        try { visualCount = VisualTreeHelper.GetChildrenCount(obj); } catch { }
        for (var i = 0; i < visualCount; i++)
        {
            DependencyObject? child = null;
            try { child = VisualTreeHelper.GetChild(obj, i); } catch { }
            if (child != null) ApplyRecursive(child, fontName, visited);
        }
    }

    private static void ApplyInlines(InlineCollection inlines, string fontName)
    {
        foreach (var inline in inlines)
        {
            if (inline is TextElement te && !IsProtectedFont(te.FontFamily))
                te.FontFamily = new FontFamily(fontName);
            if (inline is Span span && span.Inlines.Count > 0)
                ApplyInlines(span.Inlines, fontName);
        }
    }

    public static string ResolveFirst(IEnumerable<string> candidates, string fallback)
    {
        var set = InstalledFonts;
        foreach (var name in candidates)
            if (set.Contains(name)) return name;
        return fallback;
    }

    private static HashSet<string> LoadInstalledFonts()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IntPtr hdc = IntPtr.Zero;
        try
        {
            hdc = GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                var lf = new LOGFONTW { lfCharSet = 1, lfFaceName = string.Empty };
                EnumFontFamExProc callback = (ref ENUMLOGFONTEXW lpelfe, IntPtr lpntme, uint fontType, IntPtr lParam) =>
                {
                    var name = lpelfe.elfLogFont.lfFaceName;
                    if (!string.IsNullOrWhiteSpace(name) && !name.StartsWith('@')) set.Add(name.Trim());
                    var full = lpelfe.elfFullName;
                    if (!string.IsNullOrWhiteSpace(full) && !full.StartsWith('@')) set.Add(full.Trim());
                    return 1;
                };
                EnumFontFamiliesExW(hdc, ref lf, callback, IntPtr.Zero, 0);
                GC.KeepAlive(callback);
            }
        }
        catch { }
        finally
        {
            if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
        }

        try
        {
            ReadRegistryFonts(Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", set);
            ReadRegistryFonts(Microsoft.Win32.Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", set);
        }
        catch { }

        return set;
    }

    private static void ReadRegistryFonts(Microsoft.Win32.RegistryKey root, string subKey, HashSet<string> target)
    {
        using var key = root.OpenSubKey(subKey);
        if (key == null) return;
        foreach (var valueName in key.GetValueNames())
        {
            var clean = valueName;
            var parenIdx = clean.IndexOf('(');
            if (parenIdx > 0) clean = clean[..parenIdx];
            clean = clean.Trim();
            if (string.IsNullOrEmpty(clean)) continue;
            foreach (var part in clean.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                target.Add(part);
                foreach (var suffix in new[] { " Regular", " Normal", " Medium", " Bold", " Light", " SemiBold", " ExtraLight", " Heavy" })
                {
                    if (part.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && part.Length > suffix.Length)
                        target.Add(part[..^suffix.Length].Trim());
                }
            }
        }
    }

    private delegate int EnumFontFamExProc(ref ENUMLOGFONTEXW lpelfe, IntPtr lpntme, uint fontType, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LOGFONTW
    {
        public int lfHeight, lfWidth, lfEscapement, lfOrientation, lfWeight;
        public byte lfItalic, lfUnderline, lfStrikeOut, lfCharSet, lfOutPrecision, lfClipPrecision, lfQuality, lfPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string lfFaceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ENUMLOGFONTEXW
    {
        public LOGFONTW elfLogFont;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string elfFullName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string elfStyle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string elfScript;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int EnumFontFamiliesExW(IntPtr hdc, ref LOGFONTW lpLogfont, EnumFontFamExProc lpProc, IntPtr lParam, uint dwFlags);
}
