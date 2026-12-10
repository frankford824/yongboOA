using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;
public sealed partial class PersonnelView : Grid
{
    private readonly WorkspaceStore store;
    private PeopleClient Api => store.Api.People;
    private ThemePalette P => store.Settings.CurrentPalette;
    private double S(double size) => store.Settings.ScaleUi(size);

    // 左侧视角：组织架构 / 店铺责任 / 外包与定级
    private string leftMode = "org"; // "org" | "shop" | "outsource"
    private bool CanManageOutsourceGrading =>
        store.IsProfileAdmin || store.IsWorkbenchAdmin || store.CanManageAppGrants;
    private readonly TextBox outsourceSearchBox = new() { PlaceholderText = "搜索姓名、编号或职级…" };
    private StackPanel outsourceModeHeader = null!;
    private Border outsourceFilterHost = null!;
    private List<AssetWorkbenchProfileDto> outsourceProfiles = [];
    private AssetWorkbenchProfileDto? selectedOutsource;
    private CancellationTokenSource? outsourceRequest;
    private CancellationTokenSource? outsourceSearchWait;
    private int outsourceGeneration;
    private bool outsourceLoading;
    private Button? outsourceBack;
    private AppGrantEditorControl? personGrantEditor;
    private AppGrantEditorControl? outsourceGrantEditor;
    private readonly HashSet<long> expandedDepts = [];
    private readonly HashSet<string> expandedPlatforms = new(StringComparer.OrdinalIgnoreCase);
    private bool orgExpandInitialized;
    private string? selectedShopId;
    private string shopSearchText = "";
    private List<OaPersonDto>? allRosterCache;
    private DateTimeOffset allRosterCacheAt;
    private List<OaShopRecord> shopDirectory = [];
    private Dictionary<string, List<(OaPersonDto Person, OaPersonTermDto Term)>> shopActiveOwners = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<(OaPersonDto Person, OaPersonTermDto Term)>> shopPastOwners = new(StringComparer.OrdinalIgnoreCase);
    private bool shopDirectoryLoaded;
    private bool shopDirectoryLoading;

