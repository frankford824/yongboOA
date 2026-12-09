using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;
using YongboOA.Core.Services;

namespace YongboOA.App.Views;

/// <summary>
/// 员工入职办理专属工作台：入职发起、多级审批、员工档案与材料核验、
/// 劳动/劳务合同签署、薪酬体系定薪，以及运营工作台账号自动/手动分配。
/// </summary>
public sealed partial class PersonnelView
{
    private string topWorkspaceMode = "roster"; // "roster" | "onboarding"
    private Border? modeSwitcherHost;
    private Button? newOnboardingBtn;
    private Button? presetManageBtn;
    private Grid? onboardingRoot;

    private readonly StackPanel onboardingStatusStrip = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly StackPanel onboardingListPanel = new() { Spacing = 8, Padding = new Thickness(12, 10, 12, 14) };
    private readonly StackPanel onboardingDetailPanel = new() { Spacing = 16, Padding = new Thickness(26, 20, 26, 28) };
    private readonly TextBox onboardingSearchBox = new() { PlaceholderText = "搜索姓名、单号、岗位或手机号…" };

    private string onboardingStatusFilter = "all";
    private int onboardingActiveStep = 1; // 1=审批 2=档案 3=合同 4=薪酬 5=账号
    private List<OnboardingCaseDto> onboardingCases = [];
    private Dictionary<string, int> onboardingCounts = new(StringComparer.OrdinalIgnoreCase);
    private OnboardingCaseDto? selectedOnboarding;
    private AccountProvisionPreviewDto? activeProvisionPreview;
    private bool revealOnboardingArchiveId;
    private bool revealProvisionPassword;
    private string provisionModeSelection = "auto"; // auto | manual | skip
    private bool onboardingLoadedOnce;

    private static readonly (string Key, string Label)[] OnboardingFilterTabs =
    [
        ("all", "全部"),
        (OnboardingStatus.PendingApproval, "审批中"),
        (OnboardingStatus.PreOnboarding, "待报到"),
        (OnboardingStatus.Provisioning, "办理中"),
        (OnboardingStatus.Completed, "已入职"),
        (OnboardingStatus.Cancelled, "已终止")
    ];

    private static readonly (int Step, string Key, string Title, string Sub)[] OnboardingSteps =
    [
        (1, "approval", "入职审批", "审批流与 Offer"),
        (2, "profile", "员工档案", "扩展信息与材料"),
        (3, "contract", "劳动 / 劳务合同", "签约主体与期限"),
        (4, "compensation", "薪酬体系", "定薪与五险一金"),
        (5, "account", "工作台账号", "自动 / 手动分配")
    ];

    private static readonly (string Key, string Label)[] AssignableRoles =
    [
        ("operator", "运营"),
        ("designer", "设计师"),
        ("purchase", "采购"),
        ("warehouse", "云仓"),
        ("finance", "财务"),
        ("hr", "人事"),
        ("member", "成员"),
        ("admin", "管理员")
    ];

    // ==================== 顶栏模式切换器 ====================

    private Border BuildTopModeSwitcher()
    {
        var p = P;
        modeSwitcherHost = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(3),
            Background = p.IsDark ? UiHelpers.Brush(14, 255, 255, 255) : UiHelpers.Brush(10, 0, 0, 0),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderTopModeSwitcher();
        return modeSwitcherHost;
    }

    private void RenderTopModeSwitcher()
    {
        if (modeSwitcherHost == null) return;
        var p = P;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        int pendingCount =
            (onboardingCounts.TryGetValue(OnboardingStatus.PendingApproval, out var c1) ? c1 : 0)
            + (onboardingCounts.TryGetValue(OnboardingStatus.PreOnboarding, out var c2) ? c2 : 0)
            + (onboardingCounts.TryGetValue(OnboardingStatus.Provisioning, out var c3) ? c3 : 0);

        void AddTab(string mode, string label, int badge = 0)
        {
            bool on = topWorkspaceMode == mode;
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = S(12.5),
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(on ? p.Fg : p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (badge > 0)
            {
                content.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(99),
                    Padding = new Thickness(6, 0.5, 6, 0.5),
                    Background = on ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.AccentSoft),
                    Child = new TextBlock
                    {
                        Text = badge.ToString(),
                        FontSize = S(10.5),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(on ? Colors.White : UiHelpers.ToColor(p.AccentFg))
                    }
                });
            }

