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

/// <summary>第二版左侧导航栏：顶部店铺范围选择器 + 浅底左竖条克制选中态 + 按查数/办事/人事/经营分组 + 底部个人中心入口。</summary>
public sealed class SidebarView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly Border _topHost = new() { Padding = new Thickness(2, 2, 2, 8), Margin = new Thickness(0, 0, 0, 2) };
    private readonly StackPanel _navStack = new() { Spacing = 2 };
    private readonly Border _bottomHost = new() { Padding = new Thickness(0, 10, 0, 0) };

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public SidebarView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();
        Padding = new Thickness(10, 12, 10, 10);

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Children.Add(_topHost);

        var scroller = new ScrollViewer
        {
            Content = _navStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(scroller, 1);
        Children.Add(scroller);

        Grid.SetRow(_bottomHost, 2);
        Children.Add(_bottomHost);

        _store.TabsChanged += OnRefreshRequested;
        _store.ChromeChanged += OnRefreshRequested;
        _store.BadgeCountChanged += _ => OnRefreshRequested();
        _store.Settings.PropertyChanged += (_, _) => OnRefreshRequested();

        Rebuild();
    }

    private void OnRefreshRequested() => UiDispatch.Run(_dq, "SidebarView.Rebuild", Rebuild);

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        var activeMod = _store.ActiveTab.Module;
        var pendingApprovals = _store.PendingApprovalCount;

        // 1. 顶部：店铺范围选择器。无经营/供应链/组织范围的账号不渲染，避免外包设计看到无关店铺。
        if (_store.ShowShopScopeSelector)
        {
            _topHost.Visibility = Visibility.Visible;
            _topHost.Child = BuildScopeSelector(p);
        }
        else
        {
            _topHost.Visibility = Visibility.Collapsed;
            _topHost.Child = null;
        }

        // 2. 按身份与业务心智分组的导航（无权限的模块整组不出现）
        _navStack.Children.Clear();
        foreach (var group in OaModuleCatalog.Groups)
        {
            var items = OaModuleCatalog.All.Where(m => m.Group == group && _store.CanAccessModule(m.Module)).ToList();
            if (items.Count == 0) continue;

            if (!string.IsNullOrEmpty(group))
            {
                _navStack.Children.Add(new TextBlock
                {
                    Text = group,
                    FontSize = S(11),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Muted),
                    Margin = new Thickness(10, 12, 10, 4)
                });
            }

            foreach (var item in items)
            {
                var isActive = activeMod == item.Module;
                string? badge = item.Module switch
                {
                    OaModule.Approve when pendingApprovals > 0 => pendingApprovals.ToString(),
                    _ => null
                };
                var captured = item.Module;
                _navStack.Children.Add(BuildNavRow(item.Title, item.Icon, isActive, badge, p, () => _store.OpenModule(captured)));
            }
        }

        // 3. 底部个人中心账号卡 + 偏好设置按钮
        _bottomHost.BorderBrush = UiHelpers.Brush(p.Line);
        _bottomHost.BorderThickness = new Thickness(0, 1, 0, 0);

        var railRow = new Grid { ColumnSpacing = 6 };
        railRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        railRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var accInner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var initial = _store.Settings.CurrentUserName.Length > 0 ? _store.Settings.CurrentUserName[^1].ToString() : "员";
        accInner.Children.Add(UiHelpers.AvatarBadge(initial, 26, p));

        var accInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        accInfo.Children.Add(new TextBlock
        {
            Text = _store.Settings.CurrentUserName,
            FontSize = S(12.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        accInfo.Children.Add(new TextBlock
        {
            Text = _store.Settings.CurrentUserDept,
            FontSize = S(10.5),
            Foreground = UiHelpers.Brush(p.Muted),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        accInner.Children.Add(accInfo);

        var accBtn = new Button
        {
            Content = accInner,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 6, 8, 6),
            CornerRadius = new CornerRadius(11),
            Background = UiHelpers.Brush(16, 128, 128, 128),
            BorderThickness = new Thickness(0)
        };
        accBtn.Click += (_, _) => _store.OpenProfile();
        ToolTipService.SetToolTip(accBtn, "打开个人中心");
        railRow.Children.Add(accBtn);

        var gearBtn = new Button
        {
            Content = UiHelpers.Icon("gear", S(14), UiHelpers.Brush(p.Sub)),
            Width = 34,
            Height = 34,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(gearBtn, "偏好设置 (Ctrl+,)");
        gearBtn.Click += (_, _) => _store.OpenSettings(SettingsTab.Appearance);
        Grid.SetColumn(gearBtn, 1);
        railRow.Children.Add(gearBtn);

        _bottomHost.Child = railRow;
    }

    private FrameworkElement BuildScopeSelector(ThemePalette p)
    {
        var inner = new Grid { ColumnSpacing = 8 };
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var txtCol = new StackPanel { Spacing = 1 };
        txtCol.Children.Add(new TextBlock
        {
            Text = "店铺范围",
            FontSize = S(10),
            Foreground = UiHelpers.Brush(p.Muted)
        });
        txtCol.Children.Add(new TextBlock
        {
            Text = _store.ScopeDisplayName,
            FontSize = S(12.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        inner.Children.Add(txtCol);

        var chev = UiHelpers.Icon("chevron.down", S(11), UiHelpers.Brush(p.Muted));
        Grid.SetColumn(chev, 1);
        inner.Children.Add(chev);

        var scopeBtn = new Button
        {
            Content = inner,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinHeight = 46,
            Padding = new Thickness(10, 6, 10, 6),
            CornerRadius = new CornerRadius(11),
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = _store.SelectedShopId != null ? UiHelpers.Brush(p.AccentLine) : UiHelpers.Brush(p.LineStrong),
            BorderThickness = new Thickness(1)
        };

        var flyout = new Flyout();
        flyout.Opening += (_, _) =>
        {
            var curPalette = _store.Settings.CurrentPalette;
            flyout.FlyoutPresenterStyle = UiHelpers.BuildFlyoutPresenterStyle(curPalette);
            flyout.Content = BuildScopeFlyoutContent(flyout, curPalette);
        };
        flyout.Closed += (_, _) => flyout.Content = null;
        scopeBtn.Flyout = flyout;
        ToolTipService.SetToolTip(scopeBtn, "切换店铺范围（同步过滤订单、对账、商品与经营看板）");
        return scopeBtn;
    }

    private FrameworkElement BuildScopeFlyoutContent(Flyout flyout, ThemePalette p)
    {
        var wrap = new StackPanel { Spacing = 8, Width = 280 };
        var searchBox = new TextBox
        {
            PlaceholderText = "搜店铺名或平台...",
            FontSize = S(12.5)
        };
        var listPanel = new StackPanel { Spacing = 2 };

        void RenderList(string query)
        {
            listPanel.Children.Clear();
            var q = query.Trim();
            if (string.IsNullOrEmpty(q))
            {
                listPanel.Children.Add(MakeScopeRow(null, _store.Shops.Count > 0 ? $"全部 {_store.Shops.Count} 家店铺" : "全部店铺", null, _store.SelectedShopId == null, p, () =>
                {
                    flyout.Hide();
                    _store.SetShopScope(null);
                }));
            }

            var filtered = _store.Shops.Where(s =>
                string.IsNullOrEmpty(q)
                || s.ShopName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.Platform.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

            foreach (var shop in filtered)
            {
                var sid = shop.ShopId;
                var on = _store.SelectedShopId == sid;
                listPanel.Children.Add(MakeScopeRow(shop.Platform, shop.ShopName, null, on, p, () =>
                {
                    flyout.Hide();
                    _store.SetShopScope(sid);
                }));
            }

            if (filtered.Count == 0 && !string.IsNullOrEmpty(q))
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = "没有匹配的店铺",
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Muted),
                    Margin = new Thickness(8, 10, 8, 10)
                });
            }
        }

        searchBox.TextChanged += (_, _) => RenderList(searchBox.Text);
        RenderList("");

        wrap.Children.Add(searchBox);
        wrap.Children.Add(new ScrollViewer
        {
            MaxHeight = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = listPanel
        });

        var container = new Border
        {
            RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light,
            Background = UiHelpers.Brush(p.Card),
            Padding = new Thickness(2),
            Child = wrap
        };
        UiHelpers.ApplyAccentResources(container.Resources, p);
        FontCatalog.ApplyToElementTree(container, _store.Settings.Font);
        return container;
    }

    private Button MakeScopeRow(string? plat, string name, string? rightText, bool active, ThemePalette p, Action onClick)
    {
        var row = new Grid { ColumnSpacing = 7 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        if (!string.IsNullOrEmpty(plat))
        {
            row.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 1, 4, 1),
                BorderBrush = UiHelpers.Brush(p.LineStrong),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = plat, FontSize = S(10), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Sub) }
            });
        }

        var nameTb = new TextBlock
        {
            Text = name,
            FontSize = S(12.5),
            FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = active ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(nameTb, 1);
        row.Children.Add(nameTb);

        if (!string.IsNullOrEmpty(rightText))
        {
            var rTb = new TextBlock { Text = rightText, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(rTb, 2);
            row.Children.Add(rTb);
        }

        var btn = new Button
        {
            Content = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32,
            Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0),
            Background = active ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent)
        };
        UiHelpers.ApplySurfaceHover(btn, p, active: active, transparentWhenIdle: true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    /// <summary>第二版克制选中态：浅点睛底 + 左侧 2.5px 点睛竖条 + 点睛色文字图标，将实心红留给主操作按钮。</summary>
    private Button BuildNavRow(string title, string icon, bool active, string? badge, ThemePalette p, Action onClick)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new Border
        {
            Width = 2.5,
            Height = 16,
            CornerRadius = new CornerRadius(2),
            Background = active ? UiHelpers.Brush(p.Accent) : new SolidColorBrush(Colors.Transparent),
            Margin = new Thickness(-4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        });

        var iconEl = UiHelpers.Icon(icon, S(14), active ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Muted));
        iconEl.Margin = new Thickness(0, 0, 9, 0);
        Grid.SetColumn(iconEl, 1);
        row.Children.Add(iconEl);

        var label = new TextBlock
        {
            Text = title,
            FontSize = S(13),
            FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
            Foreground = active ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 2);
        row.Children.Add(label);

        if (!string.IsNullOrEmpty(badge))
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(6, 1, 6, 1),
                Background = active ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(26, 128, 128, 128),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = badge,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(10.5),
                    FontWeight = FontWeights.Bold,
                    Foreground = active ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(p.Sub)
                }
            };
            Grid.SetColumn(pill, 3);
            row.Children.Add(pill);
        }

        var btn = new Button
        {
            Content = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinHeight = Math.Round(34 * _store.Settings.UiScale),
            Padding = new Thickness(8, 5, 10, 5),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(0),
            Background = active ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent)
        };
        UiHelpers.ApplySurfaceHover(btn, p, active: active, transparentWhenIdle: true);
        btn.Click += (_, _) => onClick();
        return btn;
    }
}