    private readonly StackPanel organizations = new()
    {
        Spacing = 2,
        Padding = new Thickness(8, 4, 10, 12)
    };
    private readonly Border orgFooterHost = new()
    {
        Padding = new Thickness(12, 10, 12, 12),
        BorderThickness = new Thickness(0, 1, 0, 0),
        Visibility = Visibility.Collapsed
    };
    private readonly StackPanel orgFooter = new() { Spacing = 6 };
    private readonly StackPanel rows = new() { Spacing = 0, Padding = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel detail = new() { Spacing = 16, Padding = new Thickness(26, 20, 26, 28) };
    private readonly Grid columns = new();
    private readonly TextBlock scopeSummary = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly TextBlock pageInfo = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel completenessStrip = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Visibility = Visibility.Collapsed
    };
    private readonly StackPanel accountScopeStrip = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 4
    };
    private readonly TextBlock notice = new()
    {
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Border noticeBanner = new()
    {
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(14, 9, 10, 9),
        BorderThickness = new Thickness(1),
        Margin = new Thickness(0, 12, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        MaxWidth = 560,
        Visibility = Visibility.Collapsed
    };
    private readonly StackPanel headerBusyHost = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Collapsed
    };
    private readonly ProgressRing busyRing = new()
    {
        Width = 14,
        Height = 14,
        IsActive = false
    };
    private readonly TextBlock busyText = new()
    {
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBox search = new() { PlaceholderText = "搜索姓名或工号..." };
    private readonly TextBox shopSearchBox = new() { PlaceholderText = "筛选店铺名或 ID..." };

    private Button previous = null!, next = null!;
    private Button? resetFiltersBtn;
    private ThemedSelect hrFilterSelect = null!, empFilterSelect = null!, sortFilterSelect = null!;
    private bool syncingFilters;
    private FrameworkElement rosterPane = null!, orgPane = null!, detailPane = null!;
    private Border orgFilterHost = null!;
    private ThemedSelect orgFilterSelect = null!;
    private Button allOrgBtn = null!;
    private TextBlock allOrgCountTb = null!;
    private Button? manageOrgBtn, toggleExpandAllBtn;
    private StackPanel orgModeHeader = null!, shopModeHeader = null!;
    private Border leftModeSwitcherHost = null!;
    private Border rosterFilterTopHost = null!;
    private Border rosterPagerHost = null!;
    private bool syncingOrg, busy, active;
    private CancellationTokenSource lifetime = new();
    private CancellationTokenSource? listRequest, detailRequest;
    private ContentDialog? dialog;
    private SessionBootstrapSnapshot? identity;
    private OaPersonDto? selected;
    private List<OrgNode> nodes = [];
    private readonly Dictionary<string, string> shopLabels = new(StringComparer.OrdinalIgnoreCase);
    private string detailSection = "档案";
    private CancellationTokenSource? pendingSearch;
    private long selectedDetailId;
    private int lastTotalCount;
    private bool initialAccountScopeApplied;
    private RosterQuery Query { get => store.PersonnelQuery; set => store.PersonnelQuery = value; }
    private bool Current => active && store.IsLiveConnected && identity != null && ReferenceEquals(identity, store.LiveSession);
    private bool DirectoryAdmin => Manager && (identity?.User.FrontendAccess?.Actions.Contains("access.manage") == true || identity?.User.FrontendAccess?.IsSuperAdmin == true);

    private int orgGeneration;
    private Button addAccount = null!;
    private Button sheetBtn = null!;
    private Button? back;
    private string? readbackReceipt;
    private bool Manager => Current && identity!.OaActor?.HasAction("people.manage") == true;

    private static readonly Dictionary<string, string> HrStates = new()
    {
        ["active"] = "在职",
        ["probation"] = "试用",
        ["regular"] = "正式",
        ["leaving"] = "待离职",
        ["left"] = "已离职",
        ["disabled"] = "已停用"
    };
    private static readonly Dictionary<string, string> AccountStates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["active"] = "正常",
        ["enabled"] = "正常",
        ["disabled"] = "已停用",
        ["inactive"] = "已停用"
    };
    private static readonly Dictionary<string, string> RoleLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["super_admin"] = "超级管理员",
        ["superadmin"] = "超级管理员",
        ["admin"] = "管理员",
        ["operator"] = "运营",
        ["operations"] = "运营",
        ["designer"] = "设计师",
        ["design"] = "设计师",
        ["member"] = "成员",
        ["staff"] = "成员",
        ["finance"] = "财务",
        ["hr"] = "人事",
        ["warehouse"] = "云仓",
        ["purchase"] = "采购"
    };
    private static readonly Dictionary<string, string> Employment = new()
    {
        ["full_time"] = "全职",
        ["part_time"] = "兼职",
        ["outsourced"] = "外包"
    };

    private static string Show(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s;
    private static string Label(Dictionary<string, string> pairs, string? key) => key != null && pairs.TryGetValue(key, out var s) ? s : Show(key);
    private static bool IsDisabledAccount(OaPersonDto p)
        => string.Equals(p.Status, "disabled", StringComparison.OrdinalIgnoreCase)
        || string.Equals(p.Status, "inactive", StringComparison.OrdinalIgnoreCase)
        || string.Equals(p.HrStatus, "disabled", StringComparison.OrdinalIgnoreCase)
        || string.Equals(p.HrStatus, "left", StringComparison.OrdinalIgnoreCase);

    private static List<string> MapRoleList(IEnumerable<string>? roles)
    {
        if (roles == null) return [];
        return roles
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => RoleLabels.TryGetValue(r.Trim(), out var zh) ? zh : r.Trim())
            .Distinct()
            .ToList();
    }
    private static string Today => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd");

    private TextBlock Text(string value, double size = 13, bool bold = false, bool muted = false) => new()
    {
        Text = value,
        FontSize = S(size),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = UiHelpers.Brush(muted ? P.Muted : P.Fg),
        TextWrapping = TextWrapping.Wrap
    };
    private TextBlock Eyebrow(string value) => new()
    {
        Text = value,
        FontSize = S(11.5),
        FontWeight = FontWeights.SemiBold,
        Foreground = UiHelpers.Brush(P.Muted),
        CharacterSpacing = 40
    };
    private static StackPanel Stack(double spacing = 8) => new() { Spacing = spacing };
    private static StackPanel Row(double spacing = 6) => new() { Orientation = Orientation.Horizontal, Spacing = spacing };
    private Button ActionButton(string title, Action click, bool primary = false, bool danger = false)
    {
        if (primary) return UiHelpers.PrimaryButton(title, P, S(12.5), click);
        if (danger) return UiHelpers.DangerButton(title, P, S(12.5), click);
        return UiHelpers.QuietButton(title, P, S(12.5), false, click);
    }

    private static ScrollViewer Scroll(UIElement el) => new()
    {
        Content = el,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    private void ApplyFlatRowHoverResources(Button btn, bool activeRow)
    {
        var p = P;
        var hoverBg = activeRow
            ? UiHelpers.Brush(p.AccentSoft)
            : (p.IsDark ? UiHelpers.Brush(14, 255, 255, 255) : UiHelpers.Brush(10, 0, 0, 0));
        var pressedBg = activeRow
            ? UiHelpers.Brush(p.AccentSoft)
            : (p.IsDark ? UiHelpers.Brush(22, 255, 255, 255) : UiHelpers.Brush(18, 0, 0, 0));
        var transparent = new SolidColorBrush(Colors.Transparent);

        btn.Resources["ButtonBackgroundPointerOver"] = hoverBg;
        btn.Resources["ButtonBackgroundPressed"] = pressedBg;
        btn.Resources["ButtonBorderBrushPointerOver"] = transparent;
        btn.Resources["ButtonBorderBrushPressed"] = transparent;
        btn.Resources["ButtonForegroundPointerOver"] = UiHelpers.Brush(activeRow ? p.AccentFg : p.Fg);
        btn.Resources["ButtonForegroundPressed"] = UiHelpers.Brush(activeRow ? p.AccentFg : p.Fg);
    }

    private Border MakeRoleBadge(string label, bool isDeptLeader)
    {
        var p = P;
        var fg = isDeptLeader ? p.Gold : p.AccentFg;
        var bg = isDeptLeader
            ? UiHelpers.Brush(p.IsDark ? (byte)34 : (byte)28, p.Gold.R, p.Gold.G, p.Gold.B)
            : UiHelpers.Brush(p.AccentSoft);
        var border = isDeptLeader
            ? UiHelpers.Brush(p.IsDark ? (byte)96 : (byte)80, p.Gold.R, p.Gold.G, p.Gold.B)
            : UiHelpers.Brush(p.AccentLine);
        return new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            Background = bg,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = label,
                FontSize = S(10.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(fg)
            }
        };
    }

    // 关键修复 #4：busy 状态内联在固定高度的顶栏中，绝不增减布局行，页面零抖动
    private void SetBusy(bool isBusy, string? message = null)
    {
        busy = isBusy;
        bool show = isBusy && !string.IsNullOrWhiteSpace(message);
        busyRing.IsActive = show;
        busyText.Text = message ?? "";
        headerBusyHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        UpdateCommandStates();
    }

    private void HideBusyIndicatorWhileDialogOpen()
    {
        busyRing.IsActive = false;
        headerBusyHost.Visibility = Visibility.Collapsed;
    }

    private void UpdateCommandStates()
    {
        var enabled = Manager && !busy;
        if (addAccount != null) addAccount.IsEnabled = enabled;
        if (sheetBtn != null) sheetBtn.IsEnabled = enabled;
        if (manageOrgBtn != null) manageOrgBtn.IsEnabled = enabled;
    }

    public PersonnelView(WorkspaceStore workspace)
    {
        store = workspace;
        var p = P;
        RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        Background = UiHelpers.Brush(p.Main);
        // 仅两行固定结构：顶部命令栏 + 主工作区（提示条改为浮层，杜绝页面跳动）
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

        // 1. 顶部一体化命令栏
        var headerBar = new Border
        {
            Padding = new Thickness(22, 11, 22, 11),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Background = UiHelpers.Brush(p.Main)
        };
        var headerGrid = new Grid { ColumnSpacing = 12 };
        headerGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var leftHead = Row(10);
        leftHead.VerticalAlignment = VerticalAlignment.Center;
        var titleTb = Text("人员与组织", 19, true);
        titleTb.VerticalAlignment = VerticalAlignment.Center;
        leftHead.Children.Add(titleTb);
        leftHead.Children.Add(BuildTopModeSwitcher());

        scopeSummary.FontSize = S(12.5);
        scopeSummary.Foreground = UiHelpers.Brush(p.Muted);
        scopeSummary.Text = "全部可见";
        leftHead.Children.Add(scopeSummary);

        busyText.FontSize = S(12);
        busyText.Foreground = UiHelpers.Brush(p.Muted);
        headerBusyHost.Children.Add(busyRing);
        headerBusyHost.Children.Add(busyText);
        leftHead.Children.Add(headerBusyHost);
        headerGrid.Children.Add(leftHead);

        var rightActions = Row(8);
        rightActions.VerticalAlignment = VerticalAlignment.Center;

        sheetBtn = UiHelpers.QuietButton("导入 / 导出", p, S(12.5), false);
        var sheetMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        SheetAction("导出 Excel 花名册", ExportRoster, "正在导出花名册…");
        SheetAction("从 Excel 导入变更", ImportRoster, "正在准备导入花名册…");
        void SheetAction(string label, Func<Task> fn, string pending)
        {
            var entry = new MenuFlyoutItem { Text = label };
            entry.Click += (_, _) => Run(fn, pending);
            sheetMenu.Items.Add(entry);
        }
        sheetBtn.Flyout = sheetMenu;
        rightActions.Children.Add(sheetBtn);

        addAccount = UiHelpers.PrimaryButton("+ 新增人员", p, S(12.5), () => Run(NewAccount, "正在读取部门与小组…"));
        rightActions.Children.Add(addAccount);

        presetManageBtn = UiHelpers.QuietButton("权限装配包", p, S(12.5), false, () => Run(OpenProvisionPresetsDialogAsync, "正在读取岗位权限装配包…"));
        presetManageBtn.Visibility = Visibility.Collapsed;
        rightActions.Children.Add(presetManageBtn);

        newOnboardingBtn = UiHelpers.PrimaryButton("+ 发起入职", p, S(12.5), () => Run(OpenCreateOnboardingDialogAsync, "正在准备发起入职…"));
        newOnboardingBtn.Visibility = Visibility.Collapsed;
        rightActions.Children.Add(newOnboardingBtn);

        Grid.SetColumn(rightActions, 1);
        headerGrid.Children.Add(rightActions);
        headerBar.Child = headerGrid;
        Children.Add(headerBar);

        // 2. 三段式建筑分栏（在职花名册） + 入职办理专属工作台
        for (int i = 0; i < 3; i++)
            columns.ColumnDefinitions.Add(new());
        Grid.SetRow(columns, 1);
        Children.Add(columns);

        var obWorkspace = BuildOnboardingWorkspace();
        Grid.SetRow(obWorkspace, 1);
        Children.Add(obWorkspace);

        orgPane = BuildLeftRailPane();
        rosterPane = BuildListPane();
        detailPane = BuildDetailPane();

        columns.Children.Add(orgPane);
        Grid.SetColumn(rosterPane, 1);
        columns.Children.Add(rosterPane);
        Grid.SetColumn(detailPane, 2);
        columns.Children.Add(detailPane);

        // 浮动状态提示条（叠加在主区域顶部，绝不挤压页面导致抖动）
        notice.FontSize = S(12.5);
        notice.Foreground = UiHelpers.Brush(p.Fg);
        noticeBanner.Background = UiHelpers.Brush(p.Card);
        noticeBanner.BorderBrush = UiHelpers.Brush(p.LineStrong);
        var noticeRow = new Grid { ColumnSpacing = 10 };
        noticeRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        noticeRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        noticeRow.Children.Add(notice);
        var dismissNotice = UiHelpers.GhostButton("×", p, S(14), () => notice.Text = "");
        dismissNotice.Padding = new Thickness(6, 0, 6, 0);
        dismissNotice.MinHeight = 22;
        dismissNotice.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(dismissNotice, 1);
        noticeRow.Children.Add(dismissNotice);
        noticeBanner.Child = noticeRow;
        notice.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            noticeBanner.Visibility = string.IsNullOrWhiteSpace(notice.Text) ? Visibility.Collapsed : Visibility.Visible;
        });
        Grid.SetRow(noticeBanner, 1);
        Children.Add(noticeBanner);

        Loaded += (_, _) =>
        {
            active = true;
            identity = store.LiveSession;
            if (lifetime.IsCancellationRequested)
            {
                lifetime.Dispose();
                lifetime = new();
            }
            // 默认聚焦在职人员，与停用账号清晰分界
            if (!initialAccountScopeApplied)
            {
                initialAccountScopeApplied = true;
                if (string.IsNullOrEmpty(Query.AccountStatus) && string.IsNullOrEmpty(Query.HrStatus))
                    Query = Query with { AccountStatus = "active" };
            }
            RenderAccountScopeTabs();
            Reload();
            if (!onboardingLoadedOnce)
                _ = RefreshOnboardingWorkspaceAsync();
        };
        Unloaded += (_, _) =>
        {
            active = false;
            try { lifetime.Cancel(); lifetime.Dispose(); } catch { }
            try { listRequest?.Cancel(); listRequest?.Dispose(); listRequest = null; } catch { }
            try { detailRequest?.Cancel(); detailRequest?.Dispose(); detailRequest = null; } catch { }
            try { pendingSearch?.Cancel(); pendingSearch?.Dispose(); pendingSearch = null; } catch { }
            try { outsourceSearchWait?.Cancel(); outsourceSearchWait = null; } catch { }
            try { outsourceRequest?.Cancel(); outsourceRequest?.Dispose(); outsourceRequest = null; } catch { }
            outsourceGeneration++;
            dialog?.Hide();
        };
        SizeChanged += (_, _) => LayoutPanes();
    }

    // 左侧双视角导轨：组织架构（可展开/收起 + 负责人标注） / 店铺责任（电商平台-店铺-运营映射）
    private FrameworkElement BuildLeftRailPane()
    {
        var p = P;
        var grid = new Grid();
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var topStack = Stack(8);
        topStack.Padding = new Thickness(12, 12, 12, 6);

        // 双视角切换胶囊：组织架构 | 店铺责任
        leftModeSwitcherHost = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(3),
            Background = p.IsDark ? UiHelpers.Brush(14, 255, 255, 255) : UiHelpers.Brush(10, 0, 0, 0),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1)
        };
        RenderLeftModeSwitcher();
        topStack.Children.Add(leftModeSwitcherHost);

        // 组织视角头部
        orgModeHeader = Stack(6);
        var orgTools = new Grid { ColumnSpacing = 4 };
        orgTools.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        orgTools.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        orgTools.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var title = Eyebrow("部门与小组");
        title.VerticalAlignment = VerticalAlignment.Center;
        orgTools.Children.Add(title);

        toggleExpandAllBtn = UiHelpers.GhostButton("展开", p, S(11.5), ToggleExpandAllDepts);
        toggleExpandAllBtn.Padding = new Thickness(6, 2, 6, 2);
        toggleExpandAllBtn.MinHeight = 24;
        Grid.SetColumn(toggleExpandAllBtn, 1);
        orgTools.Children.Add(toggleExpandAllBtn);

        manageOrgBtn = UiHelpers.GhostButton("管理", p, S(11.5), () => Run(ManageOrg));
        manageOrgBtn.Padding = new Thickness(6, 2, 6, 2);
        manageOrgBtn.MinHeight = 24;
        Grid.SetColumn(manageOrgBtn, 2);
        orgTools.Children.Add(manageOrgBtn);
        orgModeHeader.Children.Add(orgTools);

        allOrgCountTb = new TextBlock
        {
            Text = "",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center
        };
        allOrgBtn = MakeOrgLeafButton("全部可见人员", null, Query.Department == null && Query.Team == null, false, () => SelectOrg(null), allOrgCountTb);
        orgModeHeader.Children.Add(allOrgBtn);
        topStack.Children.Add(orgModeHeader);

        // 店铺视角头部
        shopModeHeader = Stack(6);
        shopModeHeader.Visibility = Visibility.Collapsed;
        shopModeHeader.Children.Add(Eyebrow("按平台与店铺查看负责人"));
        shopSearchBox.FontSize = S(12.5);
        shopSearchBox.TextChanged += (_, _) =>
        {
            shopSearchText = shopSearchBox.Text.Trim();
            if (leftMode == "shop")
                RenderShopTree();
        };
        shopModeHeader.Children.Add(shopSearchBox);
        topStack.Children.Add(shopModeHeader);

        outsourceModeHeader = Stack(6);
        outsourceModeHeader.Visibility = Visibility.Collapsed;
        outsourceModeHeader.Children.Add(Eyebrow("外包与计件定级"));
        outsourceModeHeader.Children.Add(Text("全职与外包设计师的定级、结算可见性和工作台应用。", 11.5, false, true));
        topStack.Children.Add(outsourceModeHeader);

        grid.Children.Add(topStack);

        var treeScroll = Scroll(organizations);
        Grid.SetRow(treeScroll, 1);
        grid.Children.Add(treeScroll);

        orgFooterHost.BorderBrush = UiHelpers.Brush(p.Line);
        orgFooterHost.Background = UiHelpers.Brush(p.Feed);
        orgFooterHost.Child = orgFooter;
        Grid.SetRow(orgFooterHost, 2);
        grid.Children.Add(orgFooterHost);

        return new Border
        {
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = grid
        };
    }

    private void RenderLeftModeSwitcher()
    {
        var p = P;
        bool showOutsource = CanManageOutsourceGrading;
        if (leftMode == "outsource" && !showOutsource)
            leftMode = "org";
        var g = new Grid { ColumnSpacing = 3 };
        int tabCount = showOutsource ? 3 : 2;
        for (int i = 0; i < tabCount; i++)
            g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        Button MakeTab(string mode, string label, int column)
        {
            bool on = leftMode == mode;
            var btn = new Button
            {
                Content = new TextBlock
                {
                    Text = label,
                    FontSize = S(showOutsource ? 11.5 : 12),
                    FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = UiHelpers.Brush(on ? p.Fg : p.Muted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(showOutsource ? 2 : 6, 5, showOutsource ? 2 : 6, 5),
                MinHeight = 28,
                CornerRadius = new CornerRadius(6),
                Background = on ? UiHelpers.Brush(p.Card) : new SolidColorBrush(Colors.Transparent),
                BorderBrush = on ? UiHelpers.Brush(p.LineStrong) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(on ? 1 : 0)
            };
            ApplyFlatRowHoverResources(btn, false);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);
            btn.Click += (_, _) => SwitchLeftMode(mode);
            Grid.SetColumn(btn, column);
            return btn;
        }

        g.Children.Add(MakeTab("org", "组织架构", 0));
        g.Children.Add(MakeTab("shop", "店铺责任", 1));
        if (showOutsource)
            g.Children.Add(MakeTab("outsource", "外包与定级", 2));
        leftModeSwitcherHost.Child = g;
    }

    private void SyncLeftModeHeaders()
    {
        orgModeHeader.Visibility = leftMode == "org" ? Visibility.Visible : Visibility.Collapsed;
        shopModeHeader.Visibility = leftMode == "shop" ? Visibility.Visible : Visibility.Collapsed;
        outsourceModeHeader.Visibility = leftMode == "outsource" ? Visibility.Visible : Visibility.Collapsed;
        if (rosterFilterTopHost != null)
            rosterFilterTopHost.Visibility = leftMode == "org" ? Visibility.Visible : Visibility.Collapsed;
        if (outsourceFilterHost != null)
            outsourceFilterHost.Visibility = leftMode == "outsource" ? Visibility.Visible : Visibility.Collapsed;
        if (rosterPagerHost != null)
            rosterPagerHost.Visibility = leftMode == "org" ? Visibility.Visible : Visibility.Collapsed;
        if (leftMode != "org")
            orgFooterHost.Visibility = Visibility.Collapsed;
    }

    private void SwitchLeftMode(string mode)
    {
        if (leftMode == mode) return;
        if (mode == "outsource" && !CanManageOutsourceGrading) return;
        if (!Manager && mode != "outsource")
        {
            notice.Text = "当前账号缺少 OA 人事管理授权，可在「外包与定级」中维护档案与应用开关。";
            return;
        }
        bool leavingOutsource = leftMode == "outsource";
        if (leavingOutsource)
        {
            outsourceGeneration++;
            try { outsourceRequest?.Cancel(); } catch { }
        }
        leftMode = mode;
        RenderLeftModeSwitcher();
        SyncLeftModeHeaders();

        if (mode == "org")
        {
            RenderOrganizations();
            UpdateScopeSummary();
            _ = LoadRoster();
            if (leavingOutsource)
            {
                if (store.SelectedPersonId is long id)
                    _ = LoadPerson(id);
                else
                    RenderDetail();
            }
        }
        else if (mode == "shop")
        {
            if (leavingOutsource)
            {
                selectedOutsource = null;
                detail.Children.Clear();
            }
            RenderShopTree();
            _ = LoadShopMembersView();
        }
        else
        {
            try { listRequest?.Cancel(); } catch { }
            try { detailRequest?.Cancel(); } catch { }
            outsourceProfiles = [];
            selectedOutsource = null;
            RenderOutsourceRailHint();
            UpdateScopeSummary();
            _ = LoadOutsourceProfilesAsync();
        }
    }

    private void ToggleExpandAllDepts()
    {
        var deptsWithTeams = nodes.Where(n => n.Kind == "team").Select(n => n.DepartmentId).Distinct().ToList();
        if (deptsWithTeams.Count == 0) return;
        bool allOpen = deptsWithTeams.All(expandedDepts.Contains);
        if (allOpen)
            expandedDepts.Clear();
        else
            foreach (var d in deptsWithTeams) expandedDepts.Add(d);
        RenderOrganizations();
    }

    private FrameworkElement MakeDeptRow(OrgNode dept, bool hasTeams, bool isExpanded, bool chosen)
    {
        var p = P;
        var container = new Border
        {
            CornerRadius = new CornerRadius(7),
            Background = chosen ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent)
        };
        var rowGrid = new Grid { ColumnSpacing = 2 };
        rowGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        // 左侧独立展开/收起按钮（真正可点击打开、收起！）
        if (hasTeams)
        {
            var chevronBtn = new Button
            {
                Content = new TextBlock
                {
                    Text = isExpanded ? "▾" : "▸",
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(chosen ? p.AccentFg : p.Muted),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                },
                Width = 24,
                MinHeight = 30,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center
            };
            ApplyFlatRowHoverResources(chevronBtn, chosen);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(chevronBtn, (isExpanded ? "收起 " : "展开 ") + dept.Name);
            ToolTipService.SetToolTip(chevronBtn, isExpanded ? "收起下级小组" : "展开下级小组");
            chevronBtn.Click += (_, _) =>
            {
                if (!expandedDepts.Add(dept.Id))
                    expandedDepts.Remove(dept.Id);
                RenderOrganizations();
            };
            rowGrid.Children.Add(chevronBtn);
        }
        else
        {
            rowGrid.Children.Add(new Border { Width = 24 });
        }

        // 右侧部门主按钮（含左侧激活竖条 + 部门名 + 负责人副标）
        var contentGrid = new Grid { ColumnSpacing = 7 };
        contentGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        var indicator = new Border
        {
            Width = 3,
            Height = 14,
            CornerRadius = new CornerRadius(1.5),
            Background = chosen ? UiHelpers.Brush(p.Accent) : new SolidColorBrush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center
        };
        contentGrid.Children.Add(indicator);

        var textCol = Stack(1);
        textCol.VerticalAlignment = VerticalAlignment.Center;
        textCol.Children.Add(new TextBlock
        {
            Text = dept.Name,
            FontSize = S(13),
            FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = UiHelpers.Brush(chosen ? p.AccentFg : p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrWhiteSpace(dept.ManagerName))
        {
            textCol.Children.Add(new TextBlock
            {
                Text = "负责：" + dept.ManagerName,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(chosen ? p.AccentFg : p.Muted),
                Opacity = chosen ? 0.85 : 1.0,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        Grid.SetColumn(textCol, 1);
        contentGrid.Children.Add(textCol);

        var mainBtn = new Button
        {
            Content = contentGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(2, 6, 8, 6),
            MinHeight = 32,
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        ApplyFlatRowHoverResources(mainBtn, chosen);
        ToolTipService.SetToolTip(mainBtn, string.IsNullOrWhiteSpace(dept.ManagerName) ? dept.Name : $"{dept.Name} · 负责人：{dept.ManagerName}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(mainBtn, dept.Name);
        mainBtn.Click += (_, _) =>
        {
            if (hasTeams)
            {
                if (Query.Department == dept.Id && Query.Team == null)
                {
                    if (!expandedDepts.Add(dept.Id))
                        expandedDepts.Remove(dept.Id);
                    RenderOrganizations();
                    return;
                }
                expandedDepts.Add(dept.Id);
            }
            SelectOrg(dept);
        };
        Grid.SetColumn(mainBtn, 1);
        rowGrid.Children.Add(mainBtn);

        container.Child = rowGrid;
        return container;
    }

    private Button MakeOrgLeafButton(string name, string? managerName, bool chosen, bool indented, Action onClick, FrameworkElement? trailing = null)
    {
        var p = P;
        var rowGrid = new Grid { ColumnSpacing = 7 };
        rowGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        if (trailing != null)
            rowGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var indicator = new Border
        {
            Width = 3,
            Height = 14,
            CornerRadius = new CornerRadius(1.5),
            Background = chosen ? UiHelpers.Brush(p.Accent) : new SolidColorBrush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center
        };
        rowGrid.Children.Add(indicator);

        var textCol = Stack(1);
        textCol.VerticalAlignment = VerticalAlignment.Center;
        textCol.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = S(indented ? 12.5 : 13),
            FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = UiHelpers.Brush(chosen ? p.AccentFg : (indented ? p.Sub : p.Fg)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrWhiteSpace(managerName))
        {
            textCol.Children.Add(new TextBlock
            {
                Text = "组长：" + managerName,
                FontSize = S(10.5),
                Foreground = UiHelpers.Brush(chosen ? p.AccentFg : p.Muted),
                Opacity = chosen ? 0.85 : 1.0,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        Grid.SetColumn(textCol, 1);
        rowGrid.Children.Add(textCol);

        if (trailing != null)
        {
            Grid.SetColumn(trailing, 2);
            rowGrid.Children.Add(trailing);
        }

        var btn = new Button
        {
            Content = rowGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(indented ? 26 : 10, 6, 8, 6),
            MinHeight = 30,
            CornerRadius = new CornerRadius(7),
            Background = chosen ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        ApplyFlatRowHoverResources(btn, chosen);
        ToolTipService.SetToolTip(btn, string.IsNullOrWhiteSpace(managerName) ? name : $"{name} · 负责人：{managerName}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, name);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private FrameworkElement BuildListPane()
    {
        var p = P;
        var grid = new Grid();
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var topArea = Stack(8);
        topArea.Padding = new Thickness(14, 12, 14, 10);

        search.FontSize = S(13);
        search.Text = Query.Search;
        search.TextChanged += async (_, _) =>
        {
            pendingSearch?.Cancel();
            using var wait = new CancellationTokenSource();
            pendingSearch = wait;
            try
            {
                await Task.Delay(320, wait.Token);
                if (Current && search.Text.Trim() != Query.Search)
                    ChangeFilter(Query with { Search = search.Text.Trim() });
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (ReferenceEquals(pendingSearch, wait))
                    pendingSearch = null;
            }
        };
        search.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                pendingSearch?.Cancel();
                ChangeFilter(Query with { Search = search.Text.Trim() });
                e.Handled = true;
            }
        };
        topArea.Children.Add(search);

        // 明确区分「在职人员」与「停用账号」的顶层边界切换条
        RenderAccountScopeTabs();
        topArea.Children.Add(accountScopeStrip);

        // 窄屏时显示组织范围选择器（使用零 bug 的 ThemedSelect）
        orgFilterSelect = new ThemedSelect(this, "全部可见人员", searchable: true);
        orgFilterSelect.SelectionChanged += key =>
        {
            if (syncingOrg) return;
            if (string.IsNullOrEmpty(key)) { SelectOrg(null); return; }
            var parts = key.Split(':');
            if (parts.Length == 2 && long.TryParse(parts[1], out var id))
                SelectOrg(nodes.FirstOrDefault(n => n.Kind == parts[0] && n.Id == id));
        };
        orgFilterHost = new Border { Child = orgFilterSelect.View, Visibility = Visibility.Collapsed };
        topArea.Children.Add(orgFilterHost);

        // 单行紧凑筛选条：全部使用零 bug 的 ThemedSelect（绝无 ComboBox 弹窗黑屏/主题错位/文字消失问题）
        var filterRow = new Grid { ColumnSpacing = 6 };
        filterRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        filterRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        filterRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        hrFilterSelect = new ThemedSelect(this, "全部状态", compact: true);
        hrFilterSelect.SetOptions(new Dictionary<string, string> { { "", "全部状态" } }.Concat(HrStates), Query.HrStatus);
        hrFilterSelect.SelectionChanged += key =>
        {
            if (!syncingFilters) ChangeFilter(Query with { HrStatus = key });
        };

        empFilterSelect = new ThemedSelect(this, "全部用工", compact: true);
        empFilterSelect.SetOptions(new Dictionary<string, string> { { "", "全部用工" } }.Concat(Employment), Query.Employment);
        empFilterSelect.SelectionChanged += key =>
        {
            if (!syncingFilters) ChangeFilter(Query with { Employment = key });
        };

        sortFilterSelect = new ThemedSelect(this, "默认排序", compact: true);
        sortFilterSelect.SetOptions(new Dictionary<string, string>
        {
            [""] = "默认排序",
            ["name"] = "按姓名",
            ["employee_no"] = "按工号",
            ["joined"] = "按入职"
        }, Query.Sort);
        sortFilterSelect.SelectionChanged += key =>
        {
            if (!syncingFilters) ChangeFilter(Query with { Sort = key, Direction = key == "" ? "" : "asc" });
        };

        filterRow.Children.Add(hrFilterSelect.View);
        Grid.SetColumn(empFilterSelect.View, 1);
        filterRow.Children.Add(empFilterSelect.View);
        Grid.SetColumn(sortFilterSelect.View, 2);
        filterRow.Children.Add(sortFilterSelect.View);
        topArea.Children.Add(filterRow);

        // 资料完整度一键筛选胶囊 + 重置
        var diagRow = new Grid { ColumnSpacing = 6 };
        diagRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        diagRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        diagRow.Children.Add(completenessStrip);

        resetFiltersBtn = UiHelpers.GhostButton("重置", p, S(11.5), ResetAllFilters);
        resetFiltersBtn.Padding = new Thickness(6, 2, 6, 2);
        resetFiltersBtn.MinHeight = 24;
        resetFiltersBtn.Visibility = Visibility.Collapsed;
        Grid.SetColumn(resetFiltersBtn, 1);
        diagRow.Children.Add(resetFiltersBtn);
        topArea.Children.Add(diagRow);

        rosterFilterTopHost = new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = topArea
        };
        grid.Children.Add(rosterFilterTopHost);

        outsourceSearchBox.FontSize = S(13);
        outsourceSearchBox.TextChanged += async (_, _) =>
        {
            outsourceSearchWait?.Cancel();
            var wait = new CancellationTokenSource();
            outsourceSearchWait = wait;
            try
            {
                await Task.Delay(320, wait.Token);
                if (leftMode == "outsource")
                    await LoadOutsourceProfilesAsync();
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (ReferenceEquals(outsourceSearchWait, wait))
                    outsourceSearchWait = null;
                wait.Dispose();
            }
        };
        var outsourceFilter = Stack(4);
        outsourceFilter.Padding = new Thickness(14, 12, 14, 10);
        outsourceFilter.Children.Add(outsourceSearchBox);
        outsourceFilterHost = new Border
        {
            Visibility = Visibility.Collapsed,
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = outsourceFilter
        };
        grid.Children.Add(outsourceFilterHost);

        var scroller = Scroll(rows);
        Grid.SetRow(scroller, 1);
        grid.Children.Add(scroller);

        rosterPagerHost = new Border
        {
            Padding = new Thickness(14, 8, 14, 8),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = UiHelpers.Brush(p.Main)
        };
        var pagerGrid = new Grid { ColumnSpacing = 8 };
        pagerGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        pagerGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        pageInfo.FontSize = S(12);
        pageInfo.Foreground = UiHelpers.Brush(p.Muted);
        pagerGrid.Children.Add(pageInfo);

        var navBtns = Row(6);
        previous = UiHelpers.QuietButton("上一页", p, S(12), false, () => NavigatePage(-1));
        previous.Padding = new Thickness(10, 4, 10, 4);
        previous.MinHeight = 28;
        next = UiHelpers.QuietButton("下一页", p, S(12), false, () => NavigatePage(1));
        next.Padding = new Thickness(10, 4, 10, 4);
        next.MinHeight = 28;
        navBtns.Children.Add(previous);
        navBtns.Children.Add(next);
        Grid.SetColumn(navBtns, 1);
        pagerGrid.Children.Add(navBtns);
        rosterPagerHost.Child = pagerGrid;
        Grid.SetRow(rosterPagerHost, 2);
        grid.Children.Add(rosterPagerHost);

        return new Border
        {
            Background = UiHelpers.Brush(p.Main),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = grid
        };
    }

    private void RenderAccountScopeTabs()
    {
        var p = P;
        accountScopeStrip.Children.Clear();
        var scopes = new (string Key, string Label, bool IsDisabledTab)[]
        {
            ("active", "在职人员", false),
            ("disabled", "已停用账号", true),
            ("", "全部", false)
        };

        foreach (var (key, label, isDisabledTab) in scopes)
        {
            bool on = Query.AccountStatus == key;
            var dot = new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Center,
                Background = key == "active"
                    ? UiHelpers.Brush(p.Good)
                    : key == "disabled"
                        ? UiHelpers.Brush(p.Muted)
                        : UiHelpers.Brush(p.Sub)
            };
            var inner = Row(5);
            inner.VerticalAlignment = VerticalAlignment.Center;
            if (key != "") inner.Children.Add(dot);
            inner.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = S(12),
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(on ? (isDisabledTab ? p.Fg : p.AccentFg) : p.Muted)
            });

            var bg = on
                ? (isDisabledTab
                    ? (p.IsDark ? UiHelpers.Brush(28, 255, 255, 255) : UiHelpers.Brush(20, 0, 0, 0))
                    : UiHelpers.Brush(p.AccentSoft))
                : new SolidColorBrush(Colors.Transparent);
            var border = on
                ? (isDisabledTab ? UiHelpers.Brush(p.LineStrong) : UiHelpers.Brush(p.AccentLine))
                : UiHelpers.Brush(p.Line);

            var btn = new Button
            {
                Content = inner,
                Padding = new Thickness(10, 4, 10, 4),
                MinHeight = 27,
                CornerRadius = new CornerRadius(7),
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1)
            };
            ApplyFlatRowHoverResources(btn, on && !isDisabledTab);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);
            var capKey = key;
            btn.Click += (_, _) =>
            {
                if (Query.AccountStatus == capKey) return;
                ChangeFilter(Query with { AccountStatus = capKey });
                RenderAccountScopeTabs();
            };
            accountScopeStrip.Children.Add(btn);
        }
    }

    private FrameworkElement BuildDetailPane()
    {
        return new Border
        {
            Background = UiHelpers.Brush(P.Main),
            Child = Scroll(detail)
        };
    }

    private void ResetAllFilters()
    {
        if (!Current || busy) return;
        syncingFilters = true;
        try
        {
            search.Text = "";
            hrFilterSelect.SetSelectedKey("");
            empFilterSelect.SetSelectedKey("");
            sortFilterSelect.SetSelectedKey("");
        }
        finally
        {
            syncingFilters = false;
        }
        ChangeFilter(Query with
        {
            Search = "",
            HrStatus = "",
            Employment = "",
            Missing = "",
            Sort = "",
            Direction = ""
        });
    }

    private bool HasActiveSubFilters()
        => !string.IsNullOrWhiteSpace(Query.Search)
        || !string.IsNullOrWhiteSpace(Query.HrStatus)
        || !string.IsNullOrWhiteSpace(Query.Employment)
        || !string.IsNullOrWhiteSpace(Query.Missing)
        || !string.IsNullOrWhiteSpace(Query.Sort);

    private void UpdateCompletenessStrip(OaRosterCompletenessDto? c)
    {
        completenessStrip.Children.Clear();
        if (resetFiltersBtn != null)
            resetFiltersBtn.Visibility = HasActiveSubFilters() ? Visibility.Visible : Visibility.Collapsed;

        if (c == null)
        {
            completenessStrip.Visibility = Visibility.Collapsed;
            return;
        }

        void AddDiagChip(string key, string label, int count)
        {
            bool activeChip = Query.Missing == key;
            var p = P;
            var tb = new TextBlock
            {
                Text = $"{label} {count}",
                FontSize = S(11.5),
                FontWeight = activeChip ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = activeChip
                    ? UiHelpers.Brush(p.AccentFg)
                    : UiHelpers.Brush(count > 0 ? p.Sub : p.Muted)
            };
            var chip = new Button
            {
                Content = tb,
                Padding = new Thickness(8, 3, 8, 3),
                MinHeight = 24,
                CornerRadius = new CornerRadius(12),
                Background = activeChip
                    ? UiHelpers.Brush(p.AccentSoft)
                    : (p.IsDark ? UiHelpers.Brush(12, 255, 255, 255) : UiHelpers.Brush(10, 0, 0, 0)),
                BorderBrush = activeChip ? UiHelpers.Brush(p.AccentLine) : UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1)
            };
            ApplyFlatRowHoverResources(chip, activeChip);
            ToolTipService.SetToolTip(chip, activeChip ? $"点击取消「{label}」筛选" : $"点击筛选{label}的人员");
            chip.Click += (_, _) =>
            {
                var nextMissing = Query.Missing == key ? "" : key;
                ChangeFilter(Query with { Missing = nextMissing });
            };
            completenessStrip.Children.Add(chip);
        }

        AddDiagChip("manager", "缺主管", c.Manager);
        AddDiagChip("employee_no", "缺工号", c.EmployeeNo);
        AddDiagChip("joined", "缺入职", c.Joined);
        completenessStrip.Visibility = Visibility.Visible;
    }

    private void UpdateScopeSummary()
    {
        if (leftMode == "outsource")
        {
            scopeSummary.Text = outsourceLoading
                ? "外包与定级 · 正在读取档案…"
                : $"外包与定级 · {outsourceProfiles.Count} 人";
            return;
        }

        if (leftMode == "shop")
        {
            var shop = shopDirectory.FirstOrDefault(s => s.ShopId == selectedShopId);
            scopeSummary.Text = shop != null
                ? $"店铺责任 · {shop.ShopName}（{shop.Platform}）"
                : shopDirectoryLoading ? "店铺责任 · 正在同步店铺与运营映射…" : $"店铺责任 · 共 {shopDirectory.Count} 家店铺";
            return;
        }

        var target = nodes.FirstOrDefault(n => Query.Team != null
            ? n.Kind == "team" && n.Id == Query.Team
            : n.Kind == "department" && n.Id == Query.Department);

        string scopeName;
        if (target == null)
        {
            scopeName = "全部可见";
        }
        else if (target.Kind == "team")
        {
            var dept = nodes.FirstOrDefault(d => d.Kind == "department" && d.Id == target.DepartmentId)?.Name;
            scopeName = string.IsNullOrWhiteSpace(dept) ? target.Name : $"{dept} / {target.Name}";
        }
        else
        {
            scopeName = target.Name;
        }

        var acctSuffix = Query.AccountStatus switch
        {
            "active" => "在职",
            "disabled" => "已停用",
            _ => "全部"
        };
        scopeSummary.Text = lastTotalCount > 0 ? $"{scopeName} · {acctSuffix} {lastTotalCount} 人" : $"{scopeName} · {acctSuffix}";
        if (Query.Department == null && Query.Team == null && !HasActiveSubFilters() && lastTotalCount > 0 && allOrgCountTb != null)
            allOrgCountTb.Text = lastTotalCount.ToString();
    }

    private void NavigatePage(int direction)
    {
        if (busy || !Current)
            return;
        detailRequest?.Cancel();
        selected = null;
        store.SelectedPersonId = null;
        Query = Query with { Page = Query.Page + direction };
        RenderDetail();
        _ = LoadRoster();
    }

    private void LayoutPanes()
    {
        bool wide = ActualWidth >= 980, split = ActualWidth >= 680;
        orgPane.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        orgFilterHost.Visibility = (wide || leftMode == "shop" || leftMode == "outsource") ? Visibility.Collapsed : Visibility.Visible;
        if (back != null)
            back.Visibility = split ? Visibility.Collapsed : Visibility.Visible;
        if (outsourceBack != null)
            outsourceBack.Visibility = leftMode == "outsource" && !split ? Visibility.Visible : Visibility.Collapsed;
        bool hasSelection = leftMode == "outsource" ? selectedOutsource != null : store.SelectedPersonId.HasValue;
        bool showDetail = split || hasSelection;
        detailPane.Visibility = showDetail ? Visibility.Visible : Visibility.Collapsed;
        rosterPane.Visibility = (!split && showDetail) ? Visibility.Collapsed : Visibility.Visible;
        columns.ColumnDefinitions[0].Width = new(wide ? (CanManageOutsourceGrading ? 300 : 236) : 0);
        columns.ColumnDefinitions[1].Width = rosterPane.Visibility == Visibility.Collapsed ? new(0) : new(wide ? 378 : 334);
        columns.ColumnDefinitions[2].Width = showDetail ? new(1, GridUnitType.Star) : new(0);
    }

    private void SelectOrg(OrgNode? n) => ChangeFilter(Query with { Department = n?.Kind == "department" ? n.Id : n?.DepartmentId, Team = n?.Kind == "team" ? n.Id : null });

    private void ChangeFilter(RosterQuery value)
    {
        if (!Current || busy)
            return;
        Query = value with { Page = 1 };
        store.SelectedPersonId = null;
        selected = null;
        detailRequest?.Cancel();
        RenderDetail();
        RenderAccountScopeTabs();
        if (leftMode == "org")
            RenderOrganizations();
        UpdateScopeSummary();
        _ = LoadRoster();
    }

    public void Reload()
    {
        if (!Current || busy)
            return;

        bool requestedOutsource = string.Equals(store.RequestedPeopleTab, "outsource", StringComparison.OrdinalIgnoreCase);
        if (requestedOutsource)
            store.RequestedPeopleTab = "roster";
        bool openOutsource = requestedOutsource && CanManageOutsourceGrading;
        if (openOutsource && topWorkspaceMode != "roster")
            SwitchTopWorkspaceMode("roster");
        if (openOutsource)
            leftMode = "outsource";

        addAccount.Visibility = DirectoryAdmin ? Visibility.Visible : Visibility.Collapsed;
        if (manageOrgBtn != null) manageOrgBtn.Visibility = DirectoryAdmin ? Visibility.Visible : Visibility.Collapsed;
        sheetBtn.Visibility = Manager ? Visibility.Visible : Visibility.Collapsed;
        columns.Visibility = (Manager || openOutsource) ? Visibility.Visible : Visibility.Collapsed;
        UpdateCommandStates();
        if (!Manager && !openOutsource)
        {
            pageInfo.Text = "";
            completenessStrip.Visibility = Visibility.Collapsed;
            foreach (var panel in new[] { rows, organizations, detail })
                panel.Children.Clear();
            orgFooter.Children.Clear();
            orgFooterHost.Visibility = Visibility.Collapsed;
            notice.Text = "当前账号缺少 OA 人事管理授权，或尚未取得 OA 身份。";
            return;
        }

        if (!Manager)
        {
            addAccount.Visibility = Visibility.Collapsed;
            sheetBtn.Visibility = Visibility.Collapsed;
            if (manageOrgBtn != null) manageOrgBtn.Visibility = Visibility.Collapsed;
            if (presetManageBtn != null) presetManageBtn.Visibility = Visibility.Collapsed;
            if (newOnboardingBtn != null) newOnboardingBtn.Visibility = Visibility.Collapsed;
            scopeSummary.Visibility = Visibility.Visible;
        }

        notice.Text = "";
        RenderLeftModeSwitcher();
        SyncLeftModeHeaders();
        if (Manager)
        {
            allRosterCache = null;
            shopDirectoryLoaded = false;
            _ = LoadOrganizations();
        }
        if (leftMode == "shop")
        {
            RenderShopTree();
            _ = LoadShopMembersView();
        }
        else if (leftMode == "outsource")
        {
            if (openOutsource)
            {
                outsourceProfiles = [];
                selectedOutsource = null;
            }
            RenderOutsourceRailHint();
            _ = LoadOutsourceProfilesAsync();
        }
        else
        {
            _ = LoadRoster();
        }
        if (leftMode != "outsource")
        {
            if (store.SelectedPersonId is long id)
                _ = LoadPerson(id);
            else
                RenderDetail();
        }
    }

    private async Task LoadOrganizations()
    {
        var epoch = ++orgGeneration;
        try
        {
            var list = await Api.Organizations(lifetime.Token);
            if (Current && epoch == orgGeneration)
            {
                nodes = list;
                if (!orgExpandInitialized)
                {
                    orgExpandInitialized = true;
                    if (Query.Department.HasValue)
                        expandedDepts.Add(Query.Department.Value);
                }
                if (leftMode == "org")
                    RenderOrganizations();
                UpdateScopeSummary();
            }
        }
        catch (Exception e)
        {
            if (Current && epoch == orgGeneration)
            {
                nodes = [];
                if (leftMode == "org")
                {
                    RenderOrganizations();
                    organizations.Children.Clear();
                    organizations.Children.Add(Text("组织范围读取失败", 12.5, false, true));
                }
                notice.Text = Message(e);
            }
        }
    }

    private void RenderOrganizations()
    {
        var p = P;
        bool isAll = Query.Department == null && Query.Team == null;
        if (allOrgBtn != null)
        {
            allOrgBtn.Background = isAll ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent);
            ApplyFlatRowHoverResources(allOrgBtn, isAll);
            if (allOrgBtn.Content is Grid g)
            {
                if (g.Children[0] is Border ind)
                    ind.Background = isAll ? UiHelpers.Brush(p.Accent) : new SolidColorBrush(Colors.Transparent);
                if (g.Children[1] is StackPanel sp && sp.Children[0] is TextBlock tb)
                {
                    tb.FontWeight = isAll ? FontWeights.SemiBold : FontWeights.Normal;
                    tb.Foreground = UiHelpers.Brush(isAll ? p.AccentFg : p.Fg);
                }
            }
        }

        organizations.Children.Clear();
        var depts = nodes.Where(x => x.Kind == "department").OrderBy(x => x.Id).ToList();
        var teamsByDept = nodes.Where(x => x.Kind == "team").GroupBy(x => x.DepartmentId).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Name).ToList());
        var orphanTeams = nodes.Where(x => x.Kind == "team" && !depts.Any(d => d.Id == x.DepartmentId)).OrderBy(x => x.Name).ToList();

        if (toggleExpandAllBtn != null)
        {
            var deptsWithTeams = teamsByDept.Keys.ToList();
            bool allOpen = deptsWithTeams.Count > 0 && deptsWithTeams.All(expandedDepts.Contains);
            toggleExpandAllBtn.Visibility = deptsWithTeams.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            toggleExpandAllBtn.Content = allOpen ? "收起" : "展开";
        }

        var narrowOptions = new List<KeyValuePair<string, string>> { KeyValuePair.Create("", "全部可见人员") };
        string narrowSelected = "";

        foreach (var dept in depts)
        {
            bool chosen = Query.Department == dept.Id && Query.Team == null;
            bool hasTeams = teamsByDept.TryGetValue(dept.Id, out var deptTeams) && deptTeams.Count > 0;
            bool isExpanded = hasTeams && expandedDepts.Contains(dept.Id);

            organizations.Children.Add(MakeDeptRow(dept, hasTeams, isExpanded, chosen));
            narrowOptions.Add(KeyValuePair.Create($"department:{dept.Id}", "部门 · " + dept.Name));
            if (chosen) narrowSelected = $"department:{dept.Id}";

            if (hasTeams && deptTeams != null)
            {
                if (isExpanded)
                {
                    var teamBranch = Stack(1);
                    teamBranch.Margin = new Thickness(12, 2, 0, 4);
                    teamBranch.Padding = new Thickness(4, 0, 0, 0);
                    var branchWrap = new Border
                    {
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1, 0, 0, 0),
                        Child = teamBranch
                    };
                    foreach (var team in deptTeams)
                    {
                        bool teamChosen = Query.Team == team.Id;
                        var tBtn = MakeOrgLeafButton(team.Name, team.ManagerName, teamChosen, false, () => SelectOrg(team));
                        tBtn.Padding = new Thickness(8, 5, 8, 5);
                        teamBranch.Children.Add(tBtn);
                    }
                    organizations.Children.Add(branchWrap);
                }

                foreach (var team in deptTeams)
                {
                    narrowOptions.Add(KeyValuePair.Create($"team:{team.Id}", $"  小组 · {dept.Name} / {team.Name}"));
                    if (Query.Team == team.Id) narrowSelected = $"team:{team.Id}";
                }
            }
        }

        foreach (var team in orphanTeams)
        {
            bool teamChosen = Query.Team == team.Id;
            organizations.Children.Add(MakeOrgLeafButton(team.Name, team.ManagerName, teamChosen, false, () => SelectOrg(team)));
            narrowOptions.Add(KeyValuePair.Create($"team:{team.Id}", "小组 · " + team.Name));
            if (teamChosen) narrowSelected = $"team:{team.Id}";
        }

        syncingOrg = true;
        try
        {
            orgFilterSelect.SetOptions(narrowOptions, narrowSelected);
        }
        finally
        {
            syncingOrg = false;
        }

        orgFooter.Children.Clear();
        var target = nodes.FirstOrDefault(n => Query.Team != null ? n.Kind == "team" && n.Id == Query.Team : n.Kind == "department" && n.Id == Query.Department);
        if (target != null)
        {
            var footRow = new Grid { ColumnSpacing = 8 };
            footRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            footRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

            var meta = Stack(2);
            var orgTitle = Text(target.Name, 12, true);
            orgTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            meta.Children.Add(orgTitle);
            meta.Children.Add(Text("负责人：" + Show(target.ManagerName), 11.5, false, true));
            footRow.Children.Add(meta);

            var setBtn = UiHelpers.QuietButton(target.ManagerId > 0 ? "更换" : "指定", p, S(11.5), false, () => Run(() => OrgManager(target)));
            setBtn.Padding = new Thickness(9, 4, 9, 4);
            setBtn.MinHeight = 27;
            setBtn.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(setBtn, 1);
            footRow.Children.Add(setBtn);

            orgFooter.Children.Add(footRow);
            orgFooterHost.Visibility = Visibility.Visible;
        }
        else
        {
            orgFooterHost.Visibility = Visibility.Collapsed;
        }
    }

    // 电商专属视角：按平台折叠分组的店铺责任导航树（带在任运营人数/未分配标注）
    private void RenderShopTree()
    {
        var p = P;
        organizations.Children.Clear();
        if (shopDirectoryLoading && shopDirectory.Count == 0)
        {
            var loading = Row(8);
            loading.Padding = new Thickness(10, 14, 10, 8);
            loading.Children.Add(new ProgressRing { Width = 14, Height = 14, IsActive = true });
            loading.Children.Add(Text("正在同步店铺目录…", 12, false, true));
            organizations.Children.Add(loading);
            return;
        }

        var shops = shopDirectory
            .Where(s => string.IsNullOrWhiteSpace(shopSearchText)
                || s.ShopName.Contains(shopSearchText, StringComparison.OrdinalIgnoreCase)
                || s.ShopId.Contains(shopSearchText, StringComparison.OrdinalIgnoreCase)
                || s.Platform.Contains(shopSearchText, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (shops.Count == 0)
        {
            var empty = Stack(6);
            empty.Padding = new Thickness(8, 12, 8, 8);
            empty.Children.Add(Text(shopDirectory.Count == 0 ? "当前账号暂无可见店铺" : "无匹配店铺", 12.5, false, true));
            organizations.Children.Add(empty);
            return;
        }

        var groups = shops
            .GroupBy(s => string.IsNullOrWhiteSpace(s.Platform) ? "其他平台" : s.Platform)
            .OrderByDescending(g => g.Count())
            .ToList();

        foreach (var g in groups)
        {
            bool isOpen = !string.IsNullOrWhiteSpace(shopSearchText) || expandedPlatforms.Contains(g.Key);
            var hdrGrid = new Grid { ColumnSpacing = 6 };
            hdrGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            hdrGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            hdrGrid.Children.Add(new TextBlock
            {
                Text = isOpen ? "▾" : "▸",
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
            var platLabel = new TextBlock
            {
                Text = g.Key,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(platLabel, 1);
            hdrGrid.Children.Add(platLabel);
            var cnt = new TextBlock
            {
                Text = g.Count().ToString(),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(cnt, 2);
            hdrGrid.Children.Add(cnt);

            var platBtn = new Button
            {
                Content = hdrGrid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 6, 8, 6),
                MinHeight = 30,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            ApplyFlatRowHoverResources(platBtn, false);
            var capPlat = g.Key;
            platBtn.Click += (_, _) =>
            {
                if (!expandedPlatforms.Add(capPlat))
                    expandedPlatforms.Remove(capPlat);
                RenderShopTree();
            };
            organizations.Children.Add(platBtn);

            if (isOpen)
            {
                var branch = Stack(1);
                branch.Margin = new Thickness(12, 1, 0, 4);
                branch.Padding = new Thickness(4, 0, 0, 0);
                var wrap = new Border
                {
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1, 0, 0, 0),
                    Child = branch
                };
                foreach (var shop in g.OrderByDescending(x => shopActiveOwners.TryGetValue(x.ShopId, out var ol) ? ol.Count : 0).ThenBy(x => x.ShopName))
                {
                    bool on = selectedShopId == shop.ShopId;
                    int activeCnt = shopActiveOwners.TryGetValue(shop.ShopId, out var owners)
                        ? owners.Count(o => !IsDisabledAccount(o.Person))
                        : 0;
                    int disabledHolding = shopActiveOwners.TryGetValue(shop.ShopId, out var allO)
                        ? allO.Count(o => IsDisabledAccount(o.Person))
                        : 0;
                    var badgeText = activeCnt > 0 ? $"{activeCnt}人" : (disabledHolding > 0 ? "待交接" : "");
                    TextBlock? trailing = string.IsNullOrEmpty(badgeText) ? null : new TextBlock
                    {
                        Text = badgeText,
                        FontFamily = activeCnt > 0 ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
                        FontSize = S(10.5),
                        Foreground = UiHelpers.Brush(disabledHolding > 0 && activeCnt == 0 ? p.Gold : p.Muted),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    var itemBtn = MakeOrgLeafButton(shop.ShopName, null, on, false, () =>
                    {
                        selectedShopId = shop.ShopId;
                        RenderShopTree();
                        UpdateScopeSummary();
                        _ = LoadShopMembersView();
                    }, trailing);
                    itemBtn.Padding = new Thickness(8, 5, 8, 5);
                    branch.Children.Add(itemBtn);
                }
                organizations.Children.Add(wrap);
            }
        }
    }

    private async Task EnsureShopDirectoryAsync(CancellationToken ct)
    {
        if (shopDirectoryLoaded && (DateTimeOffset.UtcNow - allRosterCacheAt).TotalMinutes <= 3 && shopDirectory.Count > 0)
            return;

        shopDirectoryLoading = true;
        RenderShopTree();
        UpdateScopeSummary();
        try
        {
            var shopMap = new Dictionary<string, OaShopRecord>(StringComparer.OrdinalIgnoreCase);
            void MergeShop(string id, string? name, string? platform)
            {
                if (string.IsNullOrWhiteSpace(id)) return;
                var cleanName = string.IsNullOrWhiteSpace(name) ? $"店铺 #{id}" : name.Trim();
                var cleanPlat = string.IsNullOrWhiteSpace(platform) ? "其他平台" : platform.Trim();
                if (!shopMap.TryGetValue(id, out var existing) || existing.ShopName.StartsWith("店铺 #", StringComparison.Ordinal))
                    shopMap[id] = new OaShopRecord(id, cleanName, cleanPlat);
                shopLabels[id] = $"{cleanName} · {cleanPlat} · {id}";
            }

            foreach (var s in store.Shops)
                MergeShop(s.ShopId, s.ShopName, s.Platform);

            // 1. 拉取全量花名册
            if (allRosterCache == null || (DateTimeOffset.UtcNow - allRosterCacheAt).TotalMinutes > 3)
            {
                var collected = new List<OaPersonDto>();
                int pg = 1;
                while (pg <= 10)
                {
                    var resp = await Api.GetRosterAsync(new RosterQuery(Page: pg, Size: 50), ct);
                    if (ct.IsCancellationRequested || !Current) return;
                    collected.AddRange(resp.Items);
                    if (collected.Count >= resp.Total || resp.Items.Count == 0) break;
                    pg++;
                }
                allRosterCache = collected;
                allRosterCacheAt = DateTimeOffset.UtcNow;
                store.RememberRoster(collected);
            }

            // 2. 补充店铺目录（优先订单店铺目录 + 人事店铺任期目录）
            if (shopMap.Count == 0)
            {
                try
                {
                    var dashShops = await store.Api.Dashboard.ListShopsAsync(ct);
                    foreach (var r in dashShops.Rows)
                        MergeShop(r.ShopId, r.ShopName, r.Platform);
                }
                catch { }
            }

            long seedPersonId = selected?.Id ?? identity?.User.Id ?? allRosterCache.FirstOrDefault()?.Id ?? 0;
            if (seedPersonId > 0)
            {
                try
                {
                    var termCatalog = await Api.TermShops(seedPersonId, Today, "", ct);
                    foreach (var s in termCatalog.Bound.Concat(termCatalog.Items))
                        MergeShop(s.Id, s.Name, s.Platform);
                }
                catch { }

                if (identity?.OaActor?.SuperAdmin == true)
                {
                    try
                    {
                        var bindCatalog = await Api.Bindings(seedPersonId, ct);
                        foreach (var s in bindCatalog.Shops)
                            MergeShop(s.Id, s.Name, s.Platform);
                    }
                    catch { }
                }
            }

            // 3. 若花名册列表接口本身未带 terms，则并发补查运营相关人员的负责店铺映射（仅查一次并缓存）
            var activeIdx = new Dictionary<string, List<(OaPersonDto Person, OaPersonTermDto Term)>>(StringComparer.OrdinalIgnoreCase);
            var pastIdx = new Dictionary<string, List<(OaPersonDto Person, OaPersonTermDto Term)>>(StringComparer.OrdinalIgnoreCase);

            bool rosterHasTerms = allRosterCache.Any(x => x.Terms is { Count: > 0 });
            if (rosterHasTerms)
            {
                foreach (var person in allRosterCache)
                {
                    if (person.Terms == null) continue;
                    foreach (var term in person.Terms)
                    {
                        if (string.IsNullOrWhiteSpace(term.ShopId)) continue;
                        if (!shopMap.ContainsKey(term.ShopId))
                            MergeShop(term.ShopId, store.ResolveShopName(term.ShopId), null);
                        var dict = string.IsNullOrWhiteSpace(term.To) ? activeIdx : pastIdx;
                        if (!dict.TryGetValue(term.ShopId, out var list))
                            dict[term.ShopId] = list = [];
                        if (!list.Any(x => x.Person.Id == person.Id))
                            list.Add((person, term));
                    }
                }
            }
            else
            {
                var opsCandidates = allRosterCache
                    .Where(x => (x.Department?.Contains("运营", StringComparison.OrdinalIgnoreCase) == true)
                        || (x.Team?.Contains("运营", StringComparison.OrdinalIgnoreCase) == true)
                        || (x.Roles?.Any(r => r.Contains("operat", StringComparison.OrdinalIgnoreCase) || r.Contains("运营", StringComparison.OrdinalIgnoreCase)) == true))
                    .Take(60)
                    .ToList();

                using var gate = new SemaphoreSlim(8);
                var bag = new System.Collections.Concurrent.ConcurrentBag<(OaPersonDto Person, TermShops Shops)>();
                await Task.WhenAll(opsCandidates.Select(async person =>
                {
                    await gate.WaitAsync(ct);
                    try
                    {
                        var ts = await Api.TermShops(person.Id, Today, "", ct);
                        bag.Add((person, ts));
                    }
                    catch { }
                    finally { gate.Release(); }
                }));

                foreach (var (person, ts) in bag)
                {
                    foreach (var s in ts.Bound.Concat(ts.Items))
                        MergeShop(s.Id, s.Name, s.Platform);
                    foreach (var boundShop in ts.Bound.Where(b => b.Bound))
                    {
                        if (!activeIdx.TryGetValue(boundShop.Id, out var list))
                            activeIdx[boundShop.Id] = list = [];
                        if (!list.Any(x => x.Person.Id == person.Id))
                            list.Add((person, new OaPersonTermDto { ShopId = boundShop.Id }));
                    }
                }
            }

            shopDirectory = shopMap.Values.OrderBy(s => s.Platform).ThenBy(s => s.ShopName).ToList();
            shopActiveOwners = activeIdx;
            shopPastOwners = pastIdx;
            shopDirectoryLoaded = true;

            if (expandedPlatforms.Count == 0)
            {
                foreach (var plat in shopDirectory.Select(s => string.IsNullOrWhiteSpace(s.Platform) ? "其他平台" : s.Platform).Distinct())
                    expandedPlatforms.Add(plat);
            }
            if (selectedShopId == null || !shopMap.ContainsKey(selectedShopId))
            {
                selectedShopId = (store.SelectedShopId != null && shopMap.ContainsKey(store.SelectedShopId))
                    ? store.SelectedShopId
                    : shopDirectory
                        .OrderByDescending(s => shopActiveOwners.TryGetValue(s.ShopId, out var l) ? l.Count : 0)
                        .FirstOrDefault()?.ShopId;
            }
        }
        finally
        {
            shopDirectoryLoading = false;
            if (Current && leftMode == "shop")
            {
                RenderShopTree();
                UpdateScopeSummary();
            }
        }
    }

    private async Task LoadShopMembersView()
    {
        listRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        listRequest = request;
        rows.Children.Clear();
        UpdateScopeSummary();

        var loading = Row(8);
        loading.Padding = new Thickness(14, 18, 14, 12);
        loading.Children.Add(new ProgressRing { Width = 14, Height = 14, IsActive = true });
        loading.Children.Add(Text("正在构建店铺与运营责任映射…", 12.5, false, true));
        rows.Children.Add(loading);

        try
        {
            await EnsureShopDirectoryAsync(request.Token);
            if (request.IsCancellationRequested || !Current || leftMode != "shop") return;
            rows.Children.Clear();

            var shop = shopDirectory.FirstOrDefault(s => s.ShopId == selectedShopId);
            if (shop == null)
            {
                var empty = Stack(6);
                empty.Padding = new Thickness(18, 28, 18, 18);
                empty.Children.Add(Text("暂无可展示的店铺记录", 13.5, true));
                empty.Children.Add(Text("请确认当前账号拥有店铺或运营花名册访问权限。", 12.5, false, true));
                rows.Children.Add(empty);
                return;
            }

            var pal = P;
            var shopHero = Stack(6);
            var titleRow = Row(8);
            titleRow.Children.Add(Text(shop.ShopName, 15, true));
            titleRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                Background = pal.IsDark ? UiHelpers.Brush(18, 255, 255, 255) : UiHelpers.Brush(12, 0, 0, 0),
                BorderBrush = UiHelpers.Brush(pal.Line),
                BorderThickness = new Thickness(1),
                Child = Text(shop.Platform, 11, false, true)
            });
            shopHero.Children.Add(titleRow);
            shopHero.Children.Add(new TextBlock
            {
                Text = $"店铺 ID：{shop.ShopId}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(pal.Muted)
            });
            rows.Children.Add(new Border
            {
                Padding = new Thickness(14, 12, 14, 12),
                BorderBrush = UiHelpers.Brush(pal.Line),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Background = UiHelpers.Brush(pal.Feed),
                Child = shopHero
            });

            var allCurrent = shopActiveOwners.TryGetValue(shop.ShopId, out var cl) ? cl : [];
            var activeOwners = allCurrent.Where(x => !IsDisabledAccount(x.Person)).ToList();
            var disabledOwners = allCurrent.Where(x => IsDisabledAccount(x.Person)).ToList();
            var pastOwners = shopPastOwners.TryGetValue(shop.ShopId, out var pl) ? pl : [];

            rows.Children.Add(MakeSectionHeader($"当前在职负责运营（{activeOwners.Count} 人）", pal));
            if (activeOwners.Count == 0)
            {
                var noOwner = Stack(4);
                noOwner.Padding = new Thickness(14, 12, 14, 14);
                noOwner.Children.Add(Text("当前未登记在职运营负责人", 12.5, false, true));
                noOwner.Children.Add(Text("可切回「组织架构」选中运营同事，在右侧「店铺 → 调店 / 交接」中绑定。", 11.5, false, true));
                rows.Children.Add(new Border
                {
                    BorderBrush = UiHelpers.Brush(pal.Line),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Child = noOwner
                });
            }
            else
            {
                foreach (var (person, term) in activeOwners)
                {
                    var sub = string.IsNullOrWhiteSpace(term.From)
                        ? $"{Show(person.Team ?? person.Department)} · 当前负责"
                        : $"{Show(person.Team ?? person.Department)} · 自 {term.From} 起负责";
                    rows.Children.Add(MakeRosterRow(person, sub, preferShopsTab: true));
                }
            }

            if (disabledOwners.Count > 0)
            {
                rows.Children.Add(MakeSectionHeader($"⚠ 已停用账号仍挂名（{disabledOwners.Count} 人 · 待交接）", pal));
                foreach (var (person, _) in disabledOwners)
                {
                    rows.Children.Add(MakeRosterRow(person, $"{Show(person.Team ?? person.Department)} · 账号已停用，建议尽快调店交接", preferShopsTab: true));
                }
            }

            if (pastOwners.Count > 0)
            {
                rows.Children.Add(MakeSectionHeader($"历史曾负责（{pastOwners.Count} 人）", pal));
                foreach (var (person, term) in pastOwners)
                {
                    rows.Children.Add(MakeRosterRow(person, $"曾负责 {Show(term.From)} 至 {Show(term.To)}", preferShopsTab: true));
                }
            }

            SyncSelectedRowHighlight();
            var firstCandidate = activeOwners.FirstOrDefault().Person ?? disabledOwners.FirstOrDefault().Person;
            if (ActualWidth >= 680 && firstCandidate != null && store.SelectedPersonId != firstCandidate.Id)
            {
                detailSection = "店铺";
                await LoadPerson(firstCandidate.Id);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (Current && !request.IsCancellationRequested)
            {
                rows.Children.Clear();
                var err = Stack(4);
                err.Padding = new Thickness(14, 12, 14, 12);
                err.Children.Add(Text(Message(ex), 12.5));
                rows.Children.Add(err);
            }
        }
        finally
        {
            if (ReferenceEquals(listRequest, request))
                listRequest = null;
        }
    }

    private Border MakeSectionHeader(string label, ThemePalette pal) => new()
    {
        Padding = new Thickness(14, 7, 14, 6),
        Background = pal.IsDark ? UiHelpers.Brush(10, 255, 255, 255) : UiHelpers.Brush(8, 0, 0, 0),
        BorderBrush = UiHelpers.Brush(pal.Line),
        BorderThickness = new Thickness(0, 0, 0, 1),
        Child = Eyebrow(label)
    };

    private static string Message(Exception ex) => ex is YongboApiException e ? e.UserFriendlyMessage : ex.Message;

    private void SyncSelectedRowHighlight()
    {
        var p = P;
        var currentId = store.SelectedPersonId;
        foreach (var container in rows.Children.OfType<Border>())
        {
            if (container.Child is not Button row || row.Tag is not long rowPersonId) continue;
            bool isSelected = currentId.HasValue && rowPersonId == currentId.Value;
            bool isDisabled = Equals(container.Tag, "disabled");
            row.Background = isSelected
                ? UiHelpers.Brush(p.AccentSoft)
                : (isDisabled ? (p.IsDark ? UiHelpers.Brush(8, 255, 255, 255) : UiHelpers.Brush(6, 0, 0, 0)) : new SolidColorBrush(Colors.Transparent));
            ApplyFlatRowHoverResources(row, isSelected);
            if (row.Content is Grid g && g.Children.Count > 0 && g.Children[0] is Border bar)
                bar.Background = isSelected ? UiHelpers.Brush(p.Accent) : new SolidColorBrush(Colors.Transparent);
        }
    }

    private Border MakeRosterRow(OaPersonDto person, string? customSubline = null, bool preferShopsTab = false)
    {
        var pal = P;
        bool isDisabled = IsDisabledAccount(person);
        var deptLeads = nodes.Where(n => n.Kind == "department" && n.ManagerId == person.Id).Select(n => n.Name).ToList();
        var teamLeads = nodes.Where(n => n.Kind == "team" && n.ManagerId == person.Id).Select(n => n.Name).ToList();

        var rowGrid = new Grid { ColumnSpacing = 10 };
        rowGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var indicator = new Border
        {
            Width = 3,
            Height = 28,
            CornerRadius = new CornerRadius(1.5),
            Background = new SolidColorBrush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center
        };
        rowGrid.Children.Add(indicator);

        var info = Stack(3);
        info.VerticalAlignment = VerticalAlignment.Center;
        var nameRow = Row(6);
        var nameTb = new TextBlock
        {
            Text = person.Name,
            FontSize = S(14),
            FontWeight = isDisabled ? FontWeights.Normal : FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(isDisabled ? pal.Muted : pal.Fg),
            VerticalAlignment = VerticalAlignment.Center
        };
        nameRow.Children.Add(nameTb);

        if (deptLeads.Count > 0)
            nameRow.Children.Add(MakeRoleBadge("部门负责", isDeptLeader: true));
        else if (teamLeads.Count > 0)
            nameRow.Children.Add(MakeRoleBadge("组长", isDeptLeader: false));

        var empNo = new TextBlock
        {
            Text = person.EmployeeNo.HasValue ? $"#{person.EmployeeNo.Value}" : "未录工号",
            FontFamily = person.EmployeeNo.HasValue ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(pal.Muted),
            VerticalAlignment = VerticalAlignment.Center
        };
        nameRow.Children.Add(empNo);
        info.Children.Add(nameRow);

        string sub;
        if (!string.IsNullOrWhiteSpace(customSubline))
        {
            sub = customSubline;
        }
        else
        {
            var subParts = new List<string>();
            var unit = !string.IsNullOrWhiteSpace(person.Team) ? person.Team : person.Department;
            if (!string.IsNullOrWhiteSpace(unit)) subParts.Add(unit);
            if (!string.IsNullOrWhiteSpace(person.JobTitle)) subParts.Add(person.JobTitle);
            int activeShopCount = person.Terms?.Count(t => string.IsNullOrWhiteSpace(t.To)) ?? 0;
            if (activeShopCount > 0) subParts.Add($"负责 {activeShopCount} 店");
            sub = subParts.Count > 0 ? string.Join(" · ", subParts) : "未分配组织";
        }

        var subText = Text(sub, 12, false, true);
        subText.TextTrimming = TextTrimming.CharacterEllipsis;
        if (isDisabled) subText.Opacity = 0.78;
        info.Children.Add(subText);
        Grid.SetColumn(info, 1);
        rowGrid.Children.Add(info);

        var statusLabel = isDisabled ? "已停用" : Label(HrStates, person.HrStatus);
        var pill = UiHelpers.StatusPill(statusLabel, pal, S(10.5));
        Grid.SetColumn(pill, 2);
        rowGrid.Children.Add(pill);

        var button = new Button
        {
            Tag = person.Id,
            Content = rowGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(11, 10, 14, 10),
            CornerRadius = new CornerRadius(0),
            Background = isDisabled
                ? (pal.IsDark ? UiHelpers.Brush(8, 255, 255, 255) : UiHelpers.Brush(6, 0, 0, 0))
                : new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        button.Click += (_, _) =>
        {
            if (busy) return;
            if (preferShopsTab) detailSection = "店铺";
            _ = LoadPerson(person.Id);
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, person.PickerLabel);

        return new Border
        {
            Tag = isDisabled ? "disabled" : "active",
            BorderBrush = UiHelpers.Brush(pal.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = button
        };
    }

    private async Task LoadRoster()
    {
        if (leftMode == "outsource")
            return;
        listRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        listRequest = request;
        previous.IsEnabled = next.IsEnabled = false;
        pageInfo.Text = "正在读取…";
        rows.Children.Clear();
        try
        {
            var query = Query;
            var page = await Api.GetRosterAsync(query, request.Token);
            if (request.IsCancellationRequested || !Current || leftMode != "org")
                return;
            var pages = Math.Max(1, (int)Math.Ceiling((double)page.Total / query.Size));
            if (query.Page > pages)
            {
                Query = query with { Page = pages };
                await LoadRoster();
                return;
            }

            lastTotalCount = page.Total;
            store.RememberRoster(page.Items);
            UpdateScopeSummary();
            UpdateCompletenessStrip(page.Completeness);
            pageInfo.Text = $"第 {page.Page} / {pages} 页 · 共 {page.Total} 人";
            previous.IsEnabled = query.Page > 1;
            next.IsEnabled = query.Page < pages;

            var pal = P;

            // 选中部门/小组时，顶部置顶清晰展示「组织负责人」vs「组员」界限
            var activeOrg = nodes.FirstOrDefault(n => query.Team != null
                ? n.Kind == "team" && n.Id == query.Team
                : n.Kind == "department" && n.Id == query.Department);
            if (activeOrg != null && query.Page == 1)
            {
                var leaderBar = new Grid { ColumnSpacing = 10 };
                leaderBar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                leaderBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

                var leaderLeft = Row(8);
                leaderLeft.VerticalAlignment = VerticalAlignment.Center;
                leaderLeft.Children.Add(MakeRoleBadge(activeOrg.Kind == "department" ? "部门负责人" : "小组负责人", activeOrg.Kind == "department"));

                if (activeOrg.ManagerId > 0 && !string.IsNullOrWhiteSpace(activeOrg.ManagerName))
                {
                    var leaderLink = UiHelpers.GhostButton(activeOrg.ManagerName, pal, S(13), () =>
                    {
                        if (!busy) _ = LoadPerson(activeOrg.ManagerId);
                    });
                    leaderLink.Padding = new Thickness(4, 2, 4, 2);
                    leaderLink.MinHeight = 24;
                    leaderLink.Foreground = UiHelpers.Brush(pal.Fg);
                    leaderLink.FontWeight = FontWeights.SemiBold;
                    leaderLeft.Children.Add(leaderLink);
                }
                else
                {
                    leaderLeft.Children.Add(Text("暂未指定", 12.5, false, true));
                }
                leaderBar.Children.Add(leaderLeft);

                var changeMgrBtn = UiHelpers.GhostButton(activeOrg.ManagerId > 0 ? "更换" : "指定", pal, S(11.5), () => Run(() => OrgManager(activeOrg)));
                changeMgrBtn.Padding = new Thickness(8, 2, 8, 2);
                changeMgrBtn.MinHeight = 24;
                changeMgrBtn.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(changeMgrBtn, 1);
                leaderBar.Children.Add(changeMgrBtn);

                rows.Children.Add(new Border
                {
                    Padding = new Thickness(14, 9, 12, 9),
                    Background = pal.IsDark ? UiHelpers.Brush(12, 255, 255, 255) : UiHelpers.Brush(8, 0, 0, 0),
                    BorderBrush = UiHelpers.Brush(pal.Line),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Child = leaderBar
                });
            }

            // 在「全部」视图里明确分栏：先展示在职成员，再清晰隔开已停用账号
            if (query.AccountStatus == "" && page.Items.Count > 0)
            {
                var activeItems = page.Items.Where(x => !IsDisabledAccount(x)).ToList();
                var disabledItems = page.Items.Where(IsDisabledAccount).ToList();

                if (activeItems.Count > 0)
                {
                    if (disabledItems.Count > 0 || activeOrg != null)
                        rows.Children.Add(MakeSectionHeader($"在职成员（本页 {activeItems.Count} 人）", pal));
                    foreach (var person in activeItems)
                        rows.Children.Add(MakeRosterRow(person));
                }
                if (disabledItems.Count > 0)
                {
                    rows.Children.Add(MakeSectionHeader($"已停用账号（本页 {disabledItems.Count} 人）", pal));
                    foreach (var person in disabledItems)
                        rows.Children.Add(MakeRosterRow(person));
                }
            }
            else
            {
                if (activeOrg != null && page.Items.Count > 0)
                {
                    var headerText = query.AccountStatus == "disabled"
                        ? $"已停用账号（共 {page.Total} 人）"
                        : $"组员列表（共 {page.Total} 人）";
                    rows.Children.Add(MakeSectionHeader(headerText, pal));
                }
                foreach (var person in page.Items)
                    rows.Children.Add(MakeRosterRow(person));
            }

            SyncSelectedRowHighlight();

            if (page.Items.Count == 0)
            {
                var emptyBox = Stack(8);
                emptyBox.Padding = new Thickness(20, 32, 20, 20);
                emptyBox.Children.Add(Text(query.AccountStatus == "disabled" ? "当前范围内没有已停用账号。" : "当前筛选条件下没有匹配人员。", 13, false, true));
                if (HasActiveSubFilters())
                    emptyBox.Children.Add(ActionButton("清除筛选条件", ResetAllFilters));
                rows.Children.Add(emptyBox);
            }
            else if (ActualWidth >= 680 && !store.SelectedPersonId.HasValue)
            {
                await LoadPerson(page.Items[0].Id);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (Current && !request.IsCancellationRequested)
            {
                pageInfo.Text = Message(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(listRequest, request))
                listRequest = null;
        }
    }

    private async Task LoadPerson(long id)
    {
        if (leftMode == "outsource")
            return;
        detailRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        detailRequest = request;
        if (selectedDetailId != id)
        {
            if (leftMode != "shop")
                detailSection = "档案";
            selectedDetailId = id;
        }

        store.SelectedPersonId = id;
        selected = null;
        SyncSelectedRowHighlight();
        detail.Children.Clear();
        var loadingRow = Row(10);
        loadingRow.Children.Add(new ProgressRing { Width = 16, Height = 16, IsActive = true });
        loadingRow.Children.Add(Text("正在读取人员档案…", 13, false, true));
        detail.Children.Add(loadingRow);
        LayoutPanes();
        try
        {
            var person = await Api.GetPersonAsync(id, request.Token);
            if (!Current || request.IsCancellationRequested || leftMode == "outsource")
                return;
            if (person.Id != id)
                throw new InvalidDataException("档案响应与选中人员不一致。");
            selected = person;
            store.RememberRoster([person]);
            SyncSelectedRowHighlight();
            RenderDetail();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (Current && !request.IsCancellationRequested && leftMode != "outsource")
            {
                RenderDetail();
                notice.Text = (readbackReceipt == null ? "" : readbackReceipt + " 档案回读：") + Message(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(detailRequest, request))
                detailRequest = null;
        }
    }

    private void RenderDetail()
    {
        if (leftMode == "outsource")
        {
            RenderOutsourceDetail();
            return;
        }
        detail.Children.Clear();
        LayoutPanes();
        back = null;
        if (store.SelectedPersonId != null)
        {
            back = ActionButton("← 返回人员列表", () =>
            {
                if (busy) return;
                detailRequest?.Cancel();
                selected = null;
                store.SelectedPersonId = null;
                SyncSelectedRowHighlight();
                RenderDetail();
            });
            back.Visibility = ActualWidth < 680 ? Visibility.Visible : Visibility.Collapsed;
            detail.Children.Add(back);
        }

        if (selected is not { } p)
        {
            var empty = Stack(6);
            empty.Padding = new Thickness(0, 32, 0, 0);
            empty.Children.Add(Text("选择左侧同事查看档案", 15, true));
            empty.Children.Add(Text("可在右侧统一查阅任职资料、办理异动、负责店铺与离职交接。", 12.5, false, true));
            detail.Children.Add(empty);
            return;
        }

        var pal = P;
        bool isDisabled = IsDisabledAccount(p);

        // 1. 人物头部：停用账号使用灰阶头像 + 明显停用边界横幅
        var headGrid = new Grid { ColumnSpacing = 12 };
        headGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var identityRow = new Grid { ColumnSpacing = 14, VerticalAlignment = VerticalAlignment.Center };
        identityRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        identityRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        var initial = string.IsNullOrWhiteSpace(p.Name) ? "人" : System.Globalization.StringInfo.GetNextTextElement(p.Name);
        Border avatar;
        if (isDisabled)
        {
            avatar = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(22),
                Background = pal.IsDark ? UiHelpers.Brush(32, 255, 255, 255) : UiHelpers.Brush(22, 0, 0, 0),
                BorderBrush = UiHelpers.Brush(pal.LineStrong),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = initial,
                    FontSize = 19,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(pal.Muted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }
        else
        {
            avatar = UiHelpers.AvatarBadge(initial, 44, pal);
            avatar.VerticalAlignment = VerticalAlignment.Center;
        }
        identityRow.Children.Add(avatar);

        var who = Stack(4);
        who.VerticalAlignment = VerticalAlignment.Center;
        var nameLine = Row(8);
        var nameTb = Text(p.Name, 21, true);
        if (isDisabled) nameTb.Foreground = UiHelpers.Brush(pal.Muted);
        nameLine.Children.Add(nameTb);
        nameLine.Children.Add(UiHelpers.StatusPill(isDisabled ? "已停用" : Label(HrStates, p.HrStatus), pal, S(11)));

        // 清晰标示本人负责的部门 / 小组
        foreach (var n in nodes.Where(x => x.ManagerId == p.Id).Take(2))
            nameLine.Children.Add(MakeRoleBadge((n.Kind == "department" ? "部门负责 · " : "组长 · ") + n.Name, n.Kind == "department"));

        who.Children.Add(nameLine);

        var deptTeam = string.IsNullOrWhiteSpace(p.Team)
            ? Show(p.Department)
            : (string.IsNullOrWhiteSpace(p.Department) ? p.Team : $"{p.Department} / {p.Team}");
        var empTag = p.EmployeeNo.HasValue ? $"工号 #{p.EmployeeNo.Value}" : "工号未录入";
        var subLineText = $"{deptTeam}  ·  {empTag}";
        var subLine = new TextBlock
        {
            Text = subLineText,
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(pal.Muted),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTipService.SetToolTip(subLine, subLineText);
        who.Children.Add(subLine);
        Grid.SetColumn(who, 1);
        identityRow.Children.Add(who);
        headGrid.Children.Add(identityRow);

        var topActions = Row(8);
        topActions.VerticalAlignment = VerticalAlignment.Center;
        if (detailSection == "档案")
        {
            if (DirectoryAdmin && !isDisabled)
                topActions.Children.Add(ActionButton("组织调动", () => Run(() => Membership(p), "正在读取组织目录…")));
            topActions.Children.Add(ActionButton("编辑档案", () => Run(() => Profile(p)), primary: !isDisabled));
        }
        else if (detailSection == "合同")
        {
            if (Manager)
                topActions.Children.Add(ActionButton("+ 新增 / 续签合同", () => Run(() => OpenContractDialogAsync(p, null), "正在保存合同档案…"), primary: true));
        }
        else if (detailSection == "薪酬")
        {
            if (Manager)
                topActions.Children.Add(ActionButton("定薪 / 调薪", () => Run(async () =>
                {
                    var latest = (await FetchEmployeeCompensationsAsync(p.Id, lifetime.Token)).FirstOrDefault();
                    await OpenCompensationDialogAsync(p, latest);
                }, "正在保存薪酬方案…"), primary: true));
        }
        else if (detailSection == "任职异动")
        {
            topActions.Children.Add(ActionButton("登记异动", () => Run(() => Lifecycle(p)), primary: true));
        }
        else if (detailSection == "店铺")
        {
            if (identity?.OaActor?.SuperAdmin == true)
                topActions.Children.Add(ActionButton("访问范围", () => Run(() => Bindings(p), "正在读取店铺访问范围…")));
            topActions.Children.Add(ActionButton("调店 / 交接", () => Run(() => TermChange(p), "正在读取店铺任期数据…"), primary: true));
        }
        Grid.SetColumn(topActions, 1);
        headGrid.Children.Add(topActions);
        detail.Children.Add(headGrid);

        // 停用账号专属隔离提示条（前端明确界限）
        if (isDisabled)
        {
            var disabledGrid = new Grid { ColumnSpacing = 12 };
            disabledGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            disabledGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var dText = Stack(2);
            dText.Children.Add(Text("此账号已停用 · 仅保留历史档案与交接记录", 13, true));
            dText.Children.Add(Text("该成员当前无法登录工作台；如需返聘或恢复权限，请点击右侧启用。", 12, false, true));
            disabledGrid.Children.Add(dText);
            if (DirectoryAdmin && p.Status == "disabled")
            {
                var reactivate = ActionButton("启用账号", () => Run(() => ActivatePerson(p)), primary: true);
                reactivate.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(reactivate, 1);
                disabledGrid.Children.Add(reactivate);
            }
            detail.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Background = pal.IsDark ? UiHelpers.Brush(24, 180, 180, 190) : UiHelpers.Brush(18, 90, 95, 105),
                BorderBrush = UiHelpers.Brush(pal.LineStrong),
                BorderThickness = new Thickness(1),
                Child = disabledGrid
            });
        }

        // 2. 下划线式子页签导航
        var tabBar = new Border
        {
            BorderBrush = UiHelpers.Brush(pal.Line),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        bool showAppGrants = p.Id > 0 && (store.CanManageAppGrants || p.Id == store.CurrentUserId);
        if (!showAppGrants && detailSection == "应用授权")
            detailSection = "档案";
        var sections = new List<string> { "档案", "合同", "薪酬", "任职异动", "店铺", "交接" };
        if (showAppGrants)
            sections.Add("应用授权");
        var tabRow = Row(14);
        foreach (string section in sections)
        {
            bool isOn = detailSection == section;
            var tabStack = new StackPanel { Spacing = 8 };
            tabStack.Children.Add(new TextBlock
            {
                Text = section,
                FontSize = S(13.5),
                FontWeight = isOn ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(isOn ? pal.Fg : pal.Muted)
            });
            tabStack.Children.Add(new Border
            {
                Height = 2,
                CornerRadius = new CornerRadius(1),
                Background = isOn ? UiHelpers.Brush(pal.Accent) : new SolidColorBrush(Colors.Transparent)
            });
            var tabBtn = new Button
            {
                Content = tabStack,
                Padding = new Thickness(2, 4, 2, 0),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            ApplyFlatRowHoverResources(tabBtn, false);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tabBtn, section);
            var cap = section;
            tabBtn.Click += (_, _) =>
            {
                detailSection = cap;
                RenderDetail();
            };
            tabRow.Children.Add(tabBtn);
        }
        tabBar.Child = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
            Content = tabRow
        };
        detail.Children.Add(tabBar);

        if (detailSection == "档案")
        {
            RenderProfileSection(p, pal);
            return;
        }

        if (detailSection == "合同")
        {
            RenderContractsTab(p, pal);
            return;
        }

        if (detailSection == "薪酬")
        {
            RenderCompensationTab(p, pal);
            return;
        }

        if (detailSection == "交接")
        {
            _ = LoadImpactPanel(p);
            return;
        }

        if (detailSection == "店铺")
        {
            _ = LoadCurrentShops(p);
            if (p.Terms is { Count: > 0 })
            {
                var termSection = Stack(8);
                termSection.Children.Add(Eyebrow($"历史任期记录（{p.Terms.Count}）"));
                var termList = Stack(0);
                for (int i = 0; i < p.Terms.Count; i++)
                {
                    var term = p.Terms[i];
                    var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
                    row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                    row.Children.Add(Text(ResolveShopLabel(term.ShopId), 13, true));
                    var range = $"{Show(term.From)} 至 {(string.IsNullOrWhiteSpace(term.To) ? "今" : term.To)}";
                    var right = Row(8);
                    right.Children.Add(new TextBlock
                    {
                        Text = range,
                        FontFamily = FontCatalog.MonospaceFont,
                        FontSize = S(12),
                        Foreground = UiHelpers.Brush(pal.Muted),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    if (term.PendingHandover)
                        right.Children.Add(UiHelpers.StatusPill("待交接", pal, S(10.5)));
                    Grid.SetColumn(right, 1);
                    row.Children.Add(right);

                    termList.Children.Add(new Border
                    {
                        BorderBrush = UiHelpers.Brush(pal.Line),
                        BorderThickness = new Thickness(0, 0, 0, i < p.Terms.Count - 1 ? 1 : 0),
                        Child = row
                    });
                }
                termSection.Children.Add(UiHelpers.Card(termList, pal, new Thickness(0), 10));
                detail.Children.Add(termSection);
            }
            return;
        }

        if (detailSection == "应用授权")
        {
            RenderPersonAppGrantSection(p);
            return;
        }

        // 任职异动：纵向时间轴
        var events = (p.Events ?? []).OrderByDescending(x => x.Day).ThenByDescending(x => x.RecordedAt).ToList();
        if (events.Count == 0)
        {
            var empty = Stack(6);
            empty.Padding = new Thickness(16, 20, 16, 20);
            empty.Children.Add(Text("暂无任职异动记录", 13.5, true));
            empty.Children.Add(Text("点击右上角「登记异动」可录入入职、转正、调薪或离职记录。", 12.5, false, true));
            detail.Children.Add(UiHelpers.Card(empty, pal, new Thickness(0), 10));
            return;
        }

        var timeline = Stack(0);
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            var fields = new[]
            {
                e.OrgFrom,
                e.OrgTo,
                e.OldJob,
                e.Job,
                e.OldLevel,
                e.Level,
                string.Join("、", (e.FromShops ?? []).Select(ResolveShopLabel)),
                string.Join("、", (e.Shops ?? []).Select(ResolveShopLabel)),
                e.TargetId > 0 ? $"接手人：{store.ResolvePersonName(e.TargetId)}" : null,
                e.Note
            };
            var itemGrid = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 11, 14, 11) };
            itemGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            itemGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

            var dot = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = i == 0 ? UiHelpers.Brush(pal.Accent) : UiHelpers.Brush(pal.LineStrong),
                Margin = new Thickness(0, 6, 0, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            itemGrid.Children.Add(dot);

            var content = Stack(4);
            var meta = Row(8);
            meta.Children.Add(new TextBlock
            {
                Text = e.Day,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(pal.Fg),
                VerticalAlignment = VerticalAlignment.Center
            });
            meta.Children.Add(UiHelpers.StatusPill(Label(ChangeNames, e.Kind), pal, S(10.5)));
            var actorTb = Text($"经办：{store.ResolvePersonName(e.ActorId)}", 12, false, true);
            actorTb.VerticalAlignment = VerticalAlignment.Center;
            meta.Children.Add(actorTb);
            content.Children.Add(meta);

            var body = string.Join(" · ", fields.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (!string.IsNullOrWhiteSpace(body))
                content.Children.Add(Text(body, 12.5, false, true));

            Grid.SetColumn(content, 1);
            itemGrid.Children.Add(content);

            timeline.Children.Add(new Border
            {
                BorderBrush = UiHelpers.Brush(pal.Line),
                BorderThickness = new Thickness(0, 0, 0, i < events.Count - 1 ? 1 : 0),
                Child = itemGrid
            });
        }
        detail.Children.Add(UiHelpers.Card(timeline, pal, new Thickness(0), 10));
    }

    private void RenderProfileSection(OaPersonDto p, ThemePalette pal)
    {
        // 分区 0：人-店直联摘要（档案页直接可见本人负责的店铺，一键跳转调店）
        var shopPreviewHost = Stack(8);
        detail.Children.Add(shopPreviewHost);
        _ = LoadProfileShopsPreview(p, shopPreviewHost);

        // 分区 1：任职与归属
        var jobSection = Stack(8);
        jobSection.Children.Add(Eyebrow("任职与归属"));
        var jobGrid = new Grid();
        jobGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        jobGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        var jobFields = new (string Label, string Value, bool Mono)[]
        {
            ("岗位", Show(p.JobTitle), false),
            ("直属主管", Show(p.ManagerName), false),
            ("用工类型", Label(Employment, p.EmploymentType), false),
            ("成本中心", Show(p.CostCenter), false),
            ("职级", Show(p.JobLevel), false),
            ("入职日期", Show(p.Joined), !string.IsNullOrWhiteSpace(p.Joined)),
            ("转正日期", Show(p.Confirmed), !string.IsNullOrWhiteSpace(p.Confirmed)),
            ("离职日期", Show(p.Left), !string.IsNullOrWhiteSpace(p.Left))
        };

        int rowCount = (jobFields.Length + 1) / 2;
        for (int r = 0; r < rowCount; r++)
            jobGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });

        for (int i = 0; i < jobFields.Length; i++)
        {
            var (lbl, val, mono) = jobFields[i];
            int r = i / 2, c = i % 2;
            var cell = Stack(3);
            cell.Children.Add(Text(lbl, 11.5, false, true));
            cell.Children.Add(new TextBlock
            {
                Text = val,
                FontFamily = mono ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
                FontSize = S(13.5),
                FontWeight = val == "—" ? FontWeights.Normal : FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(val == "—" ? pal.Muted : pal.Fg),
                TextWrapping = TextWrapping.Wrap
            });
            var cellWrap = new Border
            {
                Padding = new Thickness(16, 11, 16, 11),
                BorderBrush = UiHelpers.Brush(pal.Line),
                BorderThickness = new Thickness(c == 1 ? 1 : 0, 0, 0, r < rowCount - 1 ? 1 : 0),
                Child = cell
            };
            Grid.SetRow(cellWrap, r);
            Grid.SetColumn(cellWrap, c);
            jobGrid.Children.Add(cellWrap);
        }
        jobSection.Children.Add(UiHelpers.Card(jobGrid, pal, new Thickness(0), 10));
        detail.Children.Add(jobSection);

        // 分区 2：联系与账号权限
        var contactSection = Stack(8);
        contactSection.Children.Add(Eyebrow("联系与账号"));
        var rowsStack = Stack(0);

        void AddKvRow(string label, FrameworkElement valueEl, bool hasBottomBorder)
        {
            var g = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 10, 16, 10) };
            g.ColumnDefinitions.Add(new() { Width = new(96) });
            g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            var k = Text(label, 12.5, false, true);
            k.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(k);
            Grid.SetColumn(valueEl, 1);
            g.Children.Add(valueEl);
            rowsStack.Children.Add(new Border
            {
                BorderBrush = UiHelpers.Brush(pal.Line),
                BorderThickness = new Thickness(0, 0, 0, hasBottomBorder ? 1 : 0),
                Child = g
            });
        }

        AddKvRow("联系电话", new TextBlock
        {
            Text = Show(p.Mobile),
            FontFamily = !string.IsNullOrWhiteSpace(p.Mobile) ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
            FontSize = S(13),
            Foreground = UiHelpers.Brush(string.IsNullOrWhiteSpace(p.Mobile) ? pal.Muted : pal.Fg),
            IsTextSelectionEnabled = true,
            VerticalAlignment = VerticalAlignment.Center
        }, true);

        AddKvRow("电子邮箱", new TextBlock
        {
            Text = Show(p.Email),
            FontFamily = !string.IsNullOrWhiteSpace(p.Email) ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
            FontSize = S(13),
            Foreground = UiHelpers.Brush(string.IsNullOrWhiteSpace(p.Email) ? pal.Muted : pal.Fg),
            IsTextSelectionEnabled = true,
            VerticalAlignment = VerticalAlignment.Center
        }, true);

        var acctWrap = Row(8);
        acctWrap.VerticalAlignment = VerticalAlignment.Center;
        acctWrap.Children.Add(UiHelpers.StatusPill(Label(AccountStates, p.Status), pal, S(11)));
        AddKvRow("账号状态", acctWrap, true);

        var roles = MapRoleList(p.Roles);
        FrameworkElement roleContent;
        if (roles.Count == 0)
        {
            roleContent = Text("—", 13, false, true);
        }
        else if (roles.Count <= 4)
        {
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var role in roles)
            {
                chips.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(8, 2, 8, 2),
                    Background = pal.IsDark ? UiHelpers.Brush(16, 255, 255, 255) : UiHelpers.Brush(12, 0, 0, 0),
                    BorderBrush = UiHelpers.Brush(pal.Line),
                    BorderThickness = new Thickness(1),
                    Child = Text(role, 12)
                });
            }
            roleContent = chips;
        }
        else
        {
            roleContent = Text(string.Join("、", roles), 13);
        }

        bool hasEmergency = p.EmergencyContact != null && (!string.IsNullOrWhiteSpace(p.EmergencyContact.Name) || !string.IsNullOrWhiteSpace(p.EmergencyContact.Phone));
        AddKvRow("系统角色", roleContent, hasEmergency);

        if (hasEmergency && p.EmergencyContact is { } ec)
        {
            var ecParts = new[] { ec.Name, ec.Relationship, ec.Phone }.Where(x => !string.IsNullOrWhiteSpace(x));
            AddKvRow("紧急联系人", Text(string.Join(" · ", ecParts), 13), false);
        }

        contactSection.Children.Add(UiHelpers.Card(rowsStack, pal, new Thickness(0), 10));
        detail.Children.Add(contactSection);

        // 分区 3：个人敏感扩展档案与入职材料（支持明文切换与维护）
        RenderExtendedArchiveHost(p, pal);
    }

    private string ResolveShopLabel(string? shopId)
    {
        if (string.IsNullOrWhiteSpace(shopId)) return "—";
        if (shopLabels.TryGetValue(shopId, out var cached) && !string.IsNullOrWhiteSpace(cached))
            return cached;
        var resolved = store.ResolveShopName(shopId);
        return resolved.StartsWith("店铺 #", StringComparison.Ordinal) ? $"店铺 #{shopId}" : $"{resolved} · {shopId}";
    }

    private void CacheShopLabels(IEnumerable<ShopOption>? options)
    {
        if (options == null) return;
        foreach (var opt in options)
        {
            if (!string.IsNullOrWhiteSpace(opt.Id) && !string.IsNullOrWhiteSpace(opt.Name))
                shopLabels[opt.Id] = opt.Label;
        }
    }

    private void RenderPersonAppGrantSection(OaPersonDto person)
    {
        if (person.Id <= 0)
        {
            detail.Children.Add(Text("该档案还没有有效的用户编号，暂时不能配置应用授权。", 13, false, true));
            return;
        }

        detail.Children.Add(Text("在这里开关这名同事的工作台应用。店铺范围为「仅负责的店铺」时，可直接管理负责店铺。", 12.5, false, true));
        var editor = EnsurePersonGrantEditor();
        detail.Children.Add(editor);
        editor.LoadForUser(person.Id, person.Name);
    }

    private AppGrantEditorControl EnsurePersonGrantEditor()
    {
        personGrantEditor = new AppGrantEditorControl(store, () =>
        {
            if (selected is { Id: > 0 } person)
                OpenPersonShopBindings(person.Id);
        });
        return personGrantEditor;
    }

    private AppGrantEditorControl EnsureOutsourceGrantEditor()
    {
        outsourceGrantEditor = new AppGrantEditorControl(store, () =>
        {
            if (selectedOutsource is { UserId: > 0 } prof)
                OpenPersonShopBindings(prof.UserId);
        });
        return outsourceGrantEditor;
    }

    /// <summary>从应用授权里的「管理负责店铺」切到该同事的店铺责任页。</summary>
    private void OpenPersonShopBindings(long userId)
    {
        if (userId <= 0)
            return;
        outsourceGeneration++;
        try { outsourceRequest?.Cancel(); } catch { }
        detailSection = "店铺";
        selectedDetailId = userId;
        store.SelectedPersonId = userId;
        if (leftMode == "outsource")
        {
            leftMode = "org";
            RenderLeftModeSwitcher();
            SyncLeftModeHeaders();
            RenderOrganizations();
            UpdateScopeSummary();
            _ = LoadRoster();
        }
        _ = LoadPerson(userId);
    }

    private void RenderOutsourceRailHint()
    {
        organizations.Children.Clear();
        var hint = Stack(6);
        hint.Padding = new Thickness(8, 8, 8, 8);
        hint.Children.Add(Text("选定一名设计师后，右侧可同时改定级档案，并开关定制交稿台、计件与结算等应用。", 12, false, true));
        organizations.Children.Add(hint);
    }

    private void ShowOutsourceLoading()
    {
        rows.Children.Clear();
        var loading = Row(8);
        loading.Padding = new Thickness(14, 18, 14, 12);
        loading.Children.Add(new ProgressRing { Width = 14, Height = 14, IsActive = true });
        loading.Children.Add(Text("正在读取定级档案…", 12.5, false, true));
        rows.Children.Add(loading);
    }

    private async Task LoadOutsourceProfilesAsync(long? preferUserId = null)
    {
        if (leftMode != "outsource")
            return;
        var generation = ++outsourceGeneration;
        try { outsourceRequest?.Cancel(); } catch { }
        var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        outsourceRequest = request;
        var token = request.Token;
        outsourceLoading = true;
        var keepId = preferUserId ?? selectedOutsource?.UserId;
        if (outsourceProfiles.Count == 0)
        {
            ShowOutsourceLoading();
            if (selectedOutsource == null)
                RenderOutsourceDetail();
        }
        UpdateScopeSummary();
        try
        {
            var q = outsourceSearchBox.Text.Trim();
            var page = await store.Api.WorkbenchAdmin.ListProfilesAsync(
                string.IsNullOrWhiteSpace(q) ? null : q,
                page: 1,
                pageSize: 100,
                ct: token);
            if (generation != outsourceGeneration || token.IsCancellationRequested || !Current || leftMode != "outsource")
                return;
            outsourceProfiles = page.Data ?? [];
            selectedOutsource = keepId is long uid
                ? outsourceProfiles.FirstOrDefault(x => x.UserId == uid)
                : null;
            if (selectedOutsource == null && outsourceProfiles.Count > 0 && ActualWidth >= 680)
                selectedOutsource = outsourceProfiles[0];
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || generation != outsourceGeneration)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation == outsourceGeneration && Current && leftMode == "outsource")
            {
                outsourceProfiles = [];
                selectedOutsource = null;
                notice.Text = Message(ex);
            }
        }
        finally
        {
            if (generation == outsourceGeneration)
            {
                outsourceLoading = false;
                if (Current && leftMode == "outsource" && !token.IsCancellationRequested)
                {
                    RenderOutsourceList();
                    RenderOutsourceDetail();
                    UpdateScopeSummary();
                }
                if (ReferenceEquals(outsourceRequest, request))
                    outsourceRequest = null;
            }
        }
    }

    private void RenderOutsourceList()
    {
        if (leftMode != "outsource")
            return;
        rows.Children.Clear();
        var pal = P;
        rows.Children.Add(MakeSectionHeader(outsourceProfiles.Count > 0 ? $"定级档案（{outsourceProfiles.Count} 人）" : "定级档案", pal));
        if (outsourceProfiles.Count == 0)
        {
            var empty = Stack(6);
            empty.Padding = new Thickness(16, 28, 16, 20);
            empty.Children.Add(Text(string.IsNullOrWhiteSpace(outsourceSearchBox.Text) ? "暂无工作台定级档案。" : "没有匹配的定级档案。", 13.5, true));
            empty.Children.Add(Text("可搜索姓名、人员编号或职级。全职与外包设计师都会出现在这里。", 12.5, false, true));
            rows.Children.Add(empty);
            return;
        }

        foreach (var prof in outsourceProfiles)
            rows.Children.Add(MakeOutsourceProfileRow(prof));
    }

    private Border MakeOutsourceProfileRow(AssetWorkbenchProfileDto prof)
    {
        var pal = P;
        bool on = selectedOutsource?.UserId == prof.UserId && prof.UserId > 0;
        var rowGrid = new Grid { ColumnSpacing = 8 };
        rowGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        rowGrid.Children.Add(new Border
        {
            Width = 3,
            Height = 28,
            CornerRadius = new CornerRadius(1.5),
            Background = on ? UiHelpers.Brush(pal.Accent) : new SolidColorBrush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center
        });

        var name = string.IsNullOrWhiteSpace(prof.RealName) ? $"用户 {prof.UserId}" : prof.RealName;
        var no = string.IsNullOrWhiteSpace(prof.PersonnelNo) ? $"UID {prof.UserId}" : prof.PersonnelNo;
        var grade = string.IsNullOrWhiteSpace(prof.JobGrade) ? "未定级" : prof.JobGrade;
        var info = Stack(3);
        info.VerticalAlignment = VerticalAlignment.Center;
        info.Children.Add(Text(name, 14, true));
        var sub = Text($"{no} · {WorkspaceStore.MapWorkerTypeLabel(prof.WorkerType)} · {grade}", 12, false, true);
        sub.TextTrimming = TextTrimming.CharacterEllipsis;
        info.Children.Add(sub);
        Grid.SetColumn(info, 1);
        rowGrid.Children.Add(info);

        var vis = prof.SettlementVisible != false;
        var pill = UiHelpers.StatusPill(vis ? "结算可见" : "金额已隐藏", pal, S(10.5));
        pill.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(pill, 2);
        rowGrid.Children.Add(pill);

        var button = new Button
        {
            Tag = prof.UserId,
            Content = rowGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(11, 10, 12, 10),
            CornerRadius = new CornerRadius(0),
            Background = on ? UiHelpers.Brush(pal.AccentSoft) : new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        ApplyFlatRowHoverResources(button, on);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
        var cap = prof;
        button.Click += (_, _) =>
        {
            selectedOutsource = cap;
            RenderOutsourceList();
            RenderOutsourceDetail();
        };

        return new Border
        {
            BorderBrush = UiHelpers.Brush(pal.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = button
        };
    }

    private void RenderOutsourceDetail()
    {
        if (leftMode != "outsource")
            return;
        detail.Children.Clear();
        outsourceBack = null;
        LayoutPanes();

        var prof = selectedOutsource;
        if (prof == null || prof.UserId <= 0)
        {
            var empty = Stack(6);
            empty.Padding = new Thickness(0, 32, 0, 0);
            empty.Children.Add(Text("选择一条定级档案", 15, true));
            empty.Children.Add(Text("可在同一页维护职级、客户端结算金额可见性，以及定制交稿台、计件与结算等应用开关。", 12.5, false, true));
            detail.Children.Add(empty);
            LayoutPanes();
            return;
        }

        var pal = P;
        outsourceBack = ActionButton("← 返回定级列表", () =>
        {
            selectedOutsource = null;
            RenderOutsourceList();
            RenderOutsourceDetail();
        });
        outsourceBack.Visibility = ActualWidth < 680 ? Visibility.Visible : Visibility.Collapsed;
        detail.Children.Add(outsourceBack);

        var name = string.IsNullOrWhiteSpace(prof.RealName) ? $"用户 {prof.UserId}" : prof.RealName;
        var grade = string.IsNullOrWhiteSpace(prof.JobGrade) ? "未定级" : prof.JobGrade;
        var vis = prof.SettlementVisible != false;
        var summary = Stack(10);
        summary.Children.Add(Text(name, 21, true));
        var meta = Row(8);
        meta.Children.Add(UiHelpers.StatusPill(WorkspaceStore.MapWorkerTypeLabel(prof.WorkerType), pal, S(11)));
        meta.Children.Add(UiHelpers.StatusPill(grade, pal, S(11)));
        meta.Children.Add(UiHelpers.StatusPill(vis ? "结算可见" : "金额已隐藏", pal, S(11)));
        if (prof.AccessDisabled)
            meta.Children.Add(UiHelpers.StatusPill("账号停用", pal, S(11)));
        summary.Children.Add(meta);
        summary.Children.Add(new TextBlock
        {
            Text = $"人员编号 {Show(prof.PersonnelNo)}    ·    UID {prof.UserId}",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(12),
            Foreground = UiHelpers.Brush(pal.Muted),
            TextWrapping = TextWrapping.Wrap
        });

        var actions = Row(8);
        var cap = prof;
        actions.Children.Add(ActionButton("编辑定级档案", () => _ = EditOutsourceProfileAsync(cap), primary: true));
        actions.Children.Add(ActionButton(vis ? "隐藏客户端结算金额" : "恢复客户端结算金额", () => _ = ToggleOutsourceVisibilityAsync(cap)));
        summary.Children.Add(actions);
        detail.Children.Add(UiHelpers.Card(summary, pal));

        detail.Children.Add(Eyebrow("工作台应用授权"));
        var editor = EnsureOutsourceGrantEditor();
        detail.Children.Add(editor);
        editor.LoadForUser(prof.UserId, name);
        LayoutPanes();
    }

    private async Task EditOutsourceProfileAsync(AssetWorkbenchProfileDto prof)
    {
        if (XamlRoot == null)
        {
            store.ShowToast("窗口尚未就绪，请稍后再编辑定级档案", "warn");
            return;
        }
        try
        {
            await SettlementWorkbenchDialogs.ShowEditProfileDialogAsync(store, XamlRoot, prof);
        }
        catch (Exception ex)
        {
            store.ShowToast($"打开定级档案失败：{ex.Message}", "warn");
            return;
        }
        if (leftMode == "outsource")
            await LoadOutsourceProfilesAsync(prof.UserId);
    }

    private async Task ToggleOutsourceVisibilityAsync(AssetWorkbenchProfileDto prof)
    {
        var vis = prof.SettlementVisible != false;
        try
        {
            await store.Api.WorkbenchAdmin.SetSettlementVisibilityAsync(prof.UserId, !vis);
            store.ShowToast($"已将「{prof.RealName}」结算页设为{(!vis ? "可见" : "隐藏")}", "checkmark");
            if (leftMode == "outsource")
                await LoadOutsourceProfilesAsync(prof.UserId);
        }
        catch (Exception ex)
        {
            store.ShowToast($"切换可见性失败：{ex.Message}", "warn");
        }
    }
}
