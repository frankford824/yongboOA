using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>工作区顶部多标签页条（参考 CHH Verge Workspace TabStrip：滚轮横向滚动、中键关闭、右键菜单、溢出箭头）。</summary>
public sealed class TabStripView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer _scroller;
    private readonly Button _leftBtn;
    private readonly Button _rightBtn;
    private readonly Border _bottomDivider = new() { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
    private Border? _activePill;
    private bool _pendingScrollToActive;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public TabStripView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();
        Height = 42;

        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Disabled,
            Content = _row
        };
        _scroller.PointerWheelChanged += (_, e) =>
        {
            if (_scroller.ScrollableWidth <= 0.5) return;
            var delta = e.GetCurrentPoint(_scroller).Properties.MouseWheelDelta;
            if (delta == 0) return;
            var target = Math.Clamp(_scroller.HorizontalOffset - delta * 0.85, 0, _scroller.ScrollableWidth);
            _scroller.ChangeView(target, null, null, false);
            e.Handled = true;
        };
        _scroller.ViewChanged += (_, _) => UpdateScrollButtons();
        _scroller.SizeChanged += (_, _) => { UpdateScrollButtons(); if (_pendingScrollToActive) ScrollActiveIntoViewNow(); };
        _row.SizeChanged += (_, _) => { UpdateScrollButtons(); if (_pendingScrollToActive) ScrollActiveIntoViewNow(); };

        _leftBtn = MakeArrowBtn("chevron.left", "向左滚动标签", () => ScrollBy(-180));
        _rightBtn = MakeArrowBtn("chevron.right", "向右滚动标签", () => ScrollBy(180));

        Grid.SetColumn(_leftBtn, 0);
        Grid.SetColumn(_scroller, 1);
        Grid.SetColumn(_rightBtn, 2);
        Grid.SetColumnSpan(_bottomDivider, 3);

        Children.Add(_leftBtn);
        Children.Add(_scroller);
        Children.Add(_rightBtn);
        Children.Add(_bottomDivider);

        _store.TabsChanged += OnRefresh;
        _store.ChromeChanged += OnRefresh;
        _store.Settings.PropertyChanged += (_, _) => OnRefresh();

        Rebuild();
    }

    private void OnRefresh() => UiDispatch.Run(_dq, "TabStripView.Rebuild", Rebuild);

    private Button MakeArrowBtn(string icon, string tip, Action onClick)
    {
        var b = new Button
        {
            Width = 26,
            Height = 28,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 4, 0),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = UiHelpers.Icon(icon, 10),
            Visibility = Visibility.Collapsed
        };
        ToolTipService.SetToolTip(b, tip);
        b.Click += (_, _) => onClick();
        return b;
    }

    private void ScrollBy(double dx)
    {
        var target = Math.Clamp(_scroller.HorizontalOffset + dx, 0, _scroller.ScrollableWidth);
        _scroller.ChangeView(target, null, null, false);
    }

    private void UpdateScrollButtons()
    {
        var overflow = _scroller.ScrollableWidth > 2;
        _leftBtn.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        _rightBtn.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        if (!overflow) return;
        var canLeft = _scroller.HorizontalOffset > 2;
        var canRight = _scroller.HorizontalOffset < _scroller.ScrollableWidth - 2;
        _leftBtn.IsEnabled = canLeft;
        _rightBtn.IsEnabled = canRight;
        _leftBtn.Opacity = canLeft ? 0.85 : 0.28;
        _rightBtn.Opacity = canRight ? 0.85 : 0.28;
    }

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        _bottomDivider.Background = UiHelpers.Brush(p.Line);
        _row.Children.Clear();
        _activePill = null;

        var canClose = _store.Tabs.Count > 1;
        foreach (var tab in _store.Tabs)
        {
            var isActive = tab.Key == _store.ActiveTabKey;
            var mod = OaModuleCatalog.Get(tab.Module);
            var title = _store.GetTabDisplayTitle(tab);
            var capturedKey = tab.Key;

            var inner = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (isActive)
            {
                inner.Children.Add(new Border
                {
                    Width = 6,
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = UiHelpers.Brush(p.Accent),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            inner.Children.Add(UiHelpers.Icon(mod.Icon, S(12), isActive ? UiHelpers.Brush(p.Fg) : UiHelpers.Brush(p.Sub)));

            inner.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = S(12),
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isActive ? UiHelpers.Brush(p.Fg) : UiHelpers.Brush(p.Sub),
                MaxWidth = 180,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            if (canClose)
            {
                var closeBtn = new Button
                {
                    Width = 20,
                    Height = 20,
                    MinWidth = 0,
                    MinHeight = 0,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Content = UiHelpers.Icon("xmark", 9, UiHelpers.Brush(p.Muted)),
                    VerticalAlignment = VerticalAlignment.Center
                };
                ToolTipService.SetToolTip(closeBtn, "关闭标签 (Ctrl+W)");
                closeBtn.Click += (_, _) => _store.CloseTab(capturedKey);
                inner.Children.Add(closeBtn);
            }

            var pill = new Border
            {
                Height = 30,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 0, canClose ? 4 : 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = isActive ? UiHelpers.Brush(p.Card) : new SolidColorBrush(Colors.Transparent),
                BorderBrush = isActive ? UiHelpers.Brush(p.LineStrong) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(1),
                Child = inner
            };

            if (isActive) _activePill = pill;
            ToolTipService.SetToolTip(pill, $"{title}\n中键关闭标签 · 滚轮左右滚动");

            pill.PointerPressed += (_, pe) =>
            {
                if (pe.GetCurrentPoint(pill).Properties.IsMiddleButtonPressed)
                {
                    _store.CloseTab(capturedKey);
                    pe.Handled = true;
                }
            };
            pill.Tapped += (_, _) => _store.SwitchToTab(capturedKey);

            var menu = new MenuFlyout();
            var mClose = new MenuFlyoutItem { Text = "关闭此标签 (Ctrl+W)", IsEnabled = canClose };
            mClose.Click += (_, _) => _store.CloseTab(capturedKey);
            var mOthers = new MenuFlyoutItem { Text = "关闭其他标签", IsEnabled = canClose };
            mOthers.Click += (_, _) => _store.CloseOtherTabs(capturedKey);
            menu.Items.Add(mClose);
            menu.Items.Add(mOthers);
            pill.ContextFlyout = menu;

            _row.Children.Add(pill);
        }

        FontCatalog.ApplyToElementTree(_row, _store.Settings.Font);
        EnsureActiveVisible();
    }

    private void EnsureActiveVisible()
    {
        if (_activePill == null) return;
        _pendingScrollToActive = true;
        UiDispatch.Enqueue(_dq, "TabStripView.EnsureActiveVisible", () =>
        {
            _scroller.UpdateLayout();
            ScrollActiveIntoViewNow();
        });
    }

    private void ScrollActiveIntoViewNow()
    {
        if (_activePill == null || _activePill.ActualWidth <= 0) return;
        UpdateScrollButtons();
        if (_scroller.ScrollableWidth <= 1)
        {
            _pendingScrollToActive = false;
            return;
        }
        try
        {
            var pt = _activePill.TransformToVisual(_row).TransformPoint(new Windows.Foundation.Point(0, 0));
            var left = pt.X;
            var right = pt.X + _activePill.ActualWidth;
            var viewLeft = _scroller.HorizontalOffset;
            var viewRight = viewLeft + _scroller.ViewportWidth;
            if (left < viewLeft + 8)
                _scroller.ChangeView(Math.Max(0, left - 12), null, null, false);
            else if (right > viewRight - 8)
                _scroller.ChangeView(Math.Min(_scroller.ScrollableWidth, right - _scroller.ViewportWidth + 12), null, null, false);
            _pendingScrollToActive = false;
            UpdateScrollButtons();
        }
        catch { }
    }
}
