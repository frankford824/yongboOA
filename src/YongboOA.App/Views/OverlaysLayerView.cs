using Microsoft.UI;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>顶层浮层集合：个人中心、命令面板 (Ctrl+K)、高清预览灯箱、使用指引、快捷键速查与底部 Toast。</summary>
public sealed class OverlaysLayerView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly ContentControl _lightboxHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ContentControl _paletteHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ContentControl _profileHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ContentControl _guideHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ContentControl _shortcutsHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ContentControl _loginHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ContentControl _concealHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly Border _toastHost;

    public OverlaysLayerView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();
        Children.Add(_lightboxHost);
        Children.Add(_paletteHost);
        Children.Add(_profileHost);
        Children.Add(_guideHost);
        Children.Add(_shortcutsHost);
        Children.Add(_loginHost);
        Children.Add(_concealHost);

        _toastHost = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 38),
            Visibility = Visibility.Collapsed
        };
        Children.Add(_toastHost);

        _store.PropertyChanged += (_, e) => UiDispatch.Run(_dq, "OverlaysLayerView.StoreChanged", () =>
        {
            if (e.PropertyName == nameof(WorkspaceStore.Lightbox)) UpdateLightbox();
            if (e.PropertyName == nameof(WorkspaceStore.IsPaletteOpen)) UpdatePalette();
            if (e.PropertyName == nameof(WorkspaceStore.IsProfileOpen)) UpdateProfile();
            if (e.PropertyName == nameof(WorkspaceStore.IsGuideOpen)) UpdateGuide();
            if (e.PropertyName == nameof(WorkspaceStore.IsShortcutsOpen)) UpdateShortcuts();
            if (e.PropertyName is nameof(WorkspaceStore.IsLoginOpen) or nameof(WorkspaceStore.IsConnecting) or nameof(WorkspaceStore.LoginErrorMessage)) UpdateLogin();
            if (e.PropertyName == nameof(WorkspaceStore.IsConcealed)) UpdateConcealed();
            if (e.PropertyName == nameof(WorkspaceStore.Toast)) UpdateToast();
        });
        _store.Settings.PropertyChanged += (_, _) => UiDispatch.Run(_dq, "OverlaysLayerView.SettingsChanged", () =>
        {
            if (_store.IsPaletteOpen) UpdatePalette();
            if (_store.IsProfileOpen) UpdateProfile();
            if (_store.IsGuideOpen) UpdateGuide();
            if (_store.IsShortcutsOpen) UpdateShortcuts();
            if (_store.IsLoginOpen) UpdateLogin();
            if (_store.IsConcealed) UpdateConcealed();
        });
    }

    private void SetAnimatedHost(ContentControl host, FrameworkElement? newContent, Func<FrameworkElement, UIElement?>? cardSelector = null)
    {
        if (newContent != null)
        {
            host.Content = newContent;
            var card = cardSelector?.Invoke(newContent);
            MotionHelper.AnimateOverlayShow(newContent, card);
        }
        else if (host.Content is FrameworkElement existing)
        {
            var card = cardSelector?.Invoke(existing);
            MotionHelper.AnimateOverlayHide(existing, card, () =>
            {
                UiDispatch.Enqueue(_dq, "OverlaysLayerView.ClearOverlay", () =>
                {
                    if (ReferenceEquals(host.Content, existing))
                        host.Content = null;
                });
            });
        }
    }

    private static UIElement? FirstChildCard(FrameworkElement scrim)
        => scrim is Panel panel && panel.Children.Count > 0 ? panel.Children[0] : null;

    private void UpdateLightbox()
        => SetAnimatedHost(_lightboxHost, _store.Lightbox is { } lb ? new ArtworkLightboxView(_store, lb) : null);

    private void UpdatePalette()
        => SetAnimatedHost(_paletteHost, _store.IsPaletteOpen ? new CommandPaletteView(_store) : null, FirstChildCard);

    private void UpdateProfile()
        => SetAnimatedHost(_profileHost, _store.IsProfileOpen ? new PersonalCenterView(_store) : null, FirstChildCard);

    private void UpdateGuide()
        => SetAnimatedHost(_guideHost, _store.IsGuideOpen ? BuildGuideOverlay() : null, FirstChildCard);

    private void UpdateShortcuts()
        => SetAnimatedHost(_shortcutsHost, _store.IsShortcutsOpen ? BuildShortcutsOverlay() : null, FirstChildCard);

    private void UpdateLogin()
    {
        if (!_store.IsLoginOpen)
        {
            SetAnimatedHost(_loginHost, null, FirstChildCard);
            return;
        }
        if (_loginHost.Content is LoginOverlayView existing)
            existing.RefreshStatus();
        else
            SetAnimatedHost(_loginHost, new LoginOverlayView(_store), FirstChildCard);
    }

    private void UpdateConcealed()
        => SetAnimatedHost(_concealHost, _store.IsConcealed ? BuildConcealOverlay() : null, FirstChildCard);

    private void UpdateToast()
    {
        var t = _store.Toast;
        if (t == null)
        {
            if (_toastHost.Visibility == Visibility.Visible)
            {
                MotionHelper.AnimateToastHide(_toastHost, () =>
                {
                    UiDispatch.Enqueue(_dq, "OverlaysLayerView.HideToast", () =>
                    {
                        if (_store.Toast == null)
                            _toastHost.Visibility = Visibility.Collapsed;
                    });
                });
            }
            return;
        }
        _toastHost.Child = new Border
        {
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(16, 9, 16, 9),
            Background = UiHelpers.Brush(240, 28, 27, 26),
            BorderBrush = UiHelpers.Brush(42, 255, 255, 255),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    UiHelpers.Icon(t.Icon, 13, new SolidColorBrush(Colors.White)),
                    new TextBlock { Text = t.Text, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = new SolidColorBrush(Colors.White) }
                }
            }
        };
        _toastHost.Visibility = Visibility.Visible;
        MotionHelper.AnimateToastShow(_toastHost);
    }

    private FrameworkElement BuildGuideOverlay()
    {
        var p = _store.Settings.CurrentPalette;
        var scrim = new Grid { Background = UiHelpers.Brush(102, 18, 12, 10) };
        scrim.PointerReleased += (_, e) => { if (ReferenceEquals(e.OriginalSource, scrim)) _store.IsGuideOpen = false; };

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(new TextBlock { Text = "永箔工作台使用指引", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        body.Children.Add(new TextBlock
        {
            Text = "任务中心与审稿：登录后实时同步任务列表与流转记录，支持查看真实设计稿预览、文件清单，以及提交审核通过或退回修改。",
            FontSize = 13,
            LineHeight = 20,
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new TextBlock
        {
            Text = "资产工作台与办公协同：在资产工作台选择本地目录即可分片高速直传，失败项支持单独重试；审批、人事、成本结算与经营看板均按当前账号权限实时同步。",
            FontSize = 13,
            LineHeight = 20,
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });

        var foot = new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 12, 0, 0),
            Margin = new Thickness(0, 4, 0, 0),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children =
                {
                    UiHelpers.PrimaryButton("进入任务中心", p, 12.5, () => { _store.IsGuideOpen = false; _store.OpenModule(OaModule.Tasks); }),
                    UiHelpers.QuietButton("关闭", p, 12.5, false, () => _store.IsGuideOpen = false)
                }
            }
        };
        body.Children.Add(foot);

        var card = UiHelpers.Card(body, p, new Thickness(22, 18, 22, 16), 18);
        card.Width = 540;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        scrim.Children.Add(card);
        return scrim;
    }

    private FrameworkElement BuildShortcutsOverlay()
    {
        var p = _store.Settings.CurrentPalette;
        var scrim = new Grid { Background = UiHelpers.Brush(102, 18, 12, 10) };
        scrim.PointerReleased += (_, e) => { if (ReferenceEquals(e.OriginalSource, scrim)) _store.IsShortcutsOpen = false; };

        var groups = new (string Name, (string Key, string Desc)[] Items)[]
        {
            ("导航与标签页", [
                ("Ctrl+K", "打开全局命令面板 / 跳转任务或模块"),
                ("Ctrl+Tab / Ctrl+Shift+Tab", "切换到下一个 / 上一个标签页"),
                ("Ctrl+W / 中键点击标签", "关闭当前或指定标签页"),
                ("中键点击队列任务", "在独立新标签页打开该任务"),
                ("Ctrl+1 ~ Ctrl+9", "快速切换工作台、查数、办事等模块")
            ]),
            ("审批与审稿", [
                ("审批页 ↑↓ / A / R", "切换单据 / 通过 / 退回重审"),
                ("Ctrl+Shift+B", "收起 / 展开左侧导航栏"),
                ("Ctrl+Shift+F", "专注模式（隐藏导航与任务队列）"),
                ("Ctrl+Enter", "在审稿备注框中记入意见"),
                ("Ctrl++ / Ctrl+- / Ctrl+0", "放大 / 缩小 / 重置全局界面缩放"),
                ("Ctrl+, / Ctrl+/", "打开偏好设置 / 快捷键速查"),
                ("Esc", "关闭弹窗、灯箱或退出专注模式")
            ])
        };

        var root = new StackPanel { Spacing = 16 };
        var top = new Grid();
        top.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                UiHelpers.Icon("keyboard", 18, UiHelpers.Brush(p.Accent)),
                new TextBlock { Text = "键盘快捷键", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) }
            }
        });
        var closeBtn = UiHelpers.QuietButton("关闭", p, 12, false, () => _store.IsShortcutsOpen = false);
        closeBtn.HorizontalAlignment = HorizontalAlignment.Right;
        top.Children.Add(closeBtn);
        root.Children.Add(top);

        var cols = new Grid { ColumnSpacing = 28 };
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < groups.Length; i++)
        {
            var g = groups[i];
            var col = new StackPanel { Spacing = 8 };
            col.Children.Add(new TextBlock { Text = g.Name, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Accent) });
            foreach (var (k, d) in g.Items)
            {
                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new TextBlock { Text = k, FontFamily = FontCatalog.MonospaceFont, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
                var desc = new TextBlock { Text = d, FontSize = 12, Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap };
                Grid.SetColumn(desc, 1);
                row.Children.Add(desc);
                col.Children.Add(row);
            }
            Grid.SetColumn(col, i);
            cols.Children.Add(col);
        }

        root.Children.Add(cols);
        var card = UiHelpers.Card(root, p, new Thickness(24, 20, 24, 22), 18);
        card.Width = 680;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        scrim.Children.Add(card);
        return scrim;
    }

    private FrameworkElement BuildConcealOverlay()
    {
        var p = _store.Settings.CurrentPalette;
        var bg = new Grid { Background = UiHelpers.Brush(p.Bg) };

        var body = new StackPanel { Spacing = 10 };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(UiHelpers.BrandMark(22));
        brand.Children.Add(new TextBlock { Text = "永箔工作台", FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
        body.Children.Add(brand);

        body.Children.Add(new TextBlock { Text = "窗口已收起", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        body.Children.Add(new TextBlock { Text = "上传队列和未发送的备注都还在。", FontSize = 13, Foreground = UiHelpers.Brush(p.Sub) });
        var wakeBtn = UiHelpers.PrimaryButton("回到工作台", p, 13, () => _store.IsConcealed = false);
        wakeBtn.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(wakeBtn);

        var card = UiHelpers.Card(body, p, new Thickness(22, 18, 22, 20), 16);
        card.Width = 400;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        bg.Children.Add(card);
        return bg;
    }
}

/// <summary>个人中心：点击左下角账号卡打开，展示个人资料、组织身份、工作概览与账号操作。</summary>
public sealed class PersonalCenterView : Grid
{
    public PersonalCenterView(WorkspaceStore store)
    {
        var p = store.Settings.CurrentPalette;
        var user = store.LiveSession?.User;
        var oa = store.LiveSession?.OaActor;

        Background = UiHelpers.Brush(106, 18, 12, 10);
        PointerReleased += (_, e) => { if (ReferenceEquals(e.OriginalSource, this)) store.CloseProfile(); };

        var body = new StackPanel { Spacing = 16 };

        // 顶部头像与姓名
        var head = new Grid { ColumnSpacing = 14 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var displayName = store.Settings.CurrentUserName;
        var initial = displayName.Length > 0 ? displayName[^1].ToString() : "员";
        head.Children.Add(UiHelpers.AvatarBadge(initial, 52, p));

        var nameCol = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        nameRow.Children.Add(new TextBlock
        {
            Text = displayName,
            FontSize = 19,
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        nameRow.Children.Add(UiHelpers.AnchorPill(store.Settings.CurrentUserDept, p, 10.5));
        nameCol.Children.Add(nameRow);

        var username = !string.IsNullOrWhiteSpace(user?.Username) ? user.Username : store.Settings.LastLoginUsername;
        nameCol.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(username) ? "永箔内部成员" : $"账号：{username}",
            FontSize = 12,
            Foreground = UiHelpers.Brush(p.Muted)
        });
        Grid.SetColumn(nameCol, 1);
        head.Children.Add(nameCol);

        var closeBtn = new Button
        {
            Content = UiHelpers.Icon("xmark", 12, UiHelpers.Brush(p.Sub)),
            Padding = new Thickness(7),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top
        };
        closeBtn.Click += (_, _) => store.CloseProfile();
        Grid.SetColumn(closeBtn, 2);
        head.Children.Add(closeBtn);
        body.Children.Add(head);

        // 工作概览三项统计
        var statsGrid = new Grid { ColumnSpacing = 10 };
        var stats = new (string Label, string Val, Action Jump)[]
        {
            ("当前任务", store.Tasks.Count.ToString(), () => { store.CloseProfile(); store.OpenModule(OaModule.Tasks); }),
            ("待办审批", store.Bills.Count(b => b.State == "待审批").ToString(), () => { store.CloseProfile(); store.OpenModule(OaModule.Approve); }),
            ("未读通知", store.UnreadNotificationCount.ToString(), () => { store.CloseProfile(); store.OpenModule(OaModule.Inbox); })
        };
        for (var i = 0; i < stats.Length; i++)
        {
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (label, val, jump) = stats[i];
            var inner = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            inner.Children.Add(new TextBlock { Text = val, FontFamily = FontCatalog.MonospaceFont, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Center });
            inner.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Center });
            var statBtn = new Button
            {
                Content = inner,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 10, 10, 10),
                CornerRadius = new CornerRadius(10),
                Background = UiHelpers.Brush(14, 128, 128, 128),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1)
            };
            statBtn.Click += (_, _) => jump();
            Grid.SetColumn(statBtn, i);
            statsGrid.Children.Add(statBtn);
        }
        body.Children.Add(statsGrid);

        // 个人资料详情卡片
        var roles = user?.Roles is { Count: > 0 } r1 ? r1 : (oa?.Roles ?? []);
        var mappedRoles = roles.Select(WorkspaceStore.MapRoleName).Distinct(StringComparer.Ordinal).ToList();
        var rolesText = mappedRoles.Count > 0 ? string.Join("、", mappedRoles) : store.Settings.CurrentUserDept;
        var empNo = oa?.EmployeeNo is > 0 ? $"YB-{oa.EmployeeNo}" : (user?.Id > 0 ? $"#{user.Id}" : "—");
        var dept = !string.IsNullOrWhiteSpace(user?.Department) ? user.Department : (oa?.Department ?? "—");
        var team = !string.IsNullOrWhiteSpace(user?.Team) ? user.Team : (oa?.Team ?? "—");
        var mobile = !string.IsNullOrWhiteSpace(user?.Mobile) ? user.Mobile : "—";
        var email = !string.IsNullOrWhiteSpace(user?.Email) ? user.Email : "—";

        var infoRows = new (string Label, string Val)[]
        {
            ("工号 / 编号", empNo),
            ("部门 / 团队", team != "—" && dept != "—" ? $"{dept} · {team}" : (dept != "—" ? dept : store.Settings.CurrentUserDept)),
            ("角色权限", rolesText),
            ("联系电话", mobile),
            ("电子邮箱", email)
        };

        var infoStack = new StackPanel { Spacing = 0 };
        for (var i = 0; i < infoRows.Length; i++)
        {
            var (label, val) = infoRows[i];
            var row = new Grid { Padding = new Thickness(12, 9, 12, 9) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            row.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
            var valTb = new TextBlock { Text = val, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(valTb, 1);
            row.Children.Add(valTb);

            infoStack.Children.Add(new Border
            {
                BorderBrush = i < infoRows.Length - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < infoRows.Length - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        body.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = UiHelpers.Brush(10, 128, 128, 128),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = infoStack
        });

        // 底部操作栏
        var foot = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        foot.Children.Add(UiHelpers.DangerButton("退出登录", p, 12.5, () => _ = store.LogoutAsync()));

        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        rightBtns.Children.Add(UiHelpers.QuietButton("偏好设置", p, 12.5, false, () => { store.CloseProfile(); store.OpenSettings(SettingsTab.Appearance); }));
        rightBtns.Children.Add(UiHelpers.PrimaryButton("刷新当前数据", p, 12.5, () =>
        {
            store.CloseProfile();
            _ = store.RefreshActiveModuleAsync();
            store.ShowToast("正在刷新当前页面数据...", "refresh");
        }));
        Grid.SetColumn(rightBtns, 2);
        foot.Children.Add(rightBtns);
        body.Children.Add(foot);

        var card = UiHelpers.Card(body, p, new Thickness(24, 20, 24, 20), 18);
        card.Width = 480;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(card);
    }
}

/// <summary>640px 命令面板（Ctrl+K）。</summary>
public sealed class CommandPaletteView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly TextBox _input;
    private readonly StackPanel _list = new() { Spacing = 2, Padding = new Thickness(8) };
    private readonly TextBlock _countText = new() { FontSize = 11 };
    private List<PaletteItem> _items = [];

    public CommandPaletteView(WorkspaceStore store)
    {
        _store = store;
        var p = _store.Settings.CurrentPalette;
        Background = UiHelpers.Brush(100, 18, 12, 10);
        PointerReleased += (_, e) => { if (ReferenceEquals(e.OriginalSource, this)) _store.ClosePalette(); };

        var root = new StackPanel();

        var topRow = new Grid { Padding = new Thickness(16, 12, 16, 12) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var mag = UiHelpers.Icon("search", 16, UiHelpers.Brush(p.Accent));
        mag.Margin = new Thickness(0, 0, 10, 0);
        topRow.Children.Add(mag);

        _input = new TextBox
        {
            PlaceholderText = "搜索已授权的模块、订单、任务、审批或同事…",
            Text = _store.PaletteQuery,
            FontSize = 15,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent)
        };
        var clearBrush = new SolidColorBrush(Colors.Transparent);
        _input.Resources["TextControlBorderBrush"] = clearBrush;
        _input.Resources["TextControlBorderBrushPointerOver"] = clearBrush;
        _input.Resources["TextControlBorderBrushFocused"] = clearBrush;
        _input.Resources["TextControlBackgroundFocused"] = clearBrush;
        _input.Resources["TextControlBackgroundPointerOver"] = clearBrush;
        _input.TextChanged += (_, _) =>
        {
            _store.PaletteQuery = _input.Text;
            _store.PaletteIndex = 0;
            RebuildItems();
        };
        _input.PreviewKeyDown += OnInputKeyDown;
        Grid.SetColumn(_input, 1);
        topRow.Children.Add(_input);

        var esc = UiHelpers.Keycap("Esc", p);
        Grid.SetColumn(esc, 2);
        topRow.Children.Add(esc);
        root.Children.Add(topRow);

        root.Children.Add(UiHelpers.HairlineHorizontal(p));
        root.Children.Add(new ScrollViewer { MaxHeight = 400, Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        root.Children.Add(UiHelpers.HairlineHorizontal(p));

        var foot = new Grid { Padding = new Thickness(14, 8, 14, 8) };
        foot.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "↑ ↓ 选择", FontSize = 11, Foreground = UiHelpers.Brush(p.Muted) },
                new TextBlock { Text = "Enter 打开", FontSize = 11, Foreground = UiHelpers.Brush(p.Muted) },
                new TextBlock { Text = "Esc 关闭", FontSize = 11, Foreground = UiHelpers.Brush(p.Muted) }
            }
        });
        _countText.Foreground = UiHelpers.Brush(p.Muted);
        _countText.HorizontalAlignment = HorizontalAlignment.Right;
        foot.Children.Add(_countText);
        root.Children.Add(foot);

        var card = UiHelpers.Card(root, p, new Thickness(0), 18);
        card.Width = 620;
        card.VerticalAlignment = VerticalAlignment.Top;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.Margin = new Thickness(0, 72, 0, 0);
        Children.Add(card);

        Loaded += (_, _) => { _input.Focus(FocusState.Programmatic); _input.SelectAll(); };
        RebuildItems();
    }

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape) { _store.ClosePalette(); e.Handled = true; return; }
        if (_items.Count == 0) return;
        if (e.Key == VirtualKey.Down)
        {
            _store.PaletteIndex = (_store.PaletteIndex + 1) % _items.Count;
            RebuildItems();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Up)
        {
            _store.PaletteIndex = (_store.PaletteIndex - 1 + _items.Count) % _items.Count;
            RebuildItems();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter)
        {
            var idx = Math.Clamp(_store.PaletteIndex, 0, _items.Count - 1);
            _items[idx].Action();
            e.Handled = true;
        }
    }

    private void RebuildItems()
    {
        var p = _store.Settings.CurrentPalette;
        _items = [];
        foreach (var raw in _store.BuildPaletteItems())
        {
            if (TryAdmitPaletteItem(raw, out var visible))
                _items.Add(visible);
        }
        if (_items.Count > 0 && _store.PaletteIndex >= _items.Count)
            _store.PaletteIndex = 0;
        _list.Children.Clear();
        _countText.Text = $"{_items.Count} 项";

        if (_items.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "没有匹配的任务或模块",
                FontSize = 13,
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(12, 16, 12, 16)
            });
            return;
        }

        string? lastSection = null;
        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (item.Section != lastSection)
            {
                lastSection = item.Section;
                _list.Children.Add(new TextBlock
                {
                    Text = item.Section,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Muted),
                    Margin = new Thickness(10, i == 0 ? 4 : 10, 10, 3)
                });
            }

            var selected = i == _store.PaletteIndex;
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(7),
                Background = selected ? UiHelpers.Brush(50, 255, 255, 255) : UiHelpers.Brush(p.AccentSoft),
                Child = UiHelpers.Icon(item.Icon, 13, selected ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(p.Accent))
            });

            var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textCol.Children.Add(new TextBlock
            {
                Text = item.Title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = selected ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrEmpty(item.Subtitle))
            {
                textCol.Children.Add(new TextBlock
                {
                    Text = item.Subtitle,
                    FontSize = 11,
                    Foreground = selected ? UiHelpers.Brush(215, 255, 255, 255) : UiHelpers.Brush(p.Muted),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            Grid.SetColumn(textCol, 1);
            row.Children.Add(textCol);

            if (!string.IsNullOrEmpty(item.Shortcut))
            {
                var sc = new TextBlock
                {
                    Text = item.Shortcut,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = 11,
                    Foreground = selected ? UiHelpers.Brush(220, 255, 255, 255) : UiHelpers.Brush(p.Muted),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(sc, 2);
                row.Children.Add(sc);
            }

            var btn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 6, 9, 6),
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(0),
                Background = selected ? UiHelpers.NavActiveGradient(p) : new SolidColorBrush(Colors.Transparent)
            };
            btn.Click += (_, _) => item.Action();
            _list.Children.Add(btn);
        }
    }

    private bool TryAdmitPaletteItem(PaletteItem item, out PaletteItem visible)
    {
        visible = item;
        if (item.Section == "页面")
        {
            var module = ResolvePaletteModule(item.Title);
            if (module is not OaModule mod) return true;
            if (!_store.CanAccessModule(mod)) return false;
            var descriptor = OaModuleCatalog.Get(mod);
            visible = item with
            {
                Title = descriptor.Title,
                Subtitle = string.IsNullOrEmpty(descriptor.Group) ? "首页" : descriptor.Group,
                Icon = descriptor.Icon
            };
            return true;
        }

        return CanSeeEntitySection(item.Section);
    }

    private bool CanSeeEntitySection(string section)
    {
        if (section.Contains("交稿", StringComparison.Ordinal))
            return CanSearch(AppGrantCodes.CustomDelivery, OaModule.Delivery);
        if (section.Contains("素材", StringComparison.Ordinal) || section.Contains("资产", StringComparison.Ordinal))
            return CanSearch(AppGrantCodes.MaterialLibrary, OaModule.Assets);
        if (section.Contains("任务", StringComparison.Ordinal))
            return CanSearch(AppGrantCodes.DesignTasks, OaModule.Tasks);
        if (section.Contains("审批", StringComparison.Ordinal) || section.Contains("单据", StringComparison.Ordinal))
            return CanSearch(AppGrantCodes.FinanceApproval, OaModule.Approve);
        if (section.Contains("同事", StringComparison.Ordinal) || section.Contains("人事", StringComparison.Ordinal) || section.Contains("人员", StringComparison.Ordinal))
            return CanSearch(AppGrantCodes.OrgManagement, OaModule.People);
        if (section.Contains("店铺", StringComparison.Ordinal))
            return _store.ShowShopScopeSelector
                && (CanSearch(AppGrantCodes.CommerceOrders, OaModule.Orders) || CanSearch(AppGrantCodes.ScmInventory, OaModule.Goods));
        if (section.Contains("采购", StringComparison.Ordinal) || section.Contains("供应链", StringComparison.Ordinal))
            return CanSearch(AppGrantCodes.ScmInventory, OaModule.Goods);
        if (section.Contains("订单", StringComparison.Ordinal))
            return CanSearch(AppGrantCodes.CommerceOrders, OaModule.Orders);
        return true;
    }

    private bool CanSearch(string appCode, OaModule module)
    {
        if (_store.HasAppAccess(appCode)) return true;
        return _store.Api.Transport.AuthMode == ApiAuthMode.DemoOffline && _store.CanAccessModule(module);
    }

    private static OaModule? ResolvePaletteModule(string title)
    {
        var exact = OaModuleCatalog.All.FirstOrDefault(m => string.Equals(m.Title, title, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact.Module;
        if (title.Contains("定制交稿", StringComparison.Ordinal)) return OaModule.Delivery;
        if (title.Contains("成品素材", StringComparison.Ordinal)
            || title.Contains("设计资产", StringComparison.Ordinal)
            || title.Contains("素材库", StringComparison.Ordinal))
            return OaModule.Assets;
        if (title.Contains("店铺对账", StringComparison.Ordinal) || title.Contains("对账与盈亏", StringComparison.Ordinal))
            return OaModule.Recon;
        return null;
    }
}

/// <summary>真实任务稿件全屏预览灯箱（绝不使用假图占位）。</summary>
public sealed class ArtworkLightboxView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly int _taskIndex;
    private readonly Border _posterHost = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _caption = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Center };

    public ArtworkLightboxView(WorkspaceStore store, LightboxState state)
    {
        _store = store;
        _taskIndex = state.TaskIndex;

        Background = UiHelpers.Brush(225, 14, 14, 16);
        PointerReleased += (_, e) => { if (ReferenceEquals(e.OriginalSource, this)) _store.CloseLightbox(); };

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var topBar = new Grid { Padding = new Thickness(20, 14, 20, 10) };
        topBar.Children.Add(_caption);

        var closeBtn = new Button
        {
            Content = UiHelpers.Icon("xmark", 14, new SolidColorBrush(Colors.White)),
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(8),
            CornerRadius = new CornerRadius(8),
            Background = UiHelpers.Brush(32, 255, 255, 255),
            BorderThickness = new Thickness(0)
        };
        closeBtn.Click += (_, _) => _store.CloseLightbox();
        topBar.Children.Add(closeBtn);
        Children.Add(topBar);

        Grid.SetRow(_posterHost, 1);
        Children.Add(_posterHost);

        Render();
    }

    private void Render()
    {
        if (_store.Tasks.Count == 0) return;
        var idx = Math.Clamp(_taskIndex, 0, _store.Tasks.Count - 1);
        var task = _store.Tasks[idx];
        _caption.Text = $"{task.Id} · {task.Title} · v{task.Version}";
        var remoteBytes = _store.GetTaskPreviewBytes(task.Id);

        FrameworkElement inner;
        if (remoteBytes is { Length: > 0 })
        {
            inner = UiHelpers.BuildRemoteImageOrFallback(remoteBytes, () => new Grid());
            if (inner is Image img) img.Stretch = Stretch.Uniform;
        }
        else
        {
            inner = new StackPanel
            {
                Spacing = 8,
                Padding = new Thickness(40, 32, 40, 32),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    UiHelpers.Icon("folder", 28, UiHelpers.Brush(180, 255, 255, 255)),
                    new TextBlock { Text = "该任务暂无可预览的远端设计稿图片", FontSize = 14, Foreground = new SolidColorBrush(Colors.White) }
                }
            };
        }

        _posterHost.Child = new Border
        {
            MaxHeight = 640,
            Margin = new Thickness(24, 8, 24, 24),
            CornerRadius = new CornerRadius(8),
            BorderBrush = UiHelpers.Brush(50, 255, 255, 255),
            BorderThickness = new Thickness(1),
            Child = inner
        };
    }
}