            var btn = new Button
            {
                Content = content,
                Padding = new Thickness(12, 5, 12, 5),
                MinHeight = 28,
                CornerRadius = new CornerRadius(6),
                Background = on ? UiHelpers.Brush(p.Card) : new SolidColorBrush(Colors.Transparent),
                BorderBrush = on ? UiHelpers.Brush(p.LineStrong) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(1)
            };
            ApplyFlatRowHoverResources(btn, on);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);
            btn.Click += (_, _) => SwitchTopWorkspaceMode(mode);
            row.Children.Add(btn);
        }

        AddTab("roster", "在职花名册");
        AddTab("onboarding", "入职办理", pendingCount);
        modeSwitcherHost.Child = row;
    }

    private void SwitchTopWorkspaceMode(string mode)
    {
        if (topWorkspaceMode == mode) return;
        topWorkspaceMode = mode;
        bool isOnboarding = mode == "onboarding";

        columns.Visibility = isOnboarding ? Visibility.Collapsed : Visibility.Visible;
        if (onboardingRoot != null) onboardingRoot.Visibility = isOnboarding ? Visibility.Visible : Visibility.Collapsed;

        // 顶栏右侧动作按模式切换
        if (sheetBtn != null) sheetBtn.Visibility = isOnboarding ? Visibility.Collapsed : Visibility.Visible;
        if (addAccount != null) addAccount.Visibility = isOnboarding ? Visibility.Collapsed : Visibility.Visible;
        if (presetManageBtn != null) presetManageBtn.Visibility = isOnboarding ? Visibility.Visible : Visibility.Collapsed;
        if (newOnboardingBtn != null) newOnboardingBtn.Visibility = isOnboarding ? Visibility.Visible : Visibility.Collapsed;

        scopeSummary.Visibility = isOnboarding ? Visibility.Collapsed : Visibility.Visible;
        RenderTopModeSwitcher();

        if (isOnboarding)
            _ = RefreshOnboardingWorkspaceAsync();
    }

    // ==================== 入职办理工作台主结构 ====================

    private Grid BuildOnboardingWorkspace()
    {
        var p = P;
        var root = new Grid { Visibility = Visibility.Collapsed };
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

        // 1. 顶部状态筛选与搜索栏
        var filterBar = new Border
        {
            Padding = new Thickness(22, 10, 22, 10),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Background = UiHelpers.Brush(p.Main)
        };
        var filterGrid = new Grid { ColumnSpacing = 12 };
        filterGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        filterGrid.ColumnDefinitions.Add(new() { Width = new(240) });

        var leftScroller = new ScrollViewer
        {
            Content = onboardingStatusStrip,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        filterGrid.Children.Add(leftScroller);

        onboardingSearchBox.FontSize = S(12.5);
        onboardingSearchBox.VerticalAlignment = VerticalAlignment.Center;
        onboardingSearchBox.TextChanged += (_, _) => _ = RefreshOnboardingWorkspaceAsync(keepSelection: true);
        Grid.SetColumn(onboardingSearchBox, 1);
        filterGrid.Children.Add(onboardingSearchBox);

        filterBar.Child = filterGrid;
        root.Children.Add(filterBar);

        // 2. 左右分栏：左侧入职单队列（336px） + 右侧 5 步办理台（Star）
        var body = new Grid();
        body.ColumnDefinitions.Add(new() { Width = new(336) });
        body.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        var leftPane = new Border
        {
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = Scroll(onboardingListPanel)
        };
        body.Children.Add(leftPane);

        var rightPane = new Border
        {
            Background = UiHelpers.Brush(p.Main),
            Child = Scroll(onboardingDetailPanel)
        };
        Grid.SetColumn(rightPane, 1);
        body.Children.Add(rightPane);

        Grid.SetRow(body, 1);
        root.Children.Add(body);

        onboardingRoot = root;
        return root;
    }

    // ==================== 数据读取（真实 API 优先 + 404 本地沙盒无缝降级） ====================

    private async Task<OnboardingCasesPageDto> FetchOnboardingCasesAsync(string? status, string? q, CancellationToken ct)
    {
        try
        {
            var statusArg = string.Equals(status, "all", StringComparison.OrdinalIgnoreCase) ? null : status;
            var res = await store.Api.Onboarding.ListCasesAsync(statusArg, null, q, 1, 50, ct);
            onboardingPreviewMode = false;
            return res;
        }
        catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
        {
            onboardingPreviewMode = true;
            return onboardingPreview.ListCases(status, q);
        }
    }

    private async Task RefreshOnboardingWorkspaceAsync(bool keepSelection = true, string? selectCaseId = null)
    {
        try
        {
            var page = await FetchOnboardingCasesAsync(onboardingStatusFilter, onboardingSearchBox.Text.Trim(), lifetime.Token);
            if (!active) return;

            onboardingLoadedOnce = true;
            onboardingCases = page.Items;
            onboardingCounts = page.Counts;

            string? targetId = selectCaseId ?? (keepSelection ? selectedOnboarding?.Id : null);
            selectedOnboarding = onboardingCases.FirstOrDefault(x => x.Id == targetId) ?? onboardingCases.FirstOrDefault();
            if (selectedOnboarding != null)
            {
                provisionModeSelection = string.IsNullOrWhiteSpace(selectedOnboarding.AccountProvisionMode) ? "auto" : selectedOnboarding.AccountProvisionMode;
                if (selectCaseId != null)
                    onboardingActiveStep = RecommendStepForCase(selectedOnboarding);
            }

            RenderTopModeSwitcher();
            RenderOnboardingStatusStrip();
            RenderOnboardingList();
            RenderOnboardingDetail();

            if (selectedOnboarding != null && onboardingActiveStep == 5 && selectedOnboarding.ProvisionResult == null)
                _ = LoadProvisionPreviewAsync(selectedOnboarding.Id);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            notice.Text = $"加载入职办理列表失败：{ex.Message}";
        }
    }

    private static int RecommendStepForCase(OnboardingCaseDto c)
    {
        if (c.Status is OnboardingStatus.Draft or OnboardingStatus.PendingApproval) return 1;
        if (c.Status == OnboardingStatus.PreOnboarding) return 2;
        if (c.Status == OnboardingStatus.Provisioning)
        {
            if (c.Checklists.Any(x => x.ItemKey == "profile" && x.Status == "pending")) return 2;
            if (c.Checklists.Any(x => x.ItemKey == "contract" && x.Status == "pending")) return 3;
            if (c.Checklists.Any(x => x.ItemKey == "compensation" && x.Status == "pending")) return 4;
            return 5;
        }
        return 1;
    }

    // ==================== 顶部状态筛选条 ====================

    private void RenderOnboardingStatusStrip()
    {
        var p = P;
        onboardingStatusStrip.Children.Clear();
        foreach (var (key, label) in OnboardingFilterTabs)
        {
            bool on = string.Equals(onboardingStatusFilter, key, StringComparison.OrdinalIgnoreCase);
            int count = onboardingCounts.TryGetValue(key, out var c) ? c : 0;
            var content = Row(5);
            content.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = S(12),
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(on ? p.AccentFg : p.Fg)
            });
            if (count > 0 || key == "all")
            {
                content.Children.Add(new TextBlock
                {
                    Text = count.ToString(),
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(11),
                    Foreground = UiHelpers.Brush(on ? p.AccentFg : p.Muted)
                });
            }

            var btn = new Button
            {
                Content = content,
                Padding = new Thickness(10, 4, 10, 4),
                MinHeight = 28,
                CornerRadius = new CornerRadius(99),
                Background = on ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                BorderBrush = UiHelpers.Brush(on ? p.AccentLine : p.Line),
                BorderThickness = new Thickness(1)
            };
            ApplyFlatRowHoverResources(btn, on);
            var cap = key;
            btn.Click += (_, _) =>
            {
                onboardingStatusFilter = cap;
                _ = RefreshOnboardingWorkspaceAsync(keepSelection: false);
            };
            onboardingStatusStrip.Children.Add(btn);
        }

        if (onboardingPreviewMode)
            onboardingStatusStrip.Children.Add(MakePreviewModePill(p));
    }

    // ==================== 左侧入职办理队列 ====================

    private void RenderOnboardingList()
    {
        var p = P;
        onboardingListPanel.Children.Clear();

        if (onboardingCases.Count == 0)
        {
            var empty = Stack(8);
            empty.Padding = new Thickness(16, 40, 16, 40);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(Text("当前筛选下暂无入职办理单", 13.5, true));
            empty.Children.Add(Text("点击右上角「+ 发起入职」创建新的候选人入职流程。", 12, false, true));
            onboardingListPanel.Children.Add(empty);
            return;
        }

        foreach (var item in onboardingCases)
        {
            bool activeRow = selectedOnboarding?.Id == item.Id;
            var card = Stack(8);

            // Row 1: 单号 + 状态胶囊
            var top = new Grid { ColumnSpacing = 8 };
            top.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            top.Children.Add(new TextBlock
            {
                Text = item.CaseNo,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
            var statusPill = MakeOnboardingStatusPill(item.Status, p);
            Grid.SetColumn(statusPill, 1);
            top.Children.Add(statusPill);
            card.Children.Add(top);

            // Row 2: 候选人姓名 + 岗位
            var nameRow = Row(8);
            nameRow.VerticalAlignment = VerticalAlignment.Center;
            nameRow.Children.Add(Text(item.CandidateName, 14.5, true));
            nameRow.Children.Add(Text(item.JobTitle, 12.5, false, true));
            card.Children.Add(nameRow);

            // Row 3: 部门·小组 + 到岗日
            var metaRow = new Grid { ColumnSpacing = 6 };
            metaRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            metaRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            metaRow.Children.Add(new TextBlock
            {
                Text = $"{item.DepartmentName} · {item.TeamName}",
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var joinTb = new TextBlock
            {
                Text = $"到岗 {item.ActualJoinDate ?? item.PlannedJoinDate}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted)
            };
            Grid.SetColumn(joinTb, 1);
            metaRow.Children.Add(joinTb);
            card.Children.Add(metaRow);

            // Row 4: 4 格微型办理进度条（档案 / 合同 / 薪酬 / 账号）
            var progressRow = new Grid { ColumnSpacing = 8 };
            progressRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            progressRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

            var bars = new Grid { ColumnSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
            int segCount = Math.Max(4, item.Checklists.Count);
            for (int i = 0; i < segCount; i++)
            {
                bars.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                var cl = i < item.Checklists.Count ? item.Checklists[i] : null;
                bool done = cl?.Status is "done" or "waived";
                var seg = new Border
                {
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    Background = done
                        ? UiHelpers.Brush(p.Good)
                        : (p.IsDark ? UiHelpers.Brush(26, 255, 255, 255) : UiHelpers.Brush(20, 0, 0, 0))
                };
                Grid.SetColumn(seg, i);
                bars.Children.Add(seg);
            }
            progressRow.Children.Add(bars);

            var ratioTb = new TextBlock
            {
                Text = $"{item.CompletedChecklistCount}/{item.TotalChecklistCount}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(item.CompletedChecklistCount == item.TotalChecklistCount && item.TotalChecklistCount > 0 ? p.Good : p.Muted)
            };
            Grid.SetColumn(ratioTb, 1);
            progressRow.Children.Add(ratioTb);
            card.Children.Add(progressRow);

            var itemBtn = new Button
            {
                Content = card,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12, 11, 12, 11),
                CornerRadius = new CornerRadius(10),
                Background = activeRow ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Card),
                BorderBrush = activeRow ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(activeRow ? 1.5 : 1)
            };
            ApplyFlatRowHoverResources(itemBtn, activeRow);
            var captured = item;
            itemBtn.Click += (_, _) =>
            {
                selectedOnboarding = captured;
                activeProvisionPreview = null;
                provisionModeSelection = string.IsNullOrWhiteSpace(captured.AccountProvisionMode) ? "auto" : captured.AccountProvisionMode;
                onboardingActiveStep = RecommendStepForCase(captured);
                RenderOnboardingList();
                RenderOnboardingDetail();
                if (onboardingActiveStep == 5 && captured.ProvisionResult == null)
                    _ = LoadProvisionPreviewAsync(captured.Id);
            };
            onboardingListPanel.Children.Add(itemBtn);
        }
    }

    // ==================== 右侧 5 步办理工作台 ====================

    private void RenderOnboardingDetail()
    {
        var p = P;
        onboardingDetailPanel.Children.Clear();

        if (selectedOnboarding == null)
        {
            var empty = Stack(10);
            empty.Padding = new Thickness(24, 60, 24, 60);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(Text("选择左侧入职单开始办理", 16, true));
            empty.Children.Add(Text("支持完整闭环：入职审批 → 员工档案与材料 → 劳动/劳务合同 → 薪酬体系 → 运营工作台自动/手动开号。", 13, false, true));
            onboardingDetailPanel.Children.Add(empty);
            return;
        }

        var c = selectedOnboarding;

        // 1. 候选人头部英雄卡 + 主操作按钮
        var headGrid = new Grid { ColumnSpacing = 16 };
        headGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var idRow = new Grid { ColumnSpacing = 14 };
        idRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        idRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        var monogram = string.IsNullOrWhiteSpace(c.CandidateName) ? "?" : c.CandidateName.Trim()[..1];
        idRow.Children.Add(new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(12),
            Background = UiHelpers.Brush(p.AccentSoft),
            BorderBrush = UiHelpers.Brush(p.AccentLine),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = monogram,
                FontSize = S(18),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.AccentFg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        });

        var who = Stack(4);
        var titleLine = Row(8);
        titleLine.VerticalAlignment = VerticalAlignment.Center;
        titleLine.Children.Add(Text(c.CandidateName, 19, true));
        titleLine.Children.Add(MakeOnboardingStatusPill(c.Status, p));
        titleLine.Children.Add(new TextBlock
        {
            Text = c.CaseNo,
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(12),
            Foreground = UiHelpers.Brush(p.Muted),
            VerticalAlignment = VerticalAlignment.Center,
            IsTextSelectionEnabled = true
        });
        who.Children.Add(titleLine);

        var subMeta = $"{c.DepartmentName} · {c.TeamName} · {c.JobTitle}"
            + (string.IsNullOrWhiteSpace(c.JobLevel) ? "" : $"（{c.JobLevel}）")
            + $" · {OnboardingCatalog.EmploymentLabel(c.EmploymentType)}"
            + $" · 直属主管 {Show(c.ManagerName)}"
            + $" · 计划到岗 {c.PlannedJoinDate}";
        who.Children.Add(Text(subMeta, 12.5, false, true));
        Grid.SetColumn(who, 1);
        idRow.Children.Add(who);
        headGrid.Children.Add(idRow);

        var actions = Row(8);
        actions.VerticalAlignment = VerticalAlignment.Center;
        if (c.Status == OnboardingStatus.Draft)
        {
            actions.Children.Add(UiHelpers.PrimaryButton("提交审批", p, S(12.5), () => _ = SubmitOnboardingCaseAsync(c)));
            actions.Children.Add(UiHelpers.QuietButton("取消入职", p, S(12.5), false, () => _ = CancelOnboardingCaseDialogAsync(c)));
        }
        else if (c.Status == OnboardingStatus.PendingApproval)
        {
            actions.Children.Add(UiHelpers.PrimaryButton("审批通过", p, S(12.5), () => _ = DecideOnboardingCaseAsync(c, "approve", null)));
            actions.Children.Add(UiHelpers.QuietButton("退回修改", p, S(12.5), false, () => _ = DecideOnboardingCaseAsync(c, "return", "退回补充资料")));
        }
        else if (c.Status == OnboardingStatus.PreOnboarding)
        {
            actions.Children.Add(UiHelpers.PrimaryButton("确认到岗 · 开始办理", p, S(12.5), () => _ = ConfirmOnboardingArrivalAsync(c)));
            actions.Children.Add(UiHelpers.QuietButton("取消入职", p, S(12.5), false, () => _ = CancelOnboardingCaseDialogAsync(c)));
        }
        else if (c.Status == OnboardingStatus.Provisioning)
        {
            actions.Children.Add(UiHelpers.PrimaryButton("完成入职归档", p, S(12.5), () => _ = CompleteOnboardingCaseAsync(c)));
            actions.Children.Add(UiHelpers.QuietButton("取消入职", p, S(12.5), false, () => _ = CancelOnboardingCaseDialogAsync(c)));
        }
        Grid.SetColumn(actions, 1);
        headGrid.Children.Add(actions);
        onboardingDetailPanel.Children.Add(headGrid);

        // 2. 横向 5 步可视化进度条（可点击任意步骤直达）
        onboardingDetailPanel.Children.Add(BuildOnboardingStepper(c, p));

        // 3. 当前步骤工作卡片
        switch (onboardingActiveStep)
        {
            case 1:
                RenderStepApproval(c, p);
                break;
            case 2:
                RenderStepArchive(c, p);
                break;
            case 3:
                RenderStepContract(c, p);
                break;
            case 4:
                RenderStepCompensation(c, p);
                break;
            case 5:
                RenderStepAccountProvision(c, p);
                break;
        }
    }

    private Border BuildOnboardingStepper(OnboardingCaseDto c, ThemePalette p)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        for (int i = 0; i < OnboardingSteps.Length; i++)
            grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        for (int i = 0; i < OnboardingSteps.Length; i++)
        {
            var (step, key, title, sub) = OnboardingSteps[i];
            bool isCurrent = onboardingActiveStep == step;
            bool isDone = key == "approval"
                ? c.Status is OnboardingStatus.PreOnboarding or OnboardingStatus.Provisioning or OnboardingStatus.Completed
                : c.Checklists.Any(x => x.ItemKey == key && x.Status is "done" or "waived");

            var inner = Stack(3);
            var topLine = Row(6);
            topLine.VerticalAlignment = VerticalAlignment.Center;
            topLine.Children.Add(new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = isDone
                    ? UiHelpers.Brush(p.Good)
                    : isCurrent ? UiHelpers.Brush(p.Accent) : (p.IsDark ? UiHelpers.Brush(22, 255, 255, 255) : UiHelpers.Brush(18, 0, 0, 0)),
                Child = new TextBlock
                {
                    Text = isDone ? "✓" : step.ToString(),
                    FontSize = S(11),
                    FontWeight = FontWeights.Bold,
                    Foreground = isDone || isCurrent ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(p.Muted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
            topLine.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = S(12.5),
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = UiHelpers.Brush(isCurrent ? p.AccentFg : p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            inner.Children.Add(topLine);
            inner.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(26, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var btn = new Button
            {
                Content = inner,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(8),
                Background = isCurrent ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent),
                BorderBrush = UiHelpers.Brush(isCurrent ? p.AccentLine : p.Line),
                BorderThickness = new Thickness(1)
            };
            ApplyFlatRowHoverResources(btn, isCurrent);
            int capStep = step;
            btn.Click += (_, _) =>
            {
                onboardingActiveStep = capStep;
                RenderOnboardingDetail();
                if (capStep == 5 && c.ProvisionResult == null)
                    _ = LoadProvisionPreviewAsync(c.Id);
            };
            Grid.SetColumn(btn, i);
            grid.Children.Add(btn);
        }

        return UiHelpers.Card(grid, p, new Thickness(8), 10);
    }

    // ==================== Step 1: 入职审批与 Offer 概览 ====================

    private void RenderStepApproval(OnboardingCaseDto c, ThemePalette p)
    {
        // Offer 摘要网格
        var offerSection = Stack(8);
        offerSection.Children.Add(Eyebrow("拟入职 Offer 核心信息"));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        var fields = new (string K, string V, bool Mono)[]
        {
            ("联系电话", Show(c.Mobile), true),
            ("个人邮箱", Show(c.Email), true),
            ("试用期时长", c.ProbationMonths > 0 ? $"{c.ProbationMonths} 个月" : "无试用期", false),
            ("薪酬模式", OnboardingCatalog.PayModeLabel(c.OfferSalary.PayMode), false),
            ("试用期月总包", OnboardingCatalog.FormatCentsShort(c.OfferSalary.ProbationTotalCents), true),
            ("转正期月总包", OnboardingCatalog.FormatCentsShort(c.OfferSalary.RegularTotalCents), true),
            ("预设账号模式", c.AccountProvisionMode switch { "auto" => "自动分配", "manual" => "手动指定", _ => "暂不开通" }, false),
            ("预设系统角色", c.PresetRoles.Count > 0 ? string.Join("、", MapRoleList(c.PresetRoles)) : "待定", false),
            ("入职备注", Show(c.Remark), false)
        };
        int rowsCount = (fields.Length + 2) / 3;
        for (int r = 0; r < rowsCount; r++) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });

        for (int i = 0; i < fields.Length; i++)
        {
            int r = i / 3, col = i % 3;
            var cell = Stack(3);
            cell.Children.Add(Text(fields[i].K, 11.5, false, true));
            cell.Children.Add(new TextBlock
            {
                Text = fields[i].V,
                FontFamily = fields[i].Mono ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
                FontSize = S(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextWrapping = TextWrapping.Wrap
            });
            var border = new Border
            {
                Padding = new Thickness(14, 10, 14, 10),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(col > 0 ? 1 : 0, 0, 0, r < rowsCount - 1 ? 1 : 0),
                Child = cell
            };
            Grid.SetRow(border, r);
            Grid.SetColumn(border, col);
            grid.Children.Add(border);
        }
        offerSection.Children.Add(UiHelpers.Card(grid, p, new Thickness(0), 10));
        onboardingDetailPanel.Children.Add(offerSection);

        // 审批节点流
        var flowSection = Stack(8);
        flowSection.Children.Add(Eyebrow($"入职审批链路（{c.ApprovalSteps.Count} 级）"));
        var flowList = Stack(0);
        for (int i = 0; i < c.ApprovalSteps.Count; i++)
        {
            var s = c.ApprovalSteps[i];
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 12, 16, 12) };
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

            var dotColor = s.Status switch
            {
                "approved" => p.Good,
                "pending" => p.Gold,
                "rejected" or "returned" => p.Bad,
                _ => p.Muted
            };
            row.Children.Add(new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = UiHelpers.Brush(dotColor),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = s.Status == "approved" ? "✓" : s.StepNo.ToString(),
                    FontSize = S(11),
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });

            var mid = Stack(2);
            var h = Row(8);
            h.Children.Add(Text(s.NodeName, 13.5, true));
            h.Children.Add(Text($"{s.ApproverName}（{Show(s.ApproverRole)}）", 12, false, true));
            mid.Children.Add(h);
            if (!string.IsNullOrWhiteSpace(s.Comment))
                mid.Children.Add(Text($"批注：{s.Comment}", 12, false, true));
            Grid.SetColumn(mid, 1);
            row.Children.Add(mid);

            var right = Stack(2);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            var statusZh = s.Status switch
            {
                "approved" => "已通过",
                "pending" => "待审批",
                "returned" => "已退回",
                "rejected" => "已拒绝",
                _ => "排队中"
            };
            right.Children.Add(UiHelpers.StatusPill(statusZh, p, S(10.5)));
            if (!string.IsNullOrWhiteSpace(s.DecidedAt))
            {
                right.Children.Add(new TextBlock
                {
                    Text = s.DecidedAt,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(11),
                    Foreground = UiHelpers.Brush(p.Muted),
                    HorizontalAlignment = HorizontalAlignment.Right
                });
            }
            Grid.SetColumn(right, 2);
            row.Children.Add(right);

            flowList.Children.Add(new Border
            {
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(0, 0, 0, i < c.ApprovalSteps.Count - 1 ? 1 : 0),
                Child = row
            });
        }
        flowSection.Children.Add(UiHelpers.Card(flowList, p, new Thickness(0), 10));
        onboardingDetailPanel.Children.Add(flowSection);

        // 内联审批操作栏
        if (c.Status == OnboardingStatus.PendingApproval)
        {
            var box = Stack(10);
            var commentInput = MakeInput("审批意见 / 批注（可选）", "", 180, "如：同意按 P6 录用，请人事安排报到");
            box.Children.Add(commentInput);
            var btnRow = Row(8);
            btnRow.Children.Add(UiHelpers.PrimaryButton("同意通过当前节点", p, S(12.5), () => _ = DecideOnboardingCaseAsync(c, "approve", commentInput.Text)));
            btnRow.Children.Add(UiHelpers.QuietButton("退回草稿修改", p, S(12.5), false, () => _ = DecideOnboardingCaseAsync(c, "return", commentInput.Text)));
            btnRow.Children.Add(UiHelpers.DangerButton("驳回入职申请", p, S(12.5), () => _ = DecideOnboardingCaseAsync(c, "reject", commentInput.Text)));
            box.Children.Add(btnRow);
            onboardingDetailPanel.Children.Add(UiHelpers.Card(box, p, new Thickness(16, 14, 16, 14), 10));
        }
    }

    // ==================== Step 2: 员工档案与入职材料 ====================

    private void RenderStepArchive(OnboardingCaseDto c, ThemePalette p)
    {
        var archive = c.Archive;

        var formSection = Stack(10);
        var headerRow = new Grid();
        headerRow.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        headerRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        headerRow.Children.Add(Eyebrow("员工个人扩展档案"));
        var eyeBtn = UiHelpers.GhostButton(revealOnboardingArchiveId ? "隐藏敏感明文" : "查看敏感明文", p, S(11.5), () =>
        {
            revealOnboardingArchiveId = !revealOnboardingArchiveId;
            RenderOnboardingDetail();
        });
        Grid.SetColumn(eyeBtn, 1);
        headerRow.Children.Add(eyeBtn);
        formSection.Children.Add(headerRow);

        var formCard = Stack(12);
        var idDisplay = revealOnboardingArchiveId
            ? (archive.IdNumber ?? "")
            : (!string.IsNullOrWhiteSpace(archive.IdNumberMasked) ? archive.IdNumberMasked : OnboardingCatalog.MaskIdCard(archive.IdNumber));
        var bankDisplay = revealOnboardingArchiveId
            ? (archive.BankAccount ?? "")
            : (!string.IsNullOrWhiteSpace(archive.BankAccountMasked) ? archive.BankAccountMasked : OnboardingCatalog.MaskBankAccount(archive.BankAccount));

        var idInput = MakeInput("身份证 / 证件号码", idDisplay == "—" ? "" : idDisplay, 32, "输入 18 位身份证号");
        var genderInput = MakeInput("性别", archive.Gender, 12, "男 / 女");
        formCard.Children.Add(TwoCol(idInput, genderInput));

        var eduInput = MakeInput("最高学历", archive.Education, 32, "本科 / 硕士 / 大专");
        var schoolInput = MakeInput("毕业院校", archive.School, 64, "院校名称");
        formCard.Children.Add(TwoCol(eduInput, schoolInput));

        var majorInput = MakeInput("专业", archive.Major, 64, "所学专业");
        var ssCityInput = MakeInput("社保 / 公积金缴纳城市", archive.SocialSecurityCity ?? "杭州", 32);
        formCard.Children.Add(TwoCol(majorInput, ssCityInput));

        var bankNameInput = MakeInput("工资卡开户银行", archive.BankName, 48, "如 招商银行");
        var bankAcctInput = MakeInput("工资卡账号", bankDisplay == "—" ? "" : bankDisplay, 36, "输入银行卡号");
        formCard.Children.Add(TwoCol(bankNameInput, bankAcctInput));

        var emNameInput = MakeInput("紧急联系人", archive.EmergencyName, 32, "姓名");
        var emPhoneInput = MakeInput("紧急联系电话", archive.EmergencyPhone, 24, "手机号");
        formCard.Children.Add(TwoCol(emNameInput, emPhoneInput));

        var saveRow = Row(10);
        saveRow.Children.Add(UiHelpers.PrimaryButton("保存员工档案并标记完成", p, S(12.5), () =>
        {
            if (!idInput.Text.Contains('*')) archive.IdNumber = idInput.Text.Trim();
            if (!bankAcctInput.Text.Contains('*')) archive.BankAccount = bankAcctInput.Text.Trim();
            archive.Gender = genderInput.Text.Trim();
            archive.Education = eduInput.Text.Trim();
            archive.School = schoolInput.Text.Trim();
            archive.Major = majorInput.Text.Trim();
            archive.SocialSecurityCity = ssCityInput.Text.Trim();
            archive.HousingFundCity = ssCityInput.Text.Trim();
            archive.BankName = bankNameInput.Text.Trim();
            archive.EmergencyName = emNameInput.Text.Trim();
            archive.EmergencyPhone = emPhoneInput.Text.Trim();
            _ = SaveOnboardingCaseStepAsync(c, "profile", "已保存员工档案信息并点亮办理进度。");
        }));
        saveRow.Children.Add(UiHelpers.QuietButton("下一步：劳动 / 劳务合同 →", p, S(12.5), false, () =>
        {
            onboardingActiveStep = 3;
            RenderOnboardingDetail();
        }));
        formCard.Children.Add(saveRow);

        formSection.Children.Add(UiHelpers.Card(formCard, p, new Thickness(16, 14, 16, 14), 10));
        onboardingDetailPanel.Children.Add(formSection);

        // 入职材料核验清单（6 项标准材料，一键点击切换核验状态）
        var docSection = Stack(8);
        int doneDocs = archive.Documents.Count(d => d.Status is "verified" or "waived");
        docSection.Children.Add(Eyebrow($"入职材料核验清单（已核验 {doneDocs} / {archive.Documents.Count}）"));

        var docGrid = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        docGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        docGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        int docRows = (archive.Documents.Count + 1) / 2;
        for (int r = 0; r < docRows; r++) docGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });

        for (int i = 0; i < archive.Documents.Count; i++)
        {
            var doc = archive.Documents[i];
            int r = i / 2, col = i % 2;
            bool ok = doc.Status == "verified";
            bool waived = doc.Status == "waived";

            var cell = new Grid { ColumnSpacing = 10 };
            cell.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            cell.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

            var left = Stack(2);
            left.Children.Add(Text(doc.Label, 13, true));
            left.Children.Add(Text(ok ? (doc.FileName ?? "原件已核验归档") : waived ? "已标注免交" : "点击右侧按钮标记核验状态", 11.5, false, true));
            cell.Children.Add(left);

            var statusLabel = ok ? "已核验 ✓" : waived ? "免交" : "待核验";
            var capDoc = doc;
            var toggleBtn = UiHelpers.QuietButton(statusLabel, p, S(11.5), ok, () =>
            {
                capDoc.Status = capDoc.Status switch
                {
                    "pending" => "verified",
                    "verified" => "waived",
                    _ => "pending"
                };
                capDoc.FileName = capDoc.Status == "verified" ? $"{capDoc.Label}_已核验.pdf" : null;
                capDoc.VerifiedBy = CurrentActorName;
                capDoc.VerifiedAt = Today;
                _ = SaveOnboardingCaseStepAsync(c, null, $"已更新材料「{capDoc.Label}」核验状态。");
            });
            Grid.SetColumn(toggleBtn, 1);
            cell.Children.Add(toggleBtn);

            var box = UiHelpers.Card(cell, p, new Thickness(12, 10, 12, 10), 8);
            Grid.SetRow(box, r);
            Grid.SetColumn(box, col);
            docGrid.Children.Add(box);
        }
        docSection.Children.Add(docGrid);
        onboardingDetailPanel.Children.Add(docSection);
    }

    // ==================== Step 3: 劳动 / 劳务合同签署 ====================

    private void RenderStepContract(OnboardingCaseDto c, ThemePalette p)
    {
        var ct = c.Contract ?? new EmployeeContractDto
        {
            OnboardingCaseId = c.Id,
            LegalEntity = OnboardingCatalog.DefaultLegalEntities[0],
            ContractType = c.EmploymentType switch
            {
                "internship" => "internship",
                "labor_service" => "labor_service",
                "part_time" => "part_time",
                _ => "fixed_term"
            },
            StartDate = c.ActualJoinDate ?? c.PlannedJoinDate,
            Status = "active"
        };

        var section = Stack(10);
        section.Children.Add(Eyebrow("劳动 / 劳务合同档案登记"));

        var card = Stack(12);
        var entitySelect = new ThemedSelect(this, "选择签约主体公司");
        entitySelect.SetOptions(
            OnboardingCatalog.DefaultLegalEntities.Select(x => new KeyValuePair<string, string>(x, x)),
            string.IsNullOrWhiteSpace(ct.LegalEntity) ? OnboardingCatalog.DefaultLegalEntities[0] : ct.LegalEntity);
        var typeSelect = new ThemedSelect(this, "选择合同类型");
        typeSelect.SetOptions(
            OnboardingCatalog.ContractTypes.Select(x => new KeyValuePair<string, string>(x.Key, x.Label)),
            string.IsNullOrWhiteSpace(ct.ContractType) ? "fixed_term" : ct.ContractType);
        card.Children.Add(TwoCol(LabeledBox("签约主体公司", entitySelect.View), LabeledBox("合同类型", typeSelect.View)));

        var noInput = MakeInput("合同编号", ct.ContractNo, 48, "如 YB-HT-2026-089-01（留空自动生成）");
        var statusSelect = new ThemedSelect(this, "签署状态");
        statusSelect.SetOptions(
            new KeyValuePair<string, string>[] { new("draft", "待签署"), new("active", "已签署生效") },
            string.IsNullOrWhiteSpace(ct.Status) ? "active" : ct.Status);
        card.Children.Add(TwoCol(noInput, LabeledBox("签署状态", statusSelect.View)));

        var startPicker = MakeDayInput("合同开始日期", string.IsNullOrWhiteSpace(ct.StartDate) ? (c.ActualJoinDate ?? c.PlannedJoinDate) : ct.StartDate);
        var endPicker = MakeDayInput("合同结束日期（无固定期限可留空）", ct.EndDate);
        card.Children.Add(TwoCol(startPicker, endPicker));

        var probPicker = MakeDayInput("试用期截止日（可选）", ct.ProbationEndDate);
        var signPicker = MakeDayInput("实际签署日期", string.IsNullOrWhiteSpace(ct.SignedDate) ? Today : ct.SignedDate);
        card.Children.Add(TwoCol(probPicker, signPicker));

        var attachInput = Field(card, "归档合同扫描件文件名（多个用逗号分隔）", string.Join(", ", ct.AttachmentNames), 180);
        var remarkInput = Field(card, "合同补充约定 / 备注", ct.Remark ?? "", 160);

        var btns = Row(10);
        btns.Children.Add(UiHelpers.PrimaryButton("保存合同档案并标记完成", p, S(12.5), () =>
        {
            ct.ContractNo = string.IsNullOrWhiteSpace(noInput.Text) ? $"YB-HT-{Today[..4]}-{c.CaseNo[^3..]}-01" : noInput.Text.Trim();
            ct.LegalEntity = entitySelect.SelectedKey;
            ct.ContractType = typeSelect.SelectedKey;
            ct.Status = statusSelect.SelectedKey;
            ct.StartDate = string.IsNullOrWhiteSpace(DayText(startPicker)) ? Today : DayText(startPicker);
            ct.EndDate = string.IsNullOrWhiteSpace(DayText(endPicker)) ? null : DayText(endPicker);
            ct.ProbationEndDate = string.IsNullOrWhiteSpace(DayText(probPicker)) ? null : DayText(probPicker);
            ct.SignedDate = string.IsNullOrWhiteSpace(DayText(signPicker)) ? Today : DayText(signPicker);
            ct.AttachmentNames = attachInput.Text.Split([',', '，', '、'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            ct.Remark = remarkInput.Text.Trim();
            c.Contract = ct;
            _ = SaveOnboardingCaseStepAsync(c, "contract", $"合同 {ct.ContractNo} 已保存归档。");
        }));
        btns.Children.Add(UiHelpers.QuietButton("下一步：薪酬体系 →", p, S(12.5), false, () =>
        {
            onboardingActiveStep = 4;
            RenderOnboardingDetail();
        }));
        card.Children.Add(btns);

        section.Children.Add(UiHelpers.Card(card, p, new Thickness(16, 14, 16, 14), 10));
        onboardingDetailPanel.Children.Add(section);
    }

    // ==================== Step 4: 薪酬体系配置 ====================

    private void RenderStepCompensation(OnboardingCaseDto c, ThemePalette p)
    {
        var sal = c.OfferSalary;
        static string Yuan(long cents) => cents > 0 ? (cents / 100m).ToString("0.##", CultureInfo.InvariantCulture) : "";

        var section = Stack(10);
        section.Children.Add(Eyebrow("薪酬体系与五险一金定薪"));

        var card = Stack(12);
        var modeSelect = new ThemedSelect(this, "选择薪酬模式");
        modeSelect.SetOptions(
            OnboardingCatalog.PayModes.Select(x => new KeyValuePair<string, string>(x.Key, x.Label)),
            string.IsNullOrWhiteSpace(sal.PayMode) ? "monthly" : sal.PayMode);
        card.Children.Add(LabeledBox("薪酬模式", modeSelect.View));

        var probBase = MakeInput("试用期基本薪资（元）", Yuan(sal.ProbationBaseCents), 16, "如 8000");
        var regBase = MakeInput("转正基本薪资（元）", Yuan(sal.RegularBaseCents), 16, "如 9500");
        card.Children.Add(TwoCol(probBase, regBase));

        var allowance = MakeInput("岗位津贴（元）", Yuan(sal.PositionAllowanceCents), 16, "如 1000");
        var perf = MakeInput("绩效考核基数（元）", Yuan(sal.PerformanceTargetCents), 16, "如 2500");
        card.Children.Add(TwoCol(allowance, perf));

        var meal = MakeInput("交通 / 餐补（元）", Yuan(sal.MealTransportCents), 16, "如 500");
        var ssBase = MakeInput("社保缴纳基数（元）", Yuan(sal.SocialSecurityBaseCents), 16, "如 6000");
        card.Children.Add(TwoCol(meal, ssBase));

        var hfBase = MakeInput("公积金基数（元）", Yuan(sal.HousingFundBaseCents), 16, "如 6000");
        var hfRate = MakeInput("公积金缴纳比例（%）", (sal.HousingFundRateBp / 100.0).ToString("0.##", CultureInfo.InvariantCulture), 8, "如 5");
        card.Children.Add(TwoCol(hfBase, hfRate));

        var summaryTb = new TextBlock
        {
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(13),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.AccentFg)
        };
        void RefreshTotal()
        {
            var pb = ParseYuanToCents(probBase.Text);
            var rb = ParseYuanToCents(regBase.Text);
            var al = ParseYuanToCents(allowance.Text);
            var pf = ParseYuanToCents(perf.Text);
            var ml = ParseYuanToCents(meal.Text);
            summaryTb.Text = $"试用期月度总包：{OnboardingCatalog.FormatCentsShort(pb + al + pf + ml)}    ·    转正期月度总包：{OnboardingCatalog.FormatCentsShort(rb + al + pf + ml)}";
        }
        foreach (var box in new[] { probBase, regBase, allowance, perf, meal })
            box.TextChanged += (_, _) => RefreshTotal();
        RefreshTotal();

        card.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 10),
            Background = UiHelpers.Brush(p.AccentSoft),
            BorderBrush = UiHelpers.Brush(p.AccentLine),
            BorderThickness = new Thickness(1),
            Child = summaryTb
        });

        var ruleInput = Field(card, "提成 / 计件 / 浮动奖金计算规则（可选）", sal.VariableRule ?? "", 260);

        var btns = Row(10);
        btns.Children.Add(UiHelpers.PrimaryButton("保存薪酬方案并标记完成", p, S(12.5), () =>
        {
            double.TryParse(hfRate.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ratePct);
            sal.PayMode = modeSelect.SelectedKey;
            sal.ProbationBaseCents = ParseYuanToCents(probBase.Text);
            sal.RegularBaseCents = ParseYuanToCents(regBase.Text);
            sal.PositionAllowanceCents = ParseYuanToCents(allowance.Text);
            sal.PerformanceTargetCents = ParseYuanToCents(perf.Text);
            sal.MealTransportCents = ParseYuanToCents(meal.Text);
            sal.SocialSecurityBaseCents = ParseYuanToCents(ssBase.Text);
            sal.HousingFundBaseCents = ParseYuanToCents(hfBase.Text);
            sal.HousingFundRateBp = (int)Math.Round(Math.Clamp(ratePct, 0, 24) * 100);
            sal.VariableRule = ruleInput.Text.Trim();
            _ = SaveOnboardingCaseStepAsync(c, "compensation", "薪酬方案已定薪保存。");
        }));
        btns.Children.Add(UiHelpers.QuietButton("下一步：运营工作台账号开通 →", p, S(12.5), false, () =>
        {
            onboardingActiveStep = 5;
            RenderOnboardingDetail();
            if (c.ProvisionResult == null) _ = LoadProvisionPreviewAsync(c.Id);
        }));
        card.Children.Add(btns);

        section.Children.Add(UiHelpers.Card(card, p, new Thickness(16, 14, 16, 14), 10));
        onboardingDetailPanel.Children.Add(section);
    }

    // ==================== Step 5: 运营工作台账号与权限开通（自动 / 手动 / 跳过） ====================

    private void RenderStepAccountProvision(OnboardingCaseDto c, ThemePalette p)
    {
        var section = Stack(12);
        section.Children.Add(Eyebrow("运营工作台账号开通与权限装配"));

        // 若已完成开通，展示凭证回执卡 + 一键复制入职欢迎信息
        if (c.ProvisionResult != null)
        {
            var res = c.ProvisionResult;
            var receipt = Stack(12);
            var top = new Grid { ColumnSpacing = 10 };
            top.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

            var title = Row(8);
            title.Children.Add(new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = UiHelpers.Brush(p.Good),
                Child = new TextBlock
                {
                    Text = "✓",
                    FontSize = S(11),
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
            title.Children.Add(Text(res.Mode == "skip" ? "已确认暂不开通工作台账号" : "运营工作台账号已开通并绑定组织权限", 14.5, true));
            top.Children.Add(title);

            if (res.Mode != "skip")
            {
                var copyBtn = UiHelpers.PrimaryButton("一键复制入职欢迎信息", p, S(12), () =>
                {
                    var welcome =
                        $"【永箔 OA 入职账号通知】\n"
                        + $"欢迎 {c.CandidateName} 加入 {c.DepartmentName} · {c.TeamName}！\n"
                        + $"工作台地址：{store.Settings.ApiBaseUrl}\n"
                        + $"登录账号：{res.Username}\n"
                        + $"员工工号：{res.EmployeeNo}\n"
                        + (string.IsNullOrWhiteSpace(res.OneTimePassword) ? "" : $"初始密码：{res.OneTimePassword}（首次登录请立即修改）\n")
                        + $"已配权限：{string.Join("、", MapRoleList(res.AssignedRoles))}";
                    var dp = new DataPackage();
                    dp.SetText(welcome);
                    Clipboard.SetContent(dp);
                    notice.Text = "已将入职账号与初始密码通知复制到剪贴板，可直接发送给新员工。";
                });
                Grid.SetColumn(copyBtn, 1);
                top.Children.Add(copyBtn);
            }
            receipt.Children.Add(top);

            if (res.Mode != "skip")
            {
                var kv = new Grid { ColumnSpacing = 16, RowSpacing = 10 };
                kv.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                kv.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                kv.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                kv.RowDefinitions.Add(new() { Height = GridLength.Auto });
                kv.RowDefinitions.Add(new() { Height = GridLength.Auto });

                void AddItem(int r, int col, string k, string v, bool mono = false)
                {
                    var b = Stack(2);
                    b.Children.Add(Text(k, 11.5, false, true));
                    b.Children.Add(new TextBlock
                    {
                        Text = v,
                        FontFamily = mono ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
                        FontSize = S(13.5),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(p.Fg),
                        IsTextSelectionEnabled = true
                    });
                    Grid.SetRow(b, r);
                    Grid.SetColumn(b, col);
                    kv.Children.Add(b);
                }

                AddItem(0, 0, "登录账号", res.Username, true);
                AddItem(0, 1, "系统工号", res.EmployeeNo.ToString(), true);
                AddItem(0, 2, "一次性初始密码", string.IsNullOrWhiteSpace(res.OneTimePassword) ? "已生效（不可二次查看）" : res.OneTimePassword, true);
                AddItem(1, 0, "分配方式", res.Mode == "auto" ? "系统自动分配" : "管理员手动指定");
                AddItem(1, 1, "已赋系统角色", res.AssignedRoles.Count > 0 ? string.Join("、", MapRoleList(res.AssignedRoles)) : "默认成员");
                AddItem(1, 2, "办理人与时间", $"{Show(res.ProvisionedBy)} · {Show(res.ProvisionedAt)}");
                receipt.Children.Add(kv);
            }

            section.Children.Add(UiHelpers.Card(receipt, p, new Thickness(18, 16, 18, 16), 10));
            onboardingDetailPanel.Children.Add(section);
            return;
        }

        // 账号模式切换器：自动分配（推荐） | 手动指定 | 返聘复用（检测到历史停用账号时显示） | 暂不开通
        var modeItems = new List<KeyValuePair<string, string>>
        {
            new("auto", "自动分配（推荐）"),
            new("manual", "手动指定账号")
        };
        if (activeProvisionPreview?.ExistingDisabledUserId is > 0)
            modeItems.Add(new("rehire_reactivate", $"返聘复用 ({activeProvisionPreview.ExistingDisabledUsername ?? "历史账号"})"));
        modeItems.Add(new("skip", "暂不开通"));
        var modeSeg = new SegmentedSelect(this, modeItems, provisionModeSelection);
        modeSeg.SelectionChanged += key =>
        {
            provisionModeSelection = key;
            RenderOnboardingDetail();
            if (key != "skip" && activeProvisionPreview == null)
                _ = LoadProvisionPreviewAsync(c.Id);
        };
        section.Children.Add(modeSeg.View);

        var preview = activeProvisionPreview;
        var card = Stack(14);

        if (provisionModeSelection == "skip")
        {
            card.Children.Add(Text("仅建立人事花名册、合同与薪酬档案，暂不为其开通运营工作台登录账号。", 13.5, true));
            card.Children.Add(Text("适用场景：纯线下劳务外包、暂未报到或无须进入工作台系统的岗位。后续可随时在花名册中补开账号。", 12.5, false, true));
            card.Children.Add(UiHelpers.PrimaryButton("确认暂不开通并完成该项", p, S(12.5), () =>
                _ = ExecuteProvisionAccountAsync(c, new AccountProvisionRequestDto { Version = c.Version, Mode = "skip" })));
            section.Children.Add(UiHelpers.Card(card, p, new Thickness(18, 16, 18, 16), 10));
            onboardingDetailPanel.Children.Add(section);
            return;
        }

        // 岗位权限包命中提示（自动分配模式重点突出）
        var presetBanner = new Grid { ColumnSpacing = 12 };
        presetBanner.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        presetBanner.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var presetText = Stack(2);
        presetText.Children.Add(Text(
            preview != null
                ? $"已匹配岗位权限装配包：{preview.MatchedPresetName}"
                : "正在计算推荐工号、账号与岗位权限包…",
            13, true));
        presetText.Children.Add(Text(
            preview != null
                ? $"自动加入群组：{string.Join("、", preview.RecommendedImGroups)}"
                : "根据入职部门与岗位自动分配系统角色、模块入口及默认沟通群组。",
            11.5, false, true));
        presetBanner.Children.Add(presetText);

        var refreshPreviewBtn = UiHelpers.QuietButton("重新预生成", p, S(11.5), false, () => _ = LoadProvisionPreviewAsync(c.Id));
        Grid.SetColumn(refreshPreviewBtn, 1);
        presetBanner.Children.Add(refreshPreviewBtn);

        card.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Background = UiHelpers.Brush(p.AccentSoft),
            BorderBrush = UiHelpers.Brush(p.AccentLine),
            BorderThickness = new Thickness(1),
            Child = presetBanner
        });

        // 账号、工号与初始密码输入区
        bool isManual = provisionModeSelection == "manual";
        var usernameInput = MakeInput("登录账号（支持字母/数字）", preview?.SuggestedUsername ?? "", 32, "如 linxiaoyu");
        var empNoInput = MakeInput("员工工号（0-9999）", preview != null ? preview.SuggestedEmployeeNo.ToString() : "", 8, "自动分配下一个可用工号");
        usernameInput.IsReadOnly = !isManual;
        empNoInput.IsReadOnly = !isManual;
        card.Children.Add(TwoCol(usernameInput, empNoInput));

        var pwdGrid = new Grid { ColumnSpacing = 8 };
        pwdGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        pwdGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        pwdGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var pwdText = preview?.SuggestedPassword ?? OnboardingLocalPreviewStore.GenerateStrongPassword();
        var pwdInput = MakeInput("一次性初始密码（首次登录强制修改）", revealProvisionPassword ? pwdText : new string('•', pwdText.Length), 32);
        pwdInput.IsReadOnly = !isManual;
        string actualPwd = pwdText;
        pwdInput.TextChanged += (_, _) => { if (isManual && !pwdInput.Text.Contains('•')) actualPwd = pwdInput.Text; };
        pwdGrid.Children.Add(pwdInput);

        var eyePwdBtn = UiHelpers.QuietButton(revealProvisionPassword ? "隐藏" : "明文", p, S(11.5), false, () =>
        {
            revealProvisionPassword = !revealProvisionPassword;
            pwdInput.Text = revealProvisionPassword ? actualPwd : new string('•', Math.Max(8, actualPwd.Length));
        });
        eyePwdBtn.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(eyePwdBtn, 1);
        pwdGrid.Children.Add(eyePwdBtn);

        var regenBtn = UiHelpers.QuietButton("随机密码", p, S(11.5), false, () =>
        {
            actualPwd = OnboardingLocalPreviewStore.GenerateStrongPassword();
            revealProvisionPassword = true;
            pwdInput.Text = actualPwd;
        });
        regenBtn.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(regenBtn, 2);
        pwdGrid.Children.Add(regenBtn);
        card.Children.Add(pwdGrid);

        // 角色勾选芯片（点击即可增减）
        var selectedRoles = new HashSet<string>(
            (preview?.RecommendedRoles is { Count: > 0 } ? preview.RecommendedRoles : c.PresetRoles),
            StringComparer.OrdinalIgnoreCase);
        if (selectedRoles.Count == 0) selectedRoles.Add("member");

        var roleSection = Stack(6);
        roleSection.Children.Add(Text("运营工作台角色权限（可按需增减）", 12.5, true));
        var rolePanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        void RebuildRoleChips()
        {
            rolePanel.Children.Clear();
            foreach (var (rk, rl) in AssignableRoles)
            {
                bool on = selectedRoles.Contains(rk);
                var capRk = rk;
                var chip = UiHelpers.QuietButton(on ? $"✓ {rl}" : rl, p, S(12), on, () =>
                {
                    if (!selectedRoles.Add(capRk) && selectedRoles.Count > 1)
                        selectedRoles.Remove(capRk);
                    RebuildRoleChips();
                });
                rolePanel.Children.Add(chip);
            }
        }
        RebuildRoleChips();
        roleSection.Children.Add(new ScrollViewer
        {
            Content = rolePanel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        card.Children.Add(roleSection);

        // 初始负责店铺快捷绑定（若已加载店铺目录）
        var selectedShops = new HashSet<string>(c.PresetShopIds, StringComparer.OrdinalIgnoreCase);
        if (shopDirectory.Count > 0)
        {
            var shopSec = Stack(6);
            shopSec.Children.Add(Text($"初始负责店铺绑定（可选 · 已选 {selectedShops.Count} 家）", 12.5, true));
            var shopRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            void RebuildShopChips()
            {
                shopRow.Children.Clear();
                foreach (var sh in shopDirectory.Take(12))
                {
                    bool on = selectedShops.Contains(sh.ShopId);
                    var capId = sh.ShopId;
                    shopRow.Children.Add(UiHelpers.QuietButton(on ? $"✓ {sh.ShopName}" : sh.ShopName, p, S(11.5), on, () =>
                    {
                        if (!selectedShops.Add(capId)) selectedShops.Remove(capId);
                        RebuildShopChips();
                    }));
                }
            }
            RebuildShopChips();
            shopSec.Children.Add(new ScrollViewer
            {
                Content = shopRow,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            card.Children.Add(shopSec);
        }

        // 一键开通主按钮
        var isRehire = provisionModeSelection == "rehire_reactivate";
        var submitLabel = isRehire
            ? $"返聘重新激活账号 ({preview?.ExistingDisabledUsername ?? "历史账号"})"
            : (isManual ? "按手动配置开通工作台账号" : "一键自动分配并开通工作台账号");
        card.Children.Add(UiHelpers.PrimaryButton(submitLabel, p, S(13), () =>
        {
            int.TryParse(empNoInput.Text.Trim(), out var parsedEmpNo);
            var req = new AccountProvisionRequestDto
            {
                Version = c.Version,
                Mode = provisionModeSelection,
                Username = isRehire ? preview?.ExistingDisabledUsername : usernameInput.Text.Trim(),
                EmployeeNo = parsedEmpNo > 0 ? parsedEmpNo : null,
                InitialPassword = actualPwd,
                ReactivateUserId = isRehire ? preview?.ExistingDisabledUserId : null,
                Roles = [.. selectedRoles],
                ShopIds = [.. selectedShops],
                ImGroups = preview?.RecommendedImGroups ?? [],
                MustChangePassword = true,
                SendWelcomeNotice = true
            };
            _ = ExecuteProvisionAccountAsync(c, req);
        }));

        section.Children.Add(UiHelpers.Card(card, p, new Thickness(18, 16, 18, 16), 10));
        onboardingDetailPanel.Children.Add(section);
    }

    // ==================== 业务动作（API 调用 + 本地沙盒回退） ====================

    private async Task LoadProvisionPreviewAsync(string caseId)
    {
        try
        {
            AccountProvisionPreviewDto preview;
            try
            {
                preview = await store.Api.Onboarding.PreviewAccountProvisionAsync(caseId, lifetime.Token);
                onboardingPreviewMode = false;
            }
            catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
            {
                onboardingPreviewMode = true;
                preview = onboardingPreview.PreviewAccountProvision(caseId);
            }

            if (!active || selectedOnboarding?.Id != caseId) return;
            activeProvisionPreview = preview;
            if (onboardingActiveStep == 5) RenderOnboardingDetail();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { notice.Text = $"预生成账号方案失败：{ex.Message}"; }
    }

    private async Task SubmitOnboardingCaseAsync(OnboardingCaseDto c)
    {
        try
        {
            try { await store.Api.Onboarding.SubmitCaseAsync(c.Id, c.Version, lifetime.Token); onboardingPreviewMode = false; }
            catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
            { onboardingPreviewMode = true; onboardingPreview.SubmitCase(c.Id); }

            notice.Text = $"入职单 {c.CaseNo}（{c.CandidateName}）已提交审批。";
            await RefreshOnboardingWorkspaceAsync(selectCaseId: c.Id);
        }
        catch (Exception ex) { notice.Text = $"提交审批失败：{ex.Message}"; }
    }

    private async Task DecideOnboardingCaseAsync(OnboardingCaseDto c, string action, string? comment)
    {
        try
        {
            try
            {
                await store.Api.Onboarding.DecideCaseAsync(c.Id, new OnboardingDecisionRequestDto
                {
                    Action = action,
                    Comment = comment?.Trim(),
                    Version = c.Version
                }, lifetime.Token);
                onboardingPreviewMode = false;
            }
            catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
            {
                onboardingPreviewMode = true;
                onboardingPreview.DecideCase(c.Id, action, comment, CurrentActorName);
            }

            var verb = action switch { "approve" => "审批通过", "return" => "已退回草稿", _ => "已拒绝" };
            notice.Text = $"入职单 {c.CaseNo}（{c.CandidateName}）{verb}。";
            await RefreshOnboardingWorkspaceAsync(selectCaseId: c.Id);
        }
        catch (Exception ex) { notice.Text = $"审批操作失败：{ex.Message}"; }
    }

    private async Task ConfirmOnboardingArrivalAsync(OnboardingCaseDto c)
    {
        try
        {
            try { await store.Api.Onboarding.ConfirmArrivalAsync(c.Id, Today, c.Version, lifetime.Token); onboardingPreviewMode = false; }
            catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
            { onboardingPreviewMode = true; onboardingPreview.ConfirmArrival(c.Id, Today); }

            notice.Text = $"{c.CandidateName} 已确认报到，进入「办理中」阶段，可依次完善档案、合同、薪酬与工作台账号。";
            onboardingActiveStep = 2;
            await RefreshOnboardingWorkspaceAsync(selectCaseId: c.Id);
        }
        catch (Exception ex) { notice.Text = $"确认报到失败：{ex.Message}"; }
    }

    private async Task SaveOnboardingCaseStepAsync(OnboardingCaseDto c, string? checklistKey, string okMessage)
    {
        try
        {
            try
            {
                var section = string.IsNullOrWhiteSpace(checklistKey) ? "profile" : checklistKey;
                await store.Api.Onboarding.UpdateCaseAsync(c.Id, c, section: section, ct: lifetime.Token);
                onboardingPreviewMode = false;
            }
            catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
            { onboardingPreviewMode = true; onboardingPreview.SaveCaseDetails(c, checklistKey, CurrentActorName); }

            notice.Text = okMessage;
            await RefreshOnboardingWorkspaceAsync(selectCaseId: c.Id);
        }
        catch (Exception ex) { notice.Text = $"保存失败：{ex.Message}"; }
    }

    private async Task ExecuteProvisionAccountAsync(OnboardingCaseDto c, AccountProvisionRequestDto req)
    {
        try
        {
            AccountProvisionResultDto result;
            try
            {
                result = await store.Api.Onboarding.ProvisionAccountAsync(c.Id, req, lifetime.Token);
                onboardingPreviewMode = false;
            }
            catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
            {
                onboardingPreviewMode = true;
                result = onboardingPreview.ProvisionAccount(c.Id, req, CurrentActorName);
            }

            notice.Text = result.Mode == "skip"
                ? $"已为 {c.CandidateName} 标记暂不开通账号。"
                : $"已成功开通工作台账号 {result.Username}（工号 {result.EmployeeNo}），可直接复制入职欢迎信息。";
            await RefreshOnboardingWorkspaceAsync(selectCaseId: c.Id);
        }
        catch (Exception ex) { notice.Text = $"开通账号失败：{ex.Message}"; }
    }

    private async Task CompleteOnboardingCaseAsync(OnboardingCaseDto c)
    {
        try
        {
            try { await store.Api.Onboarding.CompleteCaseAsync(c.Id, c.Version, lifetime.Token); onboardingPreviewMode = false; }
            catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
            { onboardingPreviewMode = true; onboardingPreview.CompleteCase(c.Id, CurrentActorName); }

            notice.Text = $"{c.CandidateName}（{c.CaseNo}）已完成入职办理并正式归档。";
            await RefreshOnboardingWorkspaceAsync(selectCaseId: c.Id);
        }
        catch (Exception ex) { notice.Text = $"归档失败：{ex.Message}"; }
    }

    private async Task CancelOnboardingCaseDialogAsync(OnboardingCaseDto c)
    {
        var form = Stack(10);
        var reasonInput = Field(form, "取消 / 放弃入职原因", "", 160);
        bool ok = await Form($"取消入职 · {c.CandidateName}", form, "确认取消",
            validate: () => string.IsNullOrWhiteSpace(reasonInput.Text) ? "请填写取消原因。" : null,
            onSubmit: async () =>
            {
                try { await store.Api.Onboarding.CancelCaseAsync(c.Id, reasonInput.Text.Trim(), c.Version, lifetime.Token); onboardingPreviewMode = false; }
                catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
                { onboardingPreviewMode = true; onboardingPreview.CancelCase(c.Id, reasonInput.Text.Trim()); }
            },
            danger: true,
            minWidth: 420);

        if (ok)
        {
            notice.Text = $"已取消 {c.CandidateName}（{c.CaseNo}）的入职申请。";
            await RefreshOnboardingWorkspaceAsync(selectCaseId: c.Id);
        }
    }

    // ==================== 弹窗 1：+ 发起入职 ====================

    private async Task OpenCreateOnboardingDialogAsync()
    {
        var form = Stack(12);
        var nameInput = MakeInput("候选人姓名 *", "", 32, "真实姓名");
        var mobileInput = MakeInput("手机号码 *", "", 20, "11 位手机号");
        form.Children.Add(TwoCol(nameInput, mobileInput));

        var emailInput = MakeInput("个人邮箱（可选）", "", 64, "用于接收 Offer 与入职指引");
        var titleInput = MakeInput("拟入职岗位 *", "", 48, "如 资深天猫运营 / 电商设计师");
        form.Children.Add(TwoCol(emailInput, titleInput));

        // 部门 / 小组（直接联动真实组织树，若为空提供文本输入兜底）
        var deptNodes = nodes.Where(n => string.Equals(n.Kind, "department", StringComparison.OrdinalIgnoreCase)).ToList();
        var deptOptions = deptNodes.Count > 0
            ? deptNodes.Select(d => new KeyValuePair<string, string>(d.Id.ToString(), d.Name)).ToList()
            : [new KeyValuePair<string, string>("1", "电商运营部"), new KeyValuePair<string, string>("2", "视觉设计中心"), new KeyValuePair<string, string>("3", "供应链中心")];
        var deptSelect = new ThemedSelect(this, "选择拟入职部门");
        deptSelect.SetOptions(deptOptions, deptOptions[0].Key);

        var teamSelect = new ThemedSelect(this, "选择拟入职小组");
        void SyncTeams(string deptKey)
        {
            long.TryParse(deptKey, out var dId);
            var matchedTeams = nodes.Where(n => string.Equals(n.Kind, "team", StringComparison.OrdinalIgnoreCase) && n.DepartmentId == dId).ToList();
            var teamOpts = matchedTeams.Count > 0
                ? matchedTeams.Select(t => new KeyValuePair<string, string>(t.Id.ToString(), t.Name)).ToList()
                : [new KeyValuePair<string, string>("0", "默认小组")];
            teamSelect.SetOptions(teamOpts, teamOpts[0].Key);
        }
        SyncTeams(deptOptions[0].Key);
        deptSelect.SelectionChanged += SyncTeams;
        form.Children.Add(TwoCol(LabeledBox("拟入职部门 *", deptSelect.View), LabeledBox("拟入职小组", teamSelect.View)));

        var empTypeSelect = new ThemedSelect(this, "用工类型");
        empTypeSelect.SetOptions(OnboardingCatalog.EmploymentTypes.Select(x => new KeyValuePair<string, string>(x.Key, x.Label)), "full_time");
        var levelInput = MakeInput("职级（可选）", "", 16, "如 P5 / P6 / Intern");
        form.Children.Add(TwoCol(LabeledBox("用工类型 *", empTypeSelect.View), levelInput));

        var joinPicker = MakeDayInput("计划到岗日期 *", Today);
        var probInput = MakeInput("试用期（月）", "3", 4, "0 表示无试用期");
        form.Children.Add(TwoCol(joinPicker, probInput));

        var payModeSelect = new ThemedSelect(this, "薪酬模式");
        payModeSelect.SetOptions(OnboardingCatalog.PayModes.Select(x => new KeyValuePair<string, string>(x.Key, x.Label)), "monthly");
        var accModeSelect = new ThemedSelect(this, "账号分配方式");
        accModeSelect.SetOptions(
        [
            new KeyValuePair<string, string>("auto", "自动分配（按岗位权限包）"),
            new KeyValuePair<string, string>("manual", "手动指定账号"),
            new KeyValuePair<string, string>("skip", "暂不开通账号")
        ], "auto");
        form.Children.Add(TwoCol(LabeledBox("拟定薪酬模式", payModeSelect.View), LabeledBox("工作台账号分配", accModeSelect.View)));

        var probSalaryInput = MakeInput("试用期基本月薪（元）", "8000", 16, "如 8000");
        var regSalaryInput = MakeInput("转正基本月薪（元）", "9500", 16, "如 9500");
        form.Children.Add(TwoCol(probSalaryInput, regSalaryInput));

        var remarkInput = Field(form, "入职备注 / 特殊需求（如电脑配置、负责店铺意向）", "", 180);

        var submitToggle = new CheckBox
        {
            Content = "创建后立即发起入职审批（取消勾选则存为草稿）",
            IsChecked = true,
            FontSize = S(12.5)
        };
        form.Children.Add(submitToggle);

        OnboardingCaseDto? created = null;
        bool ok = await Form("发起新员工入职", form, "创建入职单",
            validate: () =>
            {
                if (string.IsNullOrWhiteSpace(nameInput.Text)) return "请填写候选人姓名。";
                if (string.IsNullOrWhiteSpace(mobileInput.Text)) return "请填写候选人手机号。";
                if (string.IsNullOrWhiteSpace(titleInput.Text)) return "请填写拟入职岗位。";
                if (string.IsNullOrWhiteSpace(DayText(joinPicker))) return "请选择计划到岗日期。";
                return null;
            },
            onSubmit: async () =>
            {
                long.TryParse(deptSelect.SelectedKey, out var dId);
                long.TryParse(teamSelect.SelectedKey, out var tId);
                int.TryParse(probInput.Text.Trim(), out var probMonths);
                var req = new CreateOnboardingCaseRequestDto
                {
                    CandidateName = nameInput.Text.Trim(),
                    Mobile = mobileInput.Text.Trim(),
                    Email = emailInput.Text.Trim(),
                    DepartmentId = dId,
                    DepartmentName = deptSelect.SelectedLabel,
                    TeamId = tId,
                    TeamName = teamSelect.SelectedLabel,
                    ManagerName = CurrentActorName,
                    JobTitle = titleInput.Text.Trim(),
                    JobLevel = levelInput.Text.Trim(),
                    EmploymentType = empTypeSelect.SelectedKey,
                    PlannedJoinDate = DayText(joinPicker),
                    ProbationMonths = Math.Clamp(probMonths, 0, 12),
                    AccountProvisionMode = accModeSelect.SelectedKey,
                    OfferSalary = new OnboardingOfferSalaryDto
                    {
                        PayMode = payModeSelect.SelectedKey,
                        ProbationBaseCents = ParseYuanToCents(probSalaryInput.Text),
                        RegularBaseCents = ParseYuanToCents(regSalaryInput.Text),
                        SocialSecurityBaseCents = 550_000,
                        HousingFundBaseCents = 550_000,
                        HousingFundRateBp = 500
                    },
                    Remark = remarkInput.Text.Trim(),
                    SubmitImmediately = submitToggle.IsChecked == true
                };

                try
                {
                    created = await store.Api.Onboarding.CreateCaseAsync(req, lifetime.Token);
                    onboardingPreviewMode = false;
                }
                catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
                {
                    onboardingPreviewMode = true;
                    created = onboardingPreview.CreateCase(req, CurrentActorName);
                }
            },
            minWidth: 560);

        if (ok && created != null)
        {
            onboardingStatusFilter = "all";
            notice.Text = $"已为 {created.CandidateName} 创建入职单 {created.CaseNo}。";
            await RefreshOnboardingWorkspaceAsync(selectCaseId: created.Id);
        }
    }

    // ==================== 弹窗 2：岗位权限装配包管理 ====================

    private async Task OpenProvisionPresetsDialogAsync()
    {
        List<AccountProvisionPresetDto> presets;
        try
        {
            presets = await store.Api.Onboarding.ListProvisionPresetsAsync(lifetime.Token);
            onboardingPreviewMode = false;
        }
        catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
        {
            onboardingPreviewMode = true;
            presets = onboardingPreview.ListProvisionPresets();
        }

        var body = Stack(12);
        body.Children.Add(Text("入职选择「自动分配账号」时，系统将按拟入职部门与岗位关键词自动匹配下方权限包，自动赋予对应角色与沟通群组。", 12.5, false, true));

        foreach (var pr in presets)
        {
            var box = Stack(4);
            var h = new Grid();
            h.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            h.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            h.Children.Add(Text(pr.Name, 13.5, true));
            var badge = UiHelpers.StatusPill($"规则：{pr.UsernameRule}", P, S(10.5));
            Grid.SetColumn(badge, 1);
            h.Children.Add(badge);
            box.Children.Add(h);
            box.Children.Add(Text($"匹配部门：{pr.DepartmentName} · 岗位关键词：{pr.JobTitlePattern}", 12, false, true));
            box.Children.Add(Text($"默认角色：{string.Join("、", MapRoleList(pr.DefaultRoles))} · 默认群组：{string.Join("、", pr.DefaultImGroups)}", 12, false, true));
            body.Children.Add(UiHelpers.Card(box, P, new Thickness(12, 10, 12, 10), 8));
        }

        await Form("岗位权限装配包（自动开号规则）", body, "关闭", readOnly: true, minWidth: 520);
    }

    private Border MakeOnboardingStatusPill(string status, ThemePalette p)
    {
        var label = OnboardingStatus.Label(status);
        var color = status switch
        {
            OnboardingStatus.PendingApproval => p.Gold,
            OnboardingStatus.PreOnboarding => p.AccentFg,
            OnboardingStatus.Provisioning => p.Accent,
            OnboardingStatus.Completed => p.Good,
            OnboardingStatus.Rejected or OnboardingStatus.Cancelled => p.Bad,
            _ => p.Muted
        };
        return new Border
        {
            CornerRadius = new CornerRadius(99),
            Padding = new Thickness(8, 2, 8, 2),
            Background = UiHelpers.Brush(p.IsDark ? (byte)32 : (byte)22, color.R, color.G, color.B),
            BorderBrush = UiHelpers.Brush(p.IsDark ? (byte)86 : (byte)64, color.R, color.G, color.B),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = label,
                FontSize = S(10.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(color)
            }
        };
    }
}
