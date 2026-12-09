using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.Core.Models;

namespace YongboOA.App.Controls;

/// <summary>全局模态弹窗尺寸等级（均结合当前窗口宽高动态钳制，兼容低分屏、窄窗与 4K 超宽屏）。</summary>
public enum DialogSize
{
    /// <summary>360–430px：确认框、重命名、轻量提示。</summary>
    Compact,
    /// <summary>460–560px：联系人选择、邀请授权、群资料、表单。</summary>
    Standard,
    /// <summary>640–840px：新建任务、SKU 候选交稿/复审、订单行成本、表情包管理。</summary>
    Wide,
    /// <summary>按内容自然宽度自适应，限制在 [380, 760] 与视口安全边界内。</summary>
    Auto
}

/// <summary>
/// 永箔工作台全局统一模态弹窗管理器：
/// 1. 突破 WinUI ContentDialog 默认 548px 宽度上限，按 DialogSize + 实时 XamlRoot 视口尺寸高适配。
/// 2. 统一头部（标题/副标题/图标）、1px 细线分隔、带防遮挡内边距的 ScrollViewer、深浅主题与主/危操作按钮。
/// 3. 统一并发互斥门控，防止快速连点触发 WinUI 单弹窗异常。
/// </summary>
public static class YongboDialog
{
    public static ContentDialog Create(
        ThemePalette p,
        XamlRoot xamlRoot,
        string title,
        UIElement body,
        DialogSize size = DialogSize.Standard,
        string? primaryText = null,
        string? secondaryText = null,
        string closeText = "关闭",
        string? subtitle = null,
        string? icon = null,
        bool primaryDanger = false,
        bool scrollable = true)
    {
        var viewportW = xamlRoot.Size.Width > 0 ? xamlRoot.Size.Width : 1280;
        var viewportH = xamlRoot.Size.Height > 0 ? xamlRoot.Size.Height : 760;

        var (minPreferred, maxPreferred) = size switch
        {
            DialogSize.Compact => (340.0, 430.0),
            DialogSize.Standard => (440.0, 560.0),
            DialogSize.Wide => (580.0, 820.0),
            _ => (360.0, 740.0)
        };

        var safeMaxW = Math.Max(310.0, viewportW - 56.0);
        var dialogMaxW = Math.Min(maxPreferred, safeMaxW);
        var dialogMinW = Math.Min(minPreferred, dialogMaxW);
        var contentMaxW = Math.Max(260.0, dialogMaxW - 48.0);
        var contentMaxH = Math.Max(220.0, viewportH - 220.0);

        // 自定义统一结构化标题
        var headerStack = new StackPanel { Spacing = 4 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrWhiteSpace(icon))
        {
            titleRow.Children.Add(new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(7),
                Background = UiHelpers.Brush(p.AccentSoft),
                BorderBrush = UiHelpers.Brush(p.AccentLine),
                BorderThickness = new Thickness(1),
                Child = UiHelpers.Icon(icon, 13, UiHelpers.Brush(p.AccentFg))
            });
        }
        titleRow.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        headerStack.Children.Add(titleRow);

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            headerStack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 12,
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap
            });
        }

        // 内容容器：统一提供右侧滚动条安全留白，绝不压住下拉框或按钮
        UIElement contentHost;
        if (scrollable)
        {
            var padded = new Border
            {
                Padding = new Thickness(0, 2, 14, 4),
                MinWidth = Math.Max(260.0, dialogMinW - 48.0),
                MaxWidth = contentMaxW,
                Child = body
            };
            contentHost = new ScrollViewer
            {
                MaxHeight = contentMaxH,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = padded
            };
        }
        else
        {
            contentHost = new Border
            {
                MinWidth = Math.Max(260.0, dialogMinW - 48.0),
                MaxWidth = contentMaxW,
                MaxHeight = contentMaxH,
                Child = body
            };
        }

        var shell = new StackPanel { Spacing = 12 };
        shell.Children.Add(new Border { Height = 1, Background = UiHelpers.Brush(p.Line) });
        shell.Children.Add(contentHost);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = headerStack,
            Content = shell,
            PrimaryButtonText = primaryText ?? "",
            SecondaryButtonText = secondaryText ?? "",
            CloseButtonText = closeText,
            RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light,
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = UiHelpers.Brush(p.LineStrong),
            CornerRadius = new CornerRadius(14),
            PrimaryButtonStyle = UiHelpers.BuildDialogPrimaryButtonStyle(p, danger: primaryDanger)
        };

        // 突破 WinUI 3 默认 548px 上限，按当前窗口实时宽高精确适配
        dialog.Resources["ContentDialogMaxWidth"] = dialogMaxW;
        dialog.Resources["ContentDialogMinWidth"] = dialogMinW;
        dialog.Resources["ContentDialogMaxHeight"] = Math.Max(320.0, viewportH - 48.0);
        dialog.Resources["ContentDialogPadding"] = new Thickness(22, 18, 22, 18);
        UiHelpers.ApplyAccentResources(dialog.Resources, p);
        return dialog;
    }

    public static Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
        => UiHelpers.ShowDialogSafeAsync(dialog);
}