/// <summary>切换账号浮层（仅从设置页显式触发时显示）。</summary>
public sealed class LoginOverlayView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly TextBox _userBox;
    private readonly PasswordBox _passBox;
    private readonly Border _errorHost = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _errorText = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly Button _loginBtn;

    public LoginOverlayView(WorkspaceStore store)
    {
        _store = store;
        var p = _store.Settings.CurrentPalette;

        Background = UiHelpers.Brush(110, 18, 12, 10);
        PointerReleased += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this) && !_store.IsConnecting)
                _store.IsLoginOpen = false;
        };

        var body = new StackPanel { Spacing = 13 };

        var head = new Grid();
        var brandRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        brandRow.Children.Add(UiHelpers.BrandMark(28));
        brandRow.Children.Add(new TextBlock { Text = "切换永箔账号", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(brandRow);

        var closeBtn = new Button
        {
            Content = UiHelpers.Icon("xmark", 12, UiHelpers.Brush(p.Sub)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(6),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        closeBtn.Click += (_, _) => { if (!_store.IsConnecting) _store.IsLoginOpen = false; };
        head.Children.Add(closeBtn);
        body.Children.Add(head);

        _userBox = new TextBox
        {
            Header = "账号",
            PlaceholderText = "输入永箔工号或用户名",
            Text = _store.Settings.LastLoginUsername,
            FontSize = 13
        };
        body.Children.Add(_userBox);

        _passBox = new PasswordBox
        {
            Header = "密码",
            PlaceholderText = "请输入密码",
            FontSize = 13
        };
        _passBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                _ = SubmitLoginAsync();
                e.Handled = true;
            }
        };
        body.Children.Add(_passBox);

        _errorText.Foreground = UiHelpers.Brush(p.Bad);
        _errorHost.Background = UiHelpers.Brush(p.BadBg);
        _errorHost.CornerRadius = new CornerRadius(8);
        _errorHost.Padding = new Thickness(12, 8, 12, 8);
        _errorHost.Child = _errorText;
        body.Children.Add(_errorHost);

        var foot = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        foot.Children.Add(UiHelpers.GhostButton("取消", p, 12, () => { if (!_store.IsConnecting) _store.IsLoginOpen = false; }));

        _loginBtn = UiHelpers.PrimaryButton("确认切换", p, 12.5, () => _ = SubmitLoginAsync());
        Grid.SetColumn(_loginBtn, 2);
        foot.Children.Add(_loginBtn);
        body.Children.Add(foot);

        var card = UiHelpers.Card(body, p, new Thickness(22, 18, 22, 18), 16);
        card.Width = 420;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(card);

        RefreshStatus();
        Loaded += (_, _) => _passBox.Focus(FocusState.Programmatic);
    }

    public void RefreshStatus()
    {
        var busy = _store.IsConnecting;
        _loginBtn.IsEnabled = !busy;
        _userBox.IsEnabled = !busy;
        _passBox.IsEnabled = !busy;
        if (_loginBtn.Content is TextBlock tb)
            tb.Text = busy ? "正在验证..." : "确认切换";

        var err = _store.LoginErrorMessage;
        if (!string.IsNullOrWhiteSpace(err))
        {
            _errorText.Text = err;
            _errorHost.Visibility = Visibility.Visible;
        }
        else
        {
            _errorHost.Visibility = Visibility.Collapsed;
        }
    }

    private async Task SubmitLoginAsync()
    {
        var baseUrl = string.IsNullOrWhiteSpace(_store.Settings.ApiBaseUrl) ? "https://oa.yongbo.cloud" : _store.Settings.ApiBaseUrl;
        var mode = _store.Settings.ApiAuthMode == ApiAuthMode.MainBearer ? ApiAuthMode.MainBearer : ApiAuthMode.UnifiedOaCookie;
        var ok = await _store.LoginToServerAsync(baseUrl, mode, _userBox.Text, _passBox.Password);
        if (ok) _passBox.Password = "";
    }
}
