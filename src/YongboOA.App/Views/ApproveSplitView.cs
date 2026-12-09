using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 飞书审批 / 企业微信审批风格「审批中心」：
/// 顶部 4 大视图（发起申请应用广场 / 审批单据与完整流程 / 审批模板管理 / 权限与财务授权），全量直连 /oa-api/finance/*。
/// </summary>
public sealed class ApproveSplitView : Grid
{
    private enum CenterTab { Docs, Apply, Manage, Grants }

    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;

    private CenterTab _activeTab = CenterTab.Docs;
    private readonly Grid _topHeaderHost = new();
    private readonly Grid _bodyHost = new();

    // 审批单据双栏容器
    private readonly Grid _docsSplit = new();
    private readonly ColumnDefinition _queueCol;
    private readonly ColumnDefinition _splitCol;
    private readonly Grid _queueHost = new();
    private readonly GridSplitter _splitter = new()
    {
        Width = 4,
        ResizeBehavior = GridSplitter.GridResizeBehavior.PreviousAndNext,
        ResizeDirection = GridSplitter.GridResizeDirection.Columns,
        Background = new SolidColorBrush(Colors.Transparent)
    };
    private readonly ScrollViewer _detailScroller = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly StackPanel _detailRoot = new() { Spacing = 14, Padding = new Thickness(24, 20, 24, 28) };
    private readonly StackPanel _queueItemsStack = new() { Spacing = 4, Padding = new Thickness(8, 4, 8, 12) };
    private readonly ScrollViewer _queueScroller;
    private readonly List<(string BillId, Button Btn, Border Indicator, TextBlock CodeText)> _queueRows = [];
    private StackPanel? _segRow;
    private TextBox? _queueSearchBox;

    // 单据详情异步缓存（完整字段 / 明细 / 附件 / 审批步骤 / 时间轴 / 解密账号 / 入职办理单）
    private string? _hydratedDocId;
    private bool _hydratedRevealed;
    private bool _hydratingDoc;
    private OaFinanceDocumentDto? _hydratedDoc;
    private OnboardingCaseDto? _hydratedOnboardingCase;

    // 审批内联操作状态
    private string _inlineActionMode = ""; // "" | "return" | "reject" | "adjust" | "void"
    private string _actionCommentDraft = "";
    private string _adjustAmountDraft = "";
    private string _adjustReasonDraft = "";
    private string _adjustL1Draft = "";
    private string _adjustL2Draft = "";

    // 权限授权列表缓存
    private List<OaFinanceGrantUserDto> _grantUsers = [];
    private string _grantSearch = "";
    private bool _grantsLoading;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    private bool CanManageTemplates =>
        string.Equals(_store.FinanceTemplateLevel, "edit", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_store.FinanceTemplateLevel, "publish", StringComparison.OrdinalIgnoreCase);

    public ApproveSplitView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();
        _queueScroller = new ScrollViewer { Content = _queueItemsStack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        Grid.SetRow(_topHeaderHost, 0);
        Grid.SetRow(_bodyHost, 1);
        Children.Add(_topHeaderHost);
        Children.Add(_bodyHost);

        _queueCol = new ColumnDefinition { Width = new GridLength(324), MinWidth = 260, MaxWidth = 460 };
        _splitCol = new ColumnDefinition { Width = new GridLength(4) };
        _docsSplit.ColumnDefinitions.Add(_queueCol);
        _docsSplit.ColumnDefinitions.Add(_splitCol);
        _docsSplit.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 400 });

        Grid.SetColumn(_queueHost, 0);
        Grid.SetColumn(_splitter, 1);
        Grid.SetColumn(_detailScroller, 2);
        _detailScroller.Content = _detailRoot;
        _docsSplit.Children.Add(_queueHost);
        _docsSplit.Children.Add(_splitter);
        _docsSplit.Children.Add(_detailScroller);

        _store.BillSelectionChanged += OnBillSelectionChanged;
        Unloaded += (_, _) => _store.BillSelectionChanged -= OnBillSelectionChanged;

        Rebuild();
    }

    private void OnBillSelectionChanged() => UiDispatch.Run(_dq, "ApproveSplitView.Selection", () =>
    {
        ResetInlineAction();
        _hydratedDoc = null;
        _hydratedOnboardingCase = null;
        _hydratedDocId = null;
        _hydratedRevealed = false;
        UpdateQueueSelectionVisuals();
        if (_activeTab == CenterTab.Docs)
        {
            BuildDetail(_store.Settings.CurrentPalette);
            _detailScroller.ChangeView(null, 0, null, true);
            _ = HydrateSelectedDocumentAsync(reveal: false);
        }
    });

    private void ResetInlineAction()
    {
        _inlineActionMode = "";
        _actionCommentDraft = "";
        _adjustAmountDraft = "";
        _adjustReasonDraft = "";
        _adjustL1Draft = "";
        _adjustL2Draft = "";
    }

    public void RefreshData() => UiDispatch.Run(_dq, "ApproveSplitView.RefreshData", () =>
    {
        var p = _store.Settings.CurrentPalette;
        BuildTopHeader(p);
        if (_activeTab == CenterTab.Docs)
        {
            PopulateQueueItems(p);
            BuildDetail(p);
            if (_store.SelectedBillId != null && _hydratedDocId != _store.SelectedBillId)
                _ = HydrateSelectedDocumentAsync(reveal: false);
        }
        else
        {
            RenderActiveBody(p);
        }
    });

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        BuildTopHeader(p);
        BuildQueueShell(p);
        RenderActiveBody(p);
        if (_activeTab == CenterTab.Docs && _store.SelectedBillId != null)
            _ = HydrateSelectedDocumentAsync(reveal: false);
    }

    public void HandleKeyboardShortcut(Windows.System.VirtualKey key)
    {
        if (_activeTab != CenterTab.Docs || _store.Bills.Count == 0) return;
        var curIdx = _store.Bills.FindIndex(b => b.Id == _store.SelectedBillId);
        if (curIdx < 0) curIdx = 0;

        if (key == Windows.System.VirtualKey.Down)
        {
            var next = Math.Min(_store.Bills.Count - 1, curIdx + 1);
            _store.SelectBill(_store.Bills[next].Id);
        }
        else if (key == Windows.System.VirtualKey.Up)
        {
            var prev = Math.Max(0, curIdx - 1);
            _store.SelectBill(_store.Bills[prev].Id);
        }
        else if (key == Windows.System.VirtualKey.A && string.IsNullOrEmpty(_inlineActionMode))
        {
            var b = _store.Bills[curIdx];
            if (b.State == "待审批")
                _store.DecideBill(b.Id, approve: true);
        }
        else if (key == Windows.System.VirtualKey.R && string.IsNullOrEmpty(_inlineActionMode))
        {
            var b = _store.Bills[curIdx];
            if (b.State == "待审批")
            {
                _inlineActionMode = "return";
                BuildDetail(_store.Settings.CurrentPalette);
            }
        }
    }

    private void SwitchTab(CenterTab tab)
    {
        if (_activeTab == tab) return;
        _activeTab = tab;
        var p = _store.Settings.CurrentPalette;
        BuildTopHeader(p);
        RenderActiveBody(p);
        if (tab == CenterTab.Grants && _grantUsers.Count == 0 && !_grantsLoading)
            _ = LoadGrantsAsync();
        else if (tab == CenterTab.Docs && _store.SelectedBillId != null && _hydratedDocId != _store.SelectedBillId)
            _ = HydrateSelectedDocumentAsync(reveal: false);
    }

    // =========================================================================
    // 顶部飞书 / 企微风格导航栏
    // =========================================================================

    private void BuildTopHeader(ThemePalette p)
    {
        _topHeaderHost.Children.Clear();
        _topHeaderHost.ColumnDefinitions.Clear();
        _topHeaderHost.Background = UiHelpers.Brush(p.Card);
        _topHeaderHost.BorderBrush = UiHelpers.Brush(p.Line);
        _topHeaderHost.BorderThickness = new Thickness(0, 0, 0, 1);
        _topHeaderHost.Padding = new Thickness(20, 12, 20, 12);

        _topHeaderHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _topHeaderHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _topHeaderHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 左侧标题徽标
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(9),
            Background = UiHelpers.AccentGradient(p),
            Child = UiHelpers.Icon("check", S(15), new SolidColorBrush(Colors.White))
        });
        brand.Children.Add(new TextBlock
        {
            Text = "审批中心",
            FontSize = S(16.5),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        });
        _topHeaderHost.Children.Add(brand);

        // 中部飞书式 4 大视图胶囊切换
        var tabs = new List<(CenterTab Tab, string Label, string Icon)>
        {
            (CenterTab.Apply, "发起申请", "grid"),
            (CenterTab.Docs, "审批单据", "list"),
        };
        if (CanManageTemplates)
        {
            tabs.Add((CenterTab.Manage, "审批管理", "gear"));
            tabs.Add((CenterTab.Grants, "权限授权", "people"));
        }

        var tabStrip = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var (tab, label, icon) in tabs)
        {
            var cap = tab;
            var active = _activeTab == cap;
            var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            inner.Children.Add(UiHelpers.Icon(icon, S(12.5), active ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Sub)));
            inner.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = S(12.5),
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = active ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Sub),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (cap == CenterTab.Docs && (_store.FinanceDocCounts?.Todo ?? 0) > 0)
            {
                inner.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(999),
                    Padding = new Thickness(5.5, 0.5, 5.5, 0.5),
                    Background = UiHelpers.Brush(p.Accent),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = _store.FinanceDocCounts!.Todo.ToString(),
                        FontFamily = FontCatalog.MonospaceFont,
                        FontSize = S(10),
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Colors.White)
                    }
                });
            }
            var btn = new Button
            {
                Content = inner,
                Padding = new Thickness(14, 6, 14, 6),
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(active ? 1 : 0),
                BorderBrush = active ? UiHelpers.Brush(p.Accent, 70) : new SolidColorBrush(Colors.Transparent),
                Background = active ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent)
            };
            UiHelpers.ApplySurfaceHover(btn, p, active: active, transparentWhenIdle: true, bordered: active);
            btn.Click += (_, _) => SwitchTab(cap);
            tabStrip.Children.Add(btn);
        }
        var pillContainer = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(3),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = tabStrip
        };
        Grid.SetColumn(pillContainer, 1);
        _topHeaderHost.Children.Add(pillContainer);

        // 右侧操作区（按当前视图动态适配，避免在「发起申请」或「审批管理」页出现重复主按钮）
        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        rightBtns.Children.Add(UiHelpers.QuietButton("费用汇总", p, S(12), false, () => _ = ShowFinanceReportDialogAsync()));
        rightBtns.Children.Add(UiHelpers.QuietButton("刷新", p, S(12), false, () =>
        {
            _ = _store.RefreshLiveFinanceAsync();
            if (_activeTab == CenterTab.Grants) _ = LoadGrantsAsync();
            else if (_activeTab == CenterTab.Docs && _store.SelectedBillId != null) _ = HydrateSelectedDocumentAsync(_hydratedRevealed);
        }));
        if (_activeTab is CenterTab.Docs or CenterTab.Grants)
            rightBtns.Children.Add(UiHelpers.PrimaryButton("+ 发起申请", p, S(12.5), () => _ = OpenQuickApplyAsync()));
        Grid.SetColumn(rightBtns, 2);
        _topHeaderHost.Children.Add(rightBtns);
    }

    private async Task OpenQuickApplyAsync(OaFinanceTemplateDto? tpl = null)
    {
        if (XamlRoot == null) return;
        if (tpl == null)
        {
            var published = _store.FinancePublishedTemplates;
            if (published.Count == 0)
            {
                SwitchTab(CenterTab.Apply);
                _store.ShowToast("请先发布至少一个审批模板后再发起申请", "warn");
                return;
            }
            // 多模板时切到「发起申请」应用广场让员工自主选卡，避免绕过选卡盲开第一个模板；
            // 仅 1 个已发布模板时一步直达填单弹窗。
            if (published.Count > 1)
            {
                SwitchTab(CenterTab.Apply);
                return;
            }
            tpl = published[0];
        }
        var ok = await ApprovalComposeModal.ShowAsync(XamlRoot, _store, initialTemplate: tpl);
        if (ok)
        {
            SwitchTab(CenterTab.Docs);
            _store.SetFinanceQueue("mine");
        }
    }

    private void RenderActiveBody(ThemePalette p)
    {
        _bodyHost.Children.Clear();
        switch (_activeTab)
        {
            case CenterTab.Docs:
                PopulateQueueItems(p);
                BuildDetail(p);
                _bodyHost.Children.Add(_docsSplit);
                break;
            case CenterTab.Apply:
                _bodyHost.Children.Add(BuildApplyLauncherView(p));
                break;
            case CenterTab.Manage:
                _bodyHost.Children.Add(BuildTemplateManagerView(p));
                break;
            case CenterTab.Grants:
                _bodyHost.Children.Add(BuildGrantsManagerView(p));
                break;
        }
    }

    // =========================================================================
    // 视图 1：发起申请（飞书 / 企微应用广场式大图标卡片网格）
    // =========================================================================

    private ScrollViewer BuildApplyLauncherView(ThemePalette p)
    {
        var root = new StackPanel { Spacing = 20, Padding = new Thickness(24, 20, 24, 32), HorizontalAlignment = HorizontalAlignment.Stretch };

        // 顶部引导栏（避免与顶部 Tab「发起申请」重复）
        var hero = new Grid { ColumnSpacing = 16 };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heroText = new StackPanel { Spacing = 4 };
        heroText.Children.Add(new TextBlock
        {
            Text = "选择业务类型发起申请",
            FontSize = S(19),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        heroText.Children.Add(new TextBlock
        {
            Text = "支持关联真实订单核验、粘贴发票截图本地识别与自动匹配费用分类",
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(p.Sub)
        });
        hero.Children.Add(heroText);

        if (CanManageTemplates)
        {
            var manageBtn = UiHelpers.QuietButton("管理审批模板 →", p, S(12), false, () => SwitchTab(CenterTab.Manage));
            manageBtn.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(manageBtn, 1);
            hero.Children.Add(manageBtn);
        }
        root.Children.Add(hero);

        var published = _store.FinancePublishedTemplates;
        if (published.Count > 0)
        {
            var reimb = published.Where(t => t.IsReimbursement).ToList();
            var pay = published.Where(t => !t.IsReimbursement).ToList();

            if (reimb.Count > 0)
                root.Children.Add(BuildTemplateCardGroup("费用报销", "多行明细自动合计，支持关联订单核验与发票截图识别", reimb, p, new RgbColor(37, 99, 235)));
            if (pay.Count > 0)
                root.Children.Add(BuildTemplateCardGroup("对公与对私付款", "供应商货款、广告充值、外包结算及付款回单留档", pay, p, new RgbColor(217, 119, 6)));
        }
        else
        {
            // 纯净空状态：发起申请页只展示已上线的业务入口，配置模板统一在「审批管理」进行
            var emptyStack = new StackPanel { Spacing = 10, Padding = new Thickness(12, 36, 12, 36), HorizontalAlignment = HorizontalAlignment.Center };
            emptyStack.Children.Add(UiHelpers.Icon("grid", S(28), UiHelpers.Brush(p.Muted)));
            emptyStack.Children.Add(new TextBlock
            {
                Text = "暂无可发起的审批业务",
                FontSize = S(15.5),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(p.Fg),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            emptyStack.Children.Add(new TextBlock
            {
                Text = CanManageTemplates
                    ? "请前往「审批管理」启用并发布业务模板，上线后员工即可在此处发起申请。"
                    : "管理员尚未发布审批业务，请联系管理员配置上线。",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center
            });
            if (CanManageTemplates)
            {
                var goManage = UiHelpers.PrimaryButton("前往审批管理配置模板 →", p, S(12.5), () => SwitchTab(CenterTab.Manage));
                goManage.HorizontalAlignment = HorizontalAlignment.Center;
                goManage.Margin = new Thickness(0, 6, 0, 0);
                emptyStack.Children.Add(goManage);
            }
            root.Children.Add(UiHelpers.Card(emptyStack, p, new Thickness(24, 18, 24, 18), 14));
        }

        return new ScrollViewer
        {
            Content = root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }

    private StackPanel BuildTemplateCardGroup(string groupTitle, string groupSub, List<OaFinanceTemplateDto> items, ThemePalette p, RgbColor badgeColor)
    {
        var section = new StackPanel { Spacing = 10 };
        var head = new StackPanel { Spacing = 2 };
        head.Children.Add(new TextBlock { Text = groupTitle, FontSize = S(15), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        head.Children.Add(new TextBlock { Text = groupSub, FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) });
        section.Children.Add(head);

        var grid = new Grid { ColumnSpacing = 14, RowSpacing = 14 };
        const int cols = 3;
        for (var c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = (items.Count + cols - 1) / cols;
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var i = 0; i < items.Count; i++)
        {
            var tpl = items[i];
            var cardContent = new StackPanel { Spacing = 10 };

            var top = new Grid { ColumnSpacing = 12 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.Children.Add(new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(12),
                Background = UiHelpers.Brush(badgeColor),
                Child = UiHelpers.Icon(tpl.IsReimbursement ? "receipt" : "money", S(19), new SolidColorBrush(Colors.White))
            });
            var titleCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            titleCol.Children.Add(new TextBlock
            {
                Text = tpl.Name,
                FontSize = S(14.5),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var chLabels = tpl.Channels is { Count: > 0 }
                ? string.Join(" · ", tpl.Channels.Select(OaFinanceDocumentDto.ChannelLabel))
                : "通用支付方式";
            titleCol.Children.Add(new TextBlock
            {
                Text = chLabels,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(titleCol, 1);
            top.Children.Add(titleCol);
            cardContent.Children.Add(top);

            // 业务标签行：默认费用分类 + 订单关联能力
            var tagRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var (defL1, defL2) = tpl.ResolveDefaultCategory();
            tagRow.Children.Add(UiHelpers.AnchorPill($"{defL1} · {defL2}", p, S(10.5)));
            if (tpl.EffectiveOrderLinkMode == "required")
                tagRow.Children.Add(UiHelpers.StatusPill("需关联订单", p, S(10)));
            else if (tpl.EffectiveOrderLinkMode == "optional")
                tagRow.Children.Add(UiHelpers.StatusPill("可关联订单", p, S(10)));
            cardContent.Children.Add(tagRow);

            cardContent.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(tpl.Evidence) ? "点击立即发起标准化审批申请" : tpl.Evidence!,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Sub),
                MaxLines = 2,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var metaRow = new Grid();
            var nodeCount = tpl.GetEffectiveApprovalNodes().Count;
            metaRow.Children.Add(new TextBlock
            {
                Text = $"{nodeCount} 级审批 · 支持发票识别",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
            var goLabel = new TextBlock
            {
                Text = "立即发起 →",
                FontSize = S(11.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.AccentFg),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            metaRow.Children.Add(goLabel);
            cardContent.Children.Add(metaRow);

            var cardBtn = new Button
            {
                Content = cardContent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(16, 14, 16, 14),
                CornerRadius = new CornerRadius(14),
                Background = UiHelpers.Brush(p.Card),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1)
            };
            UiHelpers.ApplySurfaceHover(cardBtn, p, active: false, idleSurface: p.Card, bordered: true);
            cardBtn.Click += (_, _) => _ = OpenQuickApplyAsync(tpl);

            Grid.SetRow(cardBtn, i / cols);
            Grid.SetColumn(cardBtn, i % cols);
            grid.Children.Add(cardBtn);
        }

        section.Children.Add(grid);
        return section;
    }

    private Grid BuildPresetsGrid(ThemePalette p, string ctaLabel)
    {
        var presets = ApprovalTemplateEditorModal.GetStandardPresets();
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rowCount = (presets.Count + 1) / 2;
        for (var r = 0; r < rowCount; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var colors = new[]
        {
            new RgbColor(217, 119, 6),   // 采购货款 - 琥珀金
            new RgbColor(139, 92, 246),  // 电商运营 - 紫罗兰
            new RgbColor(14, 165, 233),  // 国际货代 - 天蓝
            new RgbColor(37, 99, 235),   // 房租水电 - 飞书蓝
            new RgbColor(16, 185, 129),  // 兼职劳务 - 翡翠绿
            new RgbColor(236, 72, 153)   // 日常差旅 - 玫瑰红
        };

        for (var i = 0; i < presets.Count; i++)
        {
            var preset = presets[i];
            var col = colors[i % colors.Length];
            var inner = new Grid { ColumnSpacing = 12 };
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            inner.Children.Add(new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(10),
                Background = UiHelpers.Brush(col),
                VerticalAlignment = VerticalAlignment.Center,
                Child = UiHelpers.Icon(preset.IconSymbol, S(17), new SolidColorBrush(Colors.White))
            });

            var info = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            var headRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            headRow.Children.Add(new TextBlock { Text = $"{preset.Name}（{preset.Type}）", FontSize = S(13.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
            headRow.Children.Add(UiHelpers.AnchorPill($"{preset.DefaultL1} · {preset.DefaultL2}", p, S(10)));
            info.Children.Add(headRow);
            info.Children.Add(new TextBlock { Text = preset.Tagline, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(info, 1);
            inner.Children.Add(info);

            var btn = UiHelpers.QuietButton(ctaLabel, p, S(11.5), false, async () =>
            {
                if (XamlRoot == null) return;
                await ApprovalTemplateEditorModal.ShowTemplateEditorAsync(XamlRoot, _store, preset: preset);
                RenderActiveBody(_store.Settings.CurrentPalette);
            });
            btn.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(btn, 2);
            inner.Children.Add(btn);

            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 12, 14, 12),
                Background = UiHelpers.Brush(p.Feed),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Child = inner
            };
            Grid.SetRow(card, i / 2);
            Grid.SetColumn(card, i % 2);
            grid.Children.Add(card);
        }
        return grid;
    }

    // =========================================================================
    // 视图 2：审批单据（左 5 队列 + 搜索 / 右完整单据详情 + 可视化流程 + 全场景操作栏）
    // =========================================================================

    private void BuildQueueShell(ThemePalette p)
    {
        _queueHost.Children.Clear();
        _queueHost.RowDefinitions.Clear();
        _queueHost.Background = UiHelpers.Brush(p.Feed);
        _queueHost.BorderBrush = UiHelpers.Brush(p.Line);
        _queueHost.BorderThickness = new Thickness(0, 0, 1, 0);

        _queueHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _queueHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _queueHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new StackPanel { Spacing = 9, Padding = new Thickness(12, 12, 12, 10) };

        // 搜索框
        _queueSearchBox = new TextBox
        {
            PlaceholderText = "搜索单号、事由、申请人、订单号...",
            Text = _store.FinanceSearchQuery,
            FontSize = S(12)
        };
        _queueSearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
                _store.SetFinanceSearch(_queueSearchBox.Text);
        };
        head.Children.Add(_queueSearchBox);

        // 飞书 / 企微 5 队列切换条
        _segRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        head.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(3),
                Background = UiHelpers.Brush(18, 128, 128, 128),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Child = _segRow
            }
        });
        _queueHost.Children.Add(head);

        Grid.SetRow(_queueScroller, 1);
        _queueHost.Children.Add(_queueScroller);

        var hintRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Padding = new Thickness(12, 7, 12, 7) };
        hintRow.Children.Add(new TextBlock { Text = "↑↓ 切换单据", FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
        hintRow.Children.Add(new TextBlock { Text = "A 同意", FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
        hintRow.Children.Add(new TextBlock { Text = "R 退回", FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
        var hintBorder = new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = hintRow
        };
        Grid.SetRow(hintBorder, 2);
        _queueHost.Children.Add(hintBorder);

        PopulateQueueItems(p);
    }

    private void PopulateQueueItems(ThemePalette p)
    {
        if (_segRow != null)
        {
            _segRow.Children.Clear();
            var c = _store.FinanceDocCounts;
            foreach (var (qKey, label, cnt) in new[]
            {
                ("todo", "待我审", c?.Todo ?? 0),
                ("mine", "我发起", c?.Mine ?? 0),
                ("done", "我已审", c?.Done ?? 0),
                ("cc", "抄送我", c?.Cc ?? 0),
                ("all", "全部", c?.All ?? 0)
            })
            {
                var active = _store.FinanceQueue == qKey;
                var cap = qKey;
                var display = cnt > 0 ? $"{label} {cnt}" : label;
                var btn = new Button
                {
                    Content = new TextBlock
                    {
                        Text = display,
                        FontSize = S(11.5),
                        FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = active ? UiHelpers.Brush(p.Fg) : UiHelpers.Brush(p.Sub)
                    },
                    MinHeight = 25,
                    Padding = new Thickness(9, 3, 9, 3),
                    CornerRadius = new CornerRadius(7),
                    Background = active ? UiHelpers.Brush(p.Card) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0)
                };
                if (active)
                    UiHelpers.ApplyButtonVisualStates(btn, UiHelpers.Brush(p.Card), UiHelpers.Brush(p.Card));
                else
                    UiHelpers.ApplySurfaceHover(btn, p, active: false, transparentWhenIdle: true);
                btn.Click += (_, _) => _store.SetFinanceQueue(cap);
                _segRow.Children.Add(btn);
            }
        }

        _queueItemsStack.Children.Clear();
        _queueRows.Clear();

        if (_store.Bills.Count == 0)
        {
            var emptyBox = new StackPanel { Spacing = 8, Padding = new Thickness(12, 28, 12, 20), HorizontalAlignment = HorizontalAlignment.Center };
            emptyBox.Children.Add(new TextBlock
            {
                Text = _store.FinanceQueue == "todo" ? "太棒了，当前没有待你审批的单据" : "当前分类下暂无审批单据",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            emptyBox.Children.Add(UiHelpers.QuietButton("+ 发起新申请", p, S(11.5), false, () => _ = OpenQuickApplyAsync()));
            _queueItemsStack.Children.Add(emptyBox);
            return;
        }

        foreach (var b in _store.Bills)
        {
            var selected = b.Id == _store.SelectedBillId;
            var bid = b.Id;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var indicator = new Border
            {
                Width = 3,
                CornerRadius = new CornerRadius(2),
                Background = UiHelpers.Brush(p.Accent),
                Margin = new Thickness(0, 4, 8, 4),
                Visibility = selected ? Visibility.Visible : Visibility.Collapsed
            };
            grid.Children.Add(indicator);

            var col = new StackPanel { Spacing = 4 };
            var top = new Grid();
            var codeTb = new TextBlock
            {
                Text = ApiValueHelpers.FormatCompactDocId(b.Id),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(10.5),
                Foreground = selected ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            };
            top.Children.Add(codeTb);
            var stPill = UiHelpers.StatusPill(b.State, p, S(10));
            stPill.HorizontalAlignment = HorizontalAlignment.Right;
            top.Children.Add(stPill);
            col.Children.Add(top);

            col.Children.Add(new TextBlock
            {
                Text = b.Title,
                FontSize = S(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var bot = new Grid();
            bot.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(b.Note) ? b.Applicant : $"{b.Applicant} · {b.Note}",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 80, 0)
            });
            bot.Children.Add(new TextBlock
            {
                Text = $"¥{b.Amount}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(p.Fg),
                HorizontalAlignment = HorizontalAlignment.Right
            });
            col.Children.Add(bot);

            Grid.SetColumn(col, 1);
            grid.Children.Add(col);

            var btn = new Button
            {
                Content = grid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(selected ? 6 : 12, 10, 12, 10),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(0),
                Background = selected ? UiHelpers.Brush(p.AccentSoft) : new SolidColorBrush(Colors.Transparent)
            };
            btn.Click += (_, _) => _store.SelectBill(bid);

            _queueRows.Add((bid, btn, indicator, codeTb));
            _queueItemsStack.Children.Add(btn);
        }
    }

    private void UpdateQueueSelectionVisuals()
    {
        var p = _store.Settings.CurrentPalette;
        var accentSoft = UiHelpers.Brush(p.AccentSoft);
        var transparent = new SolidColorBrush(Colors.Transparent);
        var accentFg = UiHelpers.Brush(p.AccentFg);
        var mutedFg = UiHelpers.Brush(p.Muted);

        foreach (var (bid, btn, indicator, codeTb) in _queueRows)
        {
            var on = bid == _store.SelectedBillId;
            indicator.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            btn.Background = on ? accentSoft : transparent;
            btn.Padding = new Thickness(on ? 6 : 12, 10, 12, 10);
            codeTb.Foreground = on ? accentFg : mutedFg;
        }
    }

    private async Task HydrateSelectedDocumentAsync(bool reveal)
    {
        var id = _store.SelectedBillId;
        if (string.IsNullOrWhiteSpace(id) || !_store.IsLiveConnected) return;

        var bill = _store.Bills.FirstOrDefault(x => x.Id == id);
        _hydratingDoc = true;
        try
        {
            if (bill?.ItemKind == "onboarding")
            {
                var oc = await _store.Api.Onboarding.GetCaseAsync(id, reveal: reveal).ConfigureAwait(false);
                UiDispatch.Run(_dq, "ApproveSplitView.HydrateOnboarding", () =>
                {
                    if (_store.SelectedBillId != id) return;
                    _hydratedOnboardingCase = oc;
                    _hydratedDoc = null;
                    _hydratedDocId = id;
                    _hydratedRevealed = reveal;
                    _hydratingDoc = false;
                    if (_activeTab == CenterTab.Docs)
                        BuildDetail(_store.Settings.CurrentPalette);
                });
                return;
            }

            var doc = await _store.Api.Finance.GetDocumentAsync(id, reveal: reveal).ConfigureAwait(false);
            UiDispatch.Run(_dq, "ApproveSplitView.HydrateDoc", () =>
            {
                if (_store.SelectedBillId != id) return;
                _hydratedDoc = doc;
                _hydratedOnboardingCase = null;
                _hydratedDocId = id;
                _hydratedRevealed = reveal;
                _hydratingDoc = false;
                if (_activeTab == CenterTab.Docs)
                    BuildDetail(_store.Settings.CurrentPalette);
            });
        }
        catch (Exception ex)
        {
            UiDispatch.Run(_dq, "ApproveSplitView.HydrateDocErr", () =>
            {
                _hydratingDoc = false;
                CrashLogger.Log("ApproveSplitView.HydrateSelectedDocument", ex);
            });
        }
    }

    private void BuildOnboardingApprovalDetail(ApprovalBill b, ThemePalette p)
    {
        var oc = _hydratedDocId == b.Id ? _hydratedOnboardingCase : null;

        // 1. 顶部抬头卡
        var head = new StackPanel { Spacing = 10 };
        var kicker = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        kicker.Children.Add(UiHelpers.AnchorPill("员工入职审批", p, S(11)));
        if (oc != null && !string.IsNullOrWhiteSpace(oc.CaseNo))
            kicker.Children.Add(new TextBlock { Text = oc.CaseNo, FontFamily = FontCatalog.MonospaceFont, FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
        kicker.Children.Add(UiHelpers.StatusPill(oc != null ? OnboardingStatus.Label(oc.Status) : b.State, p, S(10.5)));
        head.Children.Add(kicker);

        head.Children.Add(new TextBlock
        {
            Text = oc != null ? $"{oc.CandidateName} · {oc.JobTitle}" : b.Title,
            FontSize = S(19),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg)
        });

        if (oc == null)
        {
            head.Children.Add(new TextBlock
            {
                Text = _hydratingDoc ? "正在加载入职办理单完整信息…" : "入职单详情暂未加载，请点击重试。",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            if (!_hydratingDoc)
                head.Children.Add(UiHelpers.QuietButton("重新加载详情", p, S(12), false, () => _ = HydrateSelectedDocumentAsync(reveal: false)));
            _detailRoot.Children.Add(UiHelpers.Card(head, p));
            return;
        }

        var regularTotal = oc.OfferSalary.RegularTotalCents;
        var probationTotal = oc.OfferSalary.ProbationTotalCents;
        var summaryRow = new TextBlock
        {
            Text = $"用工类型：{OnboardingCatalog.EmploymentLabel(oc.EmploymentType)} · 计划报到：{oc.PlannedJoinDate} · 试用期：{oc.ProbationMonths} 个月 · 转正总包：{OnboardingCatalog.FormatCentsShort(regularTotal)}/月（试用期 {OnboardingCatalog.FormatCentsShort(probationTotal)}/月）",
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        };
        head.Children.Add(summaryRow);
        if (regularTotal >= 1_200_000)
        {
            head.Children.Add(new TextBlock
            {
                Text = "注：月总包达到 ¥12,000，系统已按规则自动触发总经办加签节点。",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Gold),
                FontWeight = FontWeights.SemiBold
            });
        }
        _detailRoot.Children.Add(UiHelpers.Card(head, p));

        // 2. 候选人与 Offer 薪酬卡片
        var infoStack = new StackPanel { Spacing = 8 };
        infoStack.Children.Add(new TextBlock { Text = "入职条件与薪酬方案", FontSize = S(14), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        var rows = new (string K, string V)[]
        {
            ("候选人 / 手机", $"{oc.CandidateName} · {oc.Mobile}" + (string.IsNullOrWhiteSpace(oc.Email) ? "" : $" · {oc.Email}")),
            ("部门 / 职级", $"{(string.IsNullOrWhiteSpace(oc.DepartmentName) ? $"部门 #{oc.DepartmentId}" : oc.DepartmentName)} · {oc.JobTitle}" + (string.IsNullOrWhiteSpace(oc.JobLevel) ? "" : $" ({oc.JobLevel})")),
            ("计薪方式", OnboardingCatalog.PayModeLabel(oc.OfferSalary.PayMode)),
            ("底薪明细", $"转正底薪 {OnboardingCatalog.FormatCentsShort(oc.OfferSalary.RegularBaseCents)} · 试用底薪 {OnboardingCatalog.FormatCentsShort(oc.OfferSalary.ProbationBaseCents)}"),
            ("津贴 / 绩效 / 餐交", $"岗位津贴 {OnboardingCatalog.FormatCentsShort(oc.OfferSalary.PositionAllowanceCents)} · 绩效目标 {OnboardingCatalog.FormatCentsShort(oc.OfferSalary.PerformanceTargetCents)} · 餐交补贴 {OnboardingCatalog.FormatCentsShort(oc.OfferSalary.MealTransportCents)}"),
            ("社保 / 公积金基数", $"社保 {OnboardingCatalog.FormatCentsShort(oc.OfferSalary.SocialSecurityBaseCents)} · 公积金 {OnboardingCatalog.FormatCentsShort(oc.OfferSalary.HousingFundBaseCents)} ({oc.OfferSalary.HousingFundRateBp / 100.0:F1}%)"),
            ("备注说明", string.IsNullOrWhiteSpace(oc.Remark) ? "—" : oc.Remark!)
        };
        foreach (var (k, v) in rows)
        {
            var r = new Grid { ColumnSpacing = 12 };
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r.Children.Add(new TextBlock { Text = k, FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) });
            var val = new TextBlock { Text = v, FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(val, 1);
            r.Children.Add(val);
            infoStack.Children.Add(r);
        }
        _detailRoot.Children.Add(UiHelpers.Card(infoStack, p));

        // 3. 审批节点流
        if (oc.ApprovalSteps.Count > 0)
        {
            var flowStack = new StackPanel { Spacing = 8 };
            flowStack.Children.Add(new TextBlock { Text = "入职审批流程", FontSize = S(14), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            foreach (var st in oc.ApprovalSteps.OrderBy(x => x.StepNo))
            {
                var line = new Grid { ColumnSpacing = 10 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var desc = $"第 {st.StepNo} 步 · {st.NodeName}" + (string.IsNullOrWhiteSpace(st.ApproverName) ? $" (UID {st.ApproverId})" : $" · {st.ApproverName}");
                if (!string.IsNullOrWhiteSpace(st.Comment)) desc += $" · 意见：{st.Comment}";
                line.Children.Add(new TextBlock { Text = desc, FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap });
                var stText = st.Status switch { "approved" => "已通过", "pending" => "审批中", "returned" => "已退回", "rejected" => "已拒绝", _ => "等待中" };
                var pill = UiHelpers.StatusPill(stText, p, S(10.5));
                Grid.SetColumn(pill, 1);
                line.Children.Add(pill);
                flowStack.Children.Add(line);
            }
            _detailRoot.Children.Add(UiHelpers.Card(flowStack, p));
        }

        // 4. 审批操作栏
        if (string.Equals(oc.Status, OnboardingStatus.PendingApproval, StringComparison.OrdinalIgnoreCase))
        {
            var actStack = new StackPanel { Spacing = 10 };
            var commentBox = new TextBox
            {
                Header = "审批意见（退回或拒绝时必填）",
                PlaceholderText = "填写意见或核准说明…",
                Text = _actionCommentDraft
            };
            commentBox.TextChanged += (_, _) => _actionCommentDraft = commentBox.Text;
            actStack.Children.Add(commentBox);

            async Task SubmitOnboardingDecision(string decisionAction, string label)
            {
                if (decisionAction is "return" or "reject" && string.IsNullOrWhiteSpace(_actionCommentDraft))
                {
                    _store.ShowToast($"{label}前请先填写审批意见", "warn");
                    return;
                }
                try
                {
                    await _store.Api.Onboarding.DecideCaseAsync(oc.Id, new OnboardingDecisionRequestDto
                    {
                        Action = decisionAction,
                        Comment = _actionCommentDraft.Trim(),
                        Version = oc.Version
                    });
                    _actionCommentDraft = "";
                    _store.ShowToast($"已完成入职审批：{oc.CandidateName}（{label}）", "checkmark");
                    _ = _store.RefreshLiveFinanceAsync();
                    _ = _store.RefreshLiveNotificationsAsync();
                }
                catch (Exception ex) { _store.ShowToast($"入职审批操作失败：{ex.Message}", "warn"); }
            }

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            btnRow.Children.Add(UiHelpers.PrimaryButton("同意入职", p, S(12.5), () => _ = SubmitOnboardingDecision("approve", "同意")));
            btnRow.Children.Add(UiHelpers.QuietButton("退回修改", p, S(12.5), false, () => _ = SubmitOnboardingDecision("return", "退回修改")));
            btnRow.Children.Add(UiHelpers.DangerButton("拒绝", p, S(12.5), () => _ = SubmitOnboardingDecision("reject", "拒绝")));
            btnRow.Children.Add(UiHelpers.GhostButton("前往人事入职管理", p, S(12), () => _store.OpenModule(OaModule.People)));
            actStack.Children.Add(btnRow);

            _detailRoot.Children.Add(UiHelpers.Card(actStack, p));
        }
    }

    private void BuildDetail(ThemePalette p)
    {
        _detailRoot.Children.Clear();
        var rawBanner = _store.GetModuleBanner(OaModule.Approve);
        var effectiveBanner = rawBanner is { State: ModuleAccessState.Empty } ? null : rawBanner;
        var bannerCard = UiHelpers.ModuleBannerCard(effectiveBanner, p, S(12.5), onRetry: () => _ = _store.RefreshLiveFinanceAsync());
        if (bannerCard != null) _detailRoot.Children.Add(bannerCard);

        var b = _store.Bills.FirstOrDefault(x => x.Id == _store.SelectedBillId) ?? _store.Bills.FirstOrDefault();
        if (b == null)
        {
            var empty = new StackPanel { Spacing = 10, Padding = new Thickness(28, 52, 28, 52), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(UiHelpers.Icon("check", S(28), UiHelpers.Brush(p.Muted)));
            empty.Children.Add(new TextBlock { Text = "从左侧选择一张审批单据，或直接发起新申请", FontSize = S(15), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Center });
            empty.Children.Add(new TextBlock { Text = "完整表单字段、费用明细、发票附件、可视化审批流程与操作记录都在这里一目了然。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Center });
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            btnRow.Children.Add(UiHelpers.PrimaryButton("+ 发起申请", p, S(12.5), () => SwitchTab(CenterTab.Apply)));
            if (CanManageTemplates)
                btnRow.Children.Add(UiHelpers.QuietButton("配置审批模板", p, S(12.5), false, () => SwitchTab(CenterTab.Manage)));
            empty.Children.Add(btnRow);
            _detailRoot.Children.Add(UiHelpers.Card(empty, p));
            return;
        }

        if (b.ItemKind == "onboarding")
        {
            BuildOnboardingApprovalDetail(b, p);
            return;
        }

        var full = _hydratedDocId == b.Id ? _hydratedDoc : null;
        var effectiveState = full != null ? WorkspaceStore.MapFinanceState(full.State) : b.State;
        var rawState = (full?.State ?? b.RawState ?? "").Trim().ToLowerInvariant();
        var tplName = full?.Template?.Name ?? full?.TemplateName ?? "财务审批";

        // === 1. 飞书风格单据抬头卡（单号、模板标签、状态章、大标题、金额对比）===
        var headStack = new StackPanel { Spacing = 10 };
        var kicker = new Grid();
        var leftKicker = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        leftKicker.Children.Add(UiHelpers.AnchorPill(tplName, p, S(11)));
        var idBtn = UiHelpers.QuietButton($"单号 {b.Id}", p, S(11), false, () =>
        {
            var dp = new DataPackage();
            dp.SetText(b.Id);
            Clipboard.SetContent(dp);
            _store.ShowToast($"已复制单号 {b.Id}", "checkmark");
        });
        leftKicker.Children.Add(idBtn);
        if (_hydratingDoc)
            leftKicker.Children.Add(new TextBlock { Text = "同步完整详情中...", FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
        kicker.Children.Add(leftKicker);

        var statePill = UiHelpers.StatusPill(effectiveState, p, S(11.5));
        statePill.HorizontalAlignment = HorizontalAlignment.Right;
        kicker.Children.Add(statePill);
        headStack.Children.Add(kicker);

        headStack.Children.Add(new TextBlock
        {
            Text = full?.DisplayTitle ?? b.Title,
            FontSize = S(21),
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });

        // 4 格事实条
        var factsGrid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        var amtCents = full?.EffectiveAmountCents ?? b.AmountCents;
        var approvedCents = full?.ApprovedAmountCents;
        var amountDisplay = approvedCents.HasValue && approvedCents.Value != amtCents
            ? $"¥{approvedCents.Value / 100m:N2}（原 ¥{amtCents / 100m:N2}）"
            : $"¥{amtCents / 100m:N2}";

        var facts = new (string Label, string Val, bool Big)[]
        {
            ("申请人", string.IsNullOrWhiteSpace(full?.DepartmentName) ? b.Applicant : $"{b.Applicant} · {full!.DepartmentName}", false),
            ("支付方式", OaFinanceDocumentDto.ChannelLabel(full?.Channel), false),
            ("提交时间", string.IsNullOrWhiteSpace(full?.DisplaySubmittedAt) ? "—" : full!.DisplaySubmittedAt, false),
            (approvedCents.HasValue && approvedCents.Value != amtCents ? "核准金额" : "申请金额", amountDisplay, true)
        };
        for (var i = 0; i < facts.Length; i++)
        {
            factsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (lbl, val, big) = facts[i];
            var cell = new StackPanel { Spacing = 3, Padding = new Thickness(12, 10, 12, 10) };
            cell.Children.Add(new TextBlock { Text = lbl, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
            cell.Children.Add(new TextBlock
            {
                Text = val,
                FontFamily = big ? FontCatalog.MonospaceFont : FontCatalog.Resolve(_store.Settings.Font),
                FontSize = big ? S(16.5) : S(13),
                FontWeight = FontWeights.Bold,
                Foreground = big ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var cellBorder = new Border
            {
                BorderBrush = i < facts.Length - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < facts.Length - 1 ? new Thickness(0, 0, 1, 0) : new Thickness(0),
                Child = cell
            };
            Grid.SetColumn(cellBorder, i);
            factsGrid.Children.Add(cellBorder);
        }
        headStack.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = factsGrid
        });
        headStack.Children.Add(new TextBlock
        {
            Text = $"人民币财务大写：{FinanceTaxonomy.ToChineseRmbUpper(approvedCents ?? amtCents)}",
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted)
        });
        _detailRoot.Children.Add(UiHelpers.Card(headStack, p, new Thickness(18, 16, 18, 16), 14));

        // === 2. 收款账户 + 申请事由 + 自定义表单字段 ===
        var infoStack = new StackPanel { Spacing = 10 };
        var infoHead = new Grid();
        infoHead.Children.Add(new TextBlock { Text = "单据完整信息", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
        if (full != null && !string.IsNullOrWhiteSpace(full.Account))
        {
            var revealBtn = UiHelpers.QuietButton(_hydratedRevealed ? "已显示完整账号" : "查看完整收款账号", p, S(11.5), _hydratedRevealed, () =>
            {
                if (!_hydratedRevealed) _ = HydrateSelectedDocumentAsync(reveal: true);
            });
            revealBtn.HorizontalAlignment = HorizontalAlignment.Right;
            infoHead.Children.Add(revealBtn);
        }
        infoStack.Children.Add(infoHead);

        void AddKvRow(string k, string? v, bool mono = false)
        {
            if (string.IsNullOrWhiteSpace(v)) return;
            var r = new Grid { ColumnSpacing = 12 };
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r.Children.Add(new TextBlock { Text = k, FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) });
            var valTb = new TextBlock
            {
                Text = v,
                FontSize = S(12.5),
                FontFamily = mono ? FontCatalog.MonospaceFont : FontCatalog.Resolve(_store.Settings.Font),
                Foreground = UiHelpers.Brush(p.Fg),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            };
            Grid.SetColumn(valTb, 1);
            r.Children.Add(valTb);
            infoStack.Children.Add(r);
        }

        AddKvRow("申请事由", full?.Reason ?? b.Note);
        if (full != null)
        {
            var (accL1, accL2, _) = full.ResolveAccountingCategory();
            var mapRow = new Grid { ColumnSpacing = 12 };
            mapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
            mapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mapRow.Children.Add(new TextBlock { Text = "费用分类", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
            var mapRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            mapRight.Children.Add(UiHelpers.AnchorPill($"{accL1} · {accL2}", p, S(11)));
            Grid.SetColumn(mapRight, 1);
            mapRow.Children.Add(mapRight);
            infoStack.Children.Add(mapRow);
        }
        AddKvRow("收款户名", full?.Holder);
        AddKvRow("开户行 / 平台", full?.Bank);
        AddKvRow("收款账号", full?.Account, mono: true);
        if (full?.SourceReference != null && !string.IsNullOrWhiteSpace(full.SourceReference.Number))
            AddKvRow("关联业务单号", full.SourceReference.Number, mono: true);

        if (full?.Extra != null)
        {
            foreach (var kv in full.Extra)
            {
                if (string.Equals(kv.Key, "关联订单明细", StringComparison.Ordinal) ||
                    string.Equals(kv.Key, "关联订单号", StringComparison.Ordinal))
                    continue;
                var str = kv.Value.ValueKind == System.Text.Json.JsonValueKind.String
                    ? kv.Value.GetString()
                    : kv.Value.ToString();
                AddKvRow(kv.Key, str);
            }
        }

        if (full?.Payment != null)
        {
            infoStack.Children.Add(UiHelpers.HairlineHorizontal(p));
            infoStack.Children.Add(new TextBlock { Text = "财务实付记录", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Good) });
            AddKvRow("实付日期", full.Payment.Date);
            AddKvRow("实付金额", $"¥{full.Payment.AmountCents / 100m:N2}", mono: true);
            AddKvRow("交易流水号", string.IsNullOrWhiteSpace(full.Payment.BankReference) ? "历史流水未记录" : full.Payment.BankReference, mono: true);
        }
        _detailRoot.Children.Add(UiHelpers.Card(infoStack, p, new Thickness(18, 14, 18, 14), 14));

        // === 2.5 关联订单核验卡（支持直跳订单中心核验真伪与刷单标记）===
        var linkedOrders = full?.GetEffectiveLinkedOrders() ?? [];
        if (linkedOrders.Count > 0)
        {
            var ordStack = new StackPanel { Spacing = 8 };
            var ordHead = new Grid();
            var matchedSum = linkedOrders.Where(o => o.Matched && o.OrderAmountCents is > 0).Sum(o => o.OrderAmountCents!.Value);
            ordHead.Children.Add(new TextBlock
            {
                Text = matchedSum > 0
                    ? $"关联订单（{linkedOrders.Count} 单 · 订单合计 ¥{matchedSum / 100m:N2}）"
                    : $"关联订单（{linkedOrders.Count} 单）",
                FontSize = S(14),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center
            });
            ordStack.Children.Add(ordHead);

            foreach (var ord in linkedOrders)
            {
                var capNo = ord.OnlineOrderNo;
                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { Spacing = 2 };
                var l1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                l1.Children.Add(new TextBlock
                {
                    Text = capNo,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg),
                    IsTextSelectionEnabled = true,
                    VerticalAlignment = VerticalAlignment.Center
                });
                l1.Children.Add(UiHelpers.TonePill(ord.Matched ? "已命中" : (ord.Ambiguous ? "多笔待核对" : "未查到"), ord.Matched ? p.Good : p.Muted, S(10)));
                if (ord.IsBrush) l1.Children.Add(UiHelpers.TonePill("刷单", p.Gold, S(10)));
                var dupNo = ord.EffectiveDuplicateDocNo;
                if (!string.IsNullOrWhiteSpace(dupNo)) l1.Children.Add(UiHelpers.TonePill($"重复关联 {dupNo}", p.Bad, S(10)));
                else if (ord.DuplicateRisk) l1.Children.Add(UiHelpers.TonePill("重复风险", p.Bad, S(10)));
                left.Children.Add(l1);

                if (ord.Matched)
                {
                    var meta = new List<string>();
                    if (!string.IsNullOrWhiteSpace(ord.ShopName)) meta.Add(ord.ShopName!);
                    if (!string.IsNullOrWhiteSpace(ord.Platform)) meta.Add(ord.Platform!);
                    if (ord.OrderAmountCents is > 0) meta.Add($"订单实付 ¥{ord.OrderAmountCents.Value / 100m:N2}");
                    if (!string.IsNullOrWhiteSpace(ord.OrderTime)) meta.Add(ord.OrderTime!.Length >= 10 ? ord.OrderTime[..10] : ord.OrderTime);
                    left.Children.Add(new TextBlock { Text = string.Join(" · ", meta), FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Sub) });
                }
                row.Children.Add(left);

                var openOrdBtn = UiHelpers.QuietButton("查订单", p, S(11), false, () =>
                {
                    try
                    {
                        var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                        dp.SetText(capNo);
                        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                    }
                    catch { }
                    _store.OpenTab(OaModule.Orders, "orders", 0);
                    _store.ShowToast($"已复制单号 {capNo}，进入订单中心", "checkmark");
                });
                openOrdBtn.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(openOrdBtn, 1);
                row.Children.Add(openOrdBtn);

                ordStack.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(12, 8, 12, 8),
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = !string.IsNullOrWhiteSpace(ord.DuplicateDocNo) ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = row
                });
            }
            _detailRoot.Children.Add(UiHelpers.Card(ordStack, p, new Thickness(18, 14, 18, 14), 14));
        }

        // === 3. 报销费用明细表（如果有 items）===
        if (full?.Items is { Count: > 0 })
        {
            var itemsStack = new StackPanel { Spacing = 8 };
            itemsStack.Children.Add(new TextBlock
            {
                Text = $"费用报销明细（共 {full.Items.Count} 条）",
                FontSize = S(14.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg)
            });

            foreach (var item in full.Items)
            {
                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var (parsedL1, parsedL2) = FinanceTaxonomy.ParseCategoryPath(item.Category, item.L1Category, item.L2Category);
                var catCol = new StackPanel { Spacing = 3 };
                var catLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                if (!string.IsNullOrWhiteSpace(parsedL1))
                    catLine.Children.Add(UiHelpers.AnchorPill(parsedL1, p, S(10)));
                catLine.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(parsedL2) ? item.Category : parsedL2,
                    FontSize = S(12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg),
                    VerticalAlignment = VerticalAlignment.Center
                });
                catCol.Children.Add(catLine);
                catCol.Children.Add(new TextBlock { Text = item.OccurredOn, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
                row.Children.Add(catCol);

                var invTb = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(item.InvoiceNo) ? "无发票号" : $"发票 {item.InvoiceNo}",
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(p.Sub),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(invTb, 1);
                row.Children.Add(invTb);

                var descTb = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(item.Description) ? "—" : item.Description,
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Sub),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(descTb, 2);
                row.Children.Add(descTb);

                var amtCol = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                amtCol.Children.Add(new TextBlock
                {
                    Text = $"¥{item.AmountCents / 100m:N2}",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(13),
                    FontWeight = FontWeights.Bold,
                    Foreground = UiHelpers.Brush(p.Fg),
                    HorizontalAlignment = HorizontalAlignment.Right
                });
                if (item.TaxCents > 0)
                    amtCol.Children.Add(new TextBlock
                    {
                        Text = $"税 ¥{item.TaxCents / 100m:N2}",
                        FontFamily = FontCatalog.MonospaceFont,
                        FontSize = S(10.5),
                        Foreground = UiHelpers.Brush(p.Muted),
                        HorizontalAlignment = HorizontalAlignment.Right
                    });
                Grid.SetColumn(amtCol, 3);
                row.Children.Add(amtCol);

                itemsStack.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(12, 8, 12, 8),
                    Background = UiHelpers.Brush(p.Feed),
                    Child = row
                });
            }
            _detailRoot.Children.Add(UiHelpers.Card(itemsStack, p, new Thickness(18, 14, 18, 14), 14));
        }

        // === 4. 附件与发票凭证（点击即下载并系统打开预览）===
        var allFileEntries = new List<(string Label, string FileId)>();
        if (full?.Files != null)
        {
            for (var i = 0; i < full.Files.Count; i++)
                allFileEntries.Add(($"凭证附件 {i + 1}", full.Files[i]));
        }
        if (!string.IsNullOrWhiteSpace(full?.Payment?.Receipt))
            allFileEntries.Add(("财务付款回单", full!.Payment!.Receipt!));

        if (allFileEntries.Count > 0)
        {
            var attStack = new StackPanel { Spacing = 8 };
            attStack.Children.Add(new TextBlock { Text = $"凭证与附件（{allFileEntries.Count}）", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            var wrap = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var (lbl, fid) in allFileEntries)
            {
                var capId = fid;
                var capLbl = lbl;
                wrap.Children.Add(UiHelpers.QuietButton($"📎 {capLbl} · 打开查看", p, S(12), false, () => _ = OpenAttachmentFileAsync(capId, capLbl)));
            }
            attStack.Children.Add(new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = wrap
            });
            _detailRoot.Children.Add(UiHelpers.Card(attStack, p, new Thickness(18, 14, 18, 14), 14));
        }

        // === 5. 飞书风格可视化审批流程 & 操作时间轴 ===
        _detailRoot.Children.Add(BuildWorkflowAndTimelineCard(full, b, p));

        // === 6. 场景化操作栏（审批决策 / 核减金额 / 退回快捷理由 / 拒绝 / 撤回 / 重提 / 登记打款 / 作废）===
        var actionCard = BuildActionDockCard(full, b, rawState, p);
        if (actionCard != null)
            _detailRoot.Children.Add(actionCard);
    }

    private Border BuildWorkflowAndTimelineCard(OaFinanceDocumentDto? full, ApprovalBill fallback, ThemePalette p)
    {
        var stack = new StackPanel { Spacing = 12 };
        stack.Children.Add(new TextBlock
        {
            Text = "审批流程与流转记录",
            FontSize = S(14.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });

        // A. 流程节点进度链（飞书审批纵向/横向节点条）
        if (full?.ApprovalSteps is { Count: > 0 })
        {
            var stepChain = new StackPanel { Spacing = 8 };
            for (var i = 0; i < full.ApprovalSteps.Count; i++)
            {
                var step = full.ApprovalSteps[i];
                var isCurrent = full.State == "waiting" && i == full.Current;
                var isDone = i < full.Current || full.State is "approved" or "paid" || string.Equals(step.Status, "approved", StringComparison.OrdinalIgnoreCase);

                var dotColor = isDone ? p.Good : (isCurrent ? p.Accent : p.Muted);
                var statusLabel = isDone ? "已通过" : (isCurrent ? "审批中" : "待流转");
                var modeLabel = string.Equals(step.Mode, "OR", StringComparison.OrdinalIgnoreCase) ? "或签" : "会签";
                var approverNames = step.Approvers is { Count: > 0 }
                    ? string.Join("、", step.Approvers.Select(a => a.Name))
                    : (step.ApproverIds is { Count: > 0 } ? $"审批人 #{string.Join(", #", step.ApproverIds)}" : "指定审批人");

                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var dot = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Background = UiHelpers.Brush(dotColor),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = isDone ? "✓" : (i + 1).ToString(),
                        FontSize = S(11),
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                row.Children.Add(dot);

                var center = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                center.Children.Add(new TextBlock
                {
                    Text = $"{(string.IsNullOrWhiteSpace(step.Name) ? $"第 {i + 1} 级审批" : step.Name)}（{modeLabel}）",
                    FontSize = S(13),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg)
                });
                center.Children.Add(new TextBlock
                {
                    Text = approverNames,
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(p.Sub)
                });
                Grid.SetColumn(center, 1);
                row.Children.Add(center);

                var badge = UiHelpers.StatusPill(statusLabel, p, S(10.5));
                badge.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(badge, 2);
                row.Children.Add(badge);

                stepChain.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 9, 12, 9),
                    Background = isCurrent ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Feed),
                    BorderBrush = isCurrent ? UiHelpers.Brush(p.Accent, 90) : UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = row
                });
            }
            stack.Children.Add(stepChain);
        }
        else if (full?.RouteNodes is { Count: > 0 })
        {
            var routeChain = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            for (var i = 0; i < full.RouteNodes.Count; i++)
            {
                var rn = full.RouteNodes[i];
                if (i > 0)
                    routeChain.Children.Add(new TextBlock { Text = "→", FontSize = S(14), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
                var done = i < full.Current || full.State is "approved" or "paid";
                var cur = full.State == "waiting" && i == full.Current;
                routeChain.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 6, 10, 6),
                    Background = cur ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Feed),
                    BorderBrush = done ? UiHelpers.Brush(p.Good) : (cur ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.Line)),
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock
                    {
                        Text = $"{(done ? "✓ " : "")}{rn}",
                        FontSize = S(12),
                        FontWeight = cur ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = UiHelpers.Brush(p.Fg)
                    }
                });
            }
            stack.Children.Add(routeChain);
        }

        // B. 完整时间轴操作日志（history）
        if (full?.History is { Count: > 0 })
        {
            stack.Children.Add(UiHelpers.HairlineHorizontal(p));
            var timeline = new StackPanel { Spacing = 10 };
            foreach (var h in full.History)
            {
                var itemGrid = new Grid { ColumnSpacing = 10 };
                itemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                itemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var actionColor = h.Action.ToLowerInvariant() switch
                {
                    "approve" or "payment" => p.Good,
                    "return" or "withdraw" => p.Gold,
                    "reject" or "void" => p.Bad,
                    _ => p.Accent
                };
                itemGrid.Children.Add(new Border
                {
                    Width = 9,
                    Height = 9,
                    CornerRadius = new CornerRadius(4.5),
                    Background = UiHelpers.Brush(actionColor),
                    Margin = new Thickness(4, 6, 0, 0),
                    VerticalAlignment = VerticalAlignment.Top
                });

                var content = new StackPanel { Spacing = 2 };
                var topLine = new Grid();
                var actor = string.IsNullOrWhiteSpace(h.OperatorName)
                    ? (h.OperatorId.HasValue ? $"账号 #{h.OperatorId}" : "系统")
                    : (string.IsNullOrWhiteSpace(h.OperatorDepartment) ? h.OperatorName! : $"{h.OperatorName} · {h.OperatorDepartment}");
                topLine.Children.Add(new TextBlock
                {
                    Text = $"{h.ActionLabel}{(string.IsNullOrWhiteSpace(h.NodeName) ? "" : $" · {h.NodeName}")}  —  {actor}",
                    FontSize = S(12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg)
                });
                topLine.Children.Add(new TextBlock
                {
                    Text = h.DisplayTime,
                    FontSize = S(11),
                    Foreground = UiHelpers.Brush(p.Muted),
                    HorizontalAlignment = HorizontalAlignment.Right
                });
                content.Children.Add(topLine);

                var noteText = !string.IsNullOrWhiteSpace(h.Comment) ? h.Comment
                    : (!string.IsNullOrWhiteSpace(h.Reason) ? h.Reason : null);
                if (h.ApprovedAmountCents.HasValue)
                    noteText = $"实批金额 ¥{h.ApprovedAmountCents.Value / 100m:N2}" +
                               (string.IsNullOrWhiteSpace(h.AdjustmentReason) ? "" : $"（{h.AdjustmentReason}）") +
                               (string.IsNullOrWhiteSpace(noteText) ? "" : $" · {noteText}");
                if (!string.IsNullOrWhiteSpace(h.CategoryChangeSummary) && (noteText == null || !noteText.Contains(h.CategoryChangeSummary, StringComparison.Ordinal)))
                    noteText = string.IsNullOrWhiteSpace(noteText) ? h.CategoryChangeSummary : $"{h.CategoryChangeSummary} · {noteText}";

                if (!string.IsNullOrWhiteSpace(noteText))
                {
                    content.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 6, 10, 6),
                        Margin = new Thickness(0, 3, 0, 0),
                        Background = UiHelpers.Brush(p.Feed),
                        Child = new TextBlock
                        {
                            Text = noteText,
                            FontSize = S(12),
                            Foreground = UiHelpers.Brush(p.Sub),
                            TextWrapping = TextWrapping.Wrap
                        }
                    });
                }

                Grid.SetColumn(content, 1);
                itemGrid.Children.Add(content);
                timeline.Children.Add(itemGrid);
            }
            stack.Children.Add(timeline);
        }
        else if (full == null)
        {
            stack.Children.Add(new TextBlock { Text = "正在加载审批节点与操作轨迹...", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) });
        }
        else
        {
            stack.Children.Add(new TextBlock { Text = "暂无操作轨迹记录。", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) });
        }

        return UiHelpers.Card(stack, p, new Thickness(18, 14, 18, 14), 14);
    }

    private Border? BuildActionDockCard(OaFinanceDocumentDto? full, ApprovalBill bill, string rawState, ThemePalette p)
    {
        var myId = _store.CurrentUserId;
        var isApplicant = full?.ApplicantId != null && myId > 0 && full.ApplicantId == myId;
        var isPendingMe = rawState == "waiting" &&
            (_store.FinanceQueue == "todo" ||
             (full?.PendingApproverIds != null && myId > 0 && full.PendingApproverIds.Contains(myId)));
        var canWithdraw = isApplicant && rawState == "waiting" && (full?.Current ?? bill.DocumentCurrent) == 0;
        var canResubmit = isApplicant && rawState is "returned" or "withdrawn";
        var canPayOrVoid = rawState == "approved";

        if (!isPendingMe && !canWithdraw && !canResubmit && !canPayOrVoid)
            return null;

        var actPanel = new StackPanel { Spacing = 10 };

        if (_inlineActionMode is "return" or "reject" or "void")
        {
            var isReturn = _inlineActionMode == "return";
            var isReject = _inlineActionMode == "reject";
            var title = isReturn ? "退回修改理由（必填，申请人可修改重提）"
                : isReject ? "审批拒绝理由（必填，单据将终止）"
                : "财务作废原因（必填，作废后无法付款）";

            var box = new TextBox
            {
                Header = title,
                PlaceholderText = "请填写清晰具体的处理说明...",
                Text = _actionCommentDraft,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 64
            };
            box.TextChanged += (_, _) => _actionCommentDraft = box.Text;
            actPanel.Children.Add(box);

            if (isReturn)
            {
                var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var qReason in new[] { "请补充合规发票/凭证", "金额与明细表不一致", "收款账户信息有误", "请补充申请事由说明" })
                {
                    var cap = qReason;
                    chips.Children.Add(UiHelpers.QuietButton(cap, p, S(11), false, () =>
                    {
                        _actionCommentDraft = cap;
                        box.Text = cap;
                    }));
                }
                actPanel.Children.Add(chips);
            }

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            btnRow.Children.Add(UiHelpers.QuietButton("取消", p, S(12), false, () => { ResetInlineAction(); BuildDetail(p); }));
            btnRow.Children.Add(UiHelpers.DangerButton(isReturn ? "确认退回" : (isReject ? "确认拒绝" : "确认作废"), p, S(12), async () =>
            {
                if (string.IsNullOrWhiteSpace(_actionCommentDraft))
                {
                    _store.ShowToast("请先填写处理理由", "warn");
                    return;
                }
                var reason = _actionCommentDraft.Trim();
                var mode = _inlineActionMode;
                ResetInlineAction();
                if (mode == "void")
                {
                    try
                    {
                        await _store.Api.Finance.VoidDocumentAsync(bill.Id, full?.Version ?? bill.DocumentVersion, reason);
                        _store.ShowToast("单据已作废", "warn");
                        await _store.RefreshLiveFinanceAsync();
                    }
                    catch (Exception ex) { _store.ShowToast(ex.Message, "warn"); }
                }
                else
                {
                    await _store.DecideBillExtendedAsync(bill.Id, mode, reason);
                }
                _ = HydrateSelectedDocumentAsync(_hydratedRevealed);
            }));
            actPanel.Children.Add(btnRow);
        }
        else if (_inlineActionMode == "adjust")
        {
            var curCents = full?.EffectiveAmountCents ?? bill.AmountCents;
            var (origL1, origL2, _) = full != null ? full.ResolveAccountingCategory() : ("管理费用", "办公费用", true);
            if (string.IsNullOrWhiteSpace(_adjustAmountDraft))
                _adjustAmountDraft = (curCents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(_adjustL1Draft) || string.IsNullOrWhiteSpace(_adjustL2Draft))
            {
                _adjustL1Draft = origL1;
                _adjustL2Draft = origL2;
            }

            actPanel.Children.Add(new TextBlock
            {
                Text = $"调整费用分类或实批金额（原申请 ¥{curCents / 100m:N2} · {origL1} · {origL2}）",
                FontSize = S(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextWrapping = TextWrapping.Wrap
            });

            var changeCategory = new CheckBox { Content = "改判整单费用分类" };
            actPanel.Children.Add(changeCategory);
            // 第 1 行：调整费用分类
            var catGrid = new Grid { ColumnSpacing = 10 };
            catGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            catGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            var adjL1Combo = new ComboBox { Header = "费用大类", HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var l1 in FinanceTaxonomy.Level1Names) adjL1Combo.Items.Add(l1);
            adjL1Combo.SelectedItem = FinanceTaxonomy.Level1Names.Contains(_adjustL1Draft) ? _adjustL1Draft : FinanceTaxonomy.Level1Names[0];
            catGrid.Children.Add(adjL1Combo);
            var adjL2Combo = new ComboBox { Header = "具体分类", HorizontalAlignment = HorizontalAlignment.Stretch };
            void FillAdjL2(string selL1, string? prefL2)
            {
                adjL2Combo.Items.Clear();
                var items = FinanceTaxonomy.GetLevel2ByLevel1(selL1);
                foreach (var it in items) adjL2Combo.Items.Add(it);
                var pick = prefL2 != null && items.Contains(prefL2) ? prefL2 : items[0];
                adjL2Combo.SelectedItem = pick;
                _adjustL1Draft = selL1;
                _adjustL2Draft = pick;
            }
            FillAdjL2(adjL1Combo.SelectedItem?.ToString() ?? "管理费用", _adjustL2Draft);
            adjL1Combo.SelectionChanged += (_, _) => { if (adjL1Combo.SelectedItem is string s) FillAdjL2(s, null); };
            adjL2Combo.SelectionChanged += (_, _) =>
            {
                if (adjL2Combo.SelectedItem is string s)
                {
                    _adjustL2Draft = s;
                    if (FinanceTaxonomy.ResolveLevel1(s) is { } locked) _adjustL1Draft = locked;
                }
            };
            Grid.SetColumn(adjL2Combo, 1);
            catGrid.Children.Add(adjL2Combo);
            catGrid.Visibility = Visibility.Collapsed;
            changeCategory.Checked += (_, _) => catGrid.Visibility = Visibility.Visible;
            changeCategory.Unchecked += (_, _) => catGrid.Visibility = Visibility.Collapsed;
            actPanel.Children.Add(catGrid);

            // 第 2 行：核准实批金额 + 核定说明
            var adjGrid = new Grid { ColumnSpacing = 10 };
            adjGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            adjGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var amtBox = new TextBox { Header = "实批金额（元）", Text = _adjustAmountDraft, FontFamily = FontCatalog.MonospaceFont };
            amtBox.TextChanged += (_, _) => _adjustAmountDraft = amtBox.Text;
            adjGrid.Children.Add(amtBox);

            var rsnBox = new TextBox { Header = "调整说明（改金额时必填）", PlaceholderText = "如：调整至仓储耗材分类，或扣除不合规票据", Text = _adjustReasonDraft };
            rsnBox.TextChanged += (_, _) => _adjustReasonDraft = rsnBox.Text;
            Grid.SetColumn(rsnBox, 1);
            adjGrid.Children.Add(rsnBox);
            actPanel.Children.Add(adjGrid);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            btnRow.Children.Add(UiHelpers.QuietButton("取消", p, S(12), false, () => { ResetInlineAction(); BuildDetail(p); }));
            btnRow.Children.Add(UiHelpers.PrimaryButton("确认并通过", p, S(12), async () =>
            {
                var approvedCents = ApprovalComposeModal.ParseYuanToCents(_adjustAmountDraft);
                if (approvedCents <= 0)
                {
                    _store.ShowToast("请填写有效的核准金额", "warn");
                    return;
                }
                var amountChanged = approvedCents != curCents;
                if (amountChanged && string.IsNullOrWhiteSpace(_adjustReasonDraft))
                {
                    _store.ShowToast("修改金额时请填写核减说明", "warn");
                    return;
                }
                var catChanged = changeCategory.IsChecked == true;
                var rsn = _adjustReasonDraft.Trim();
                var l1Final = _adjustL1Draft;
                var l2Final = _adjustL2Draft;
                var commentParts = new List<string>();
                if (amountChanged) commentParts.Add($"核准金额 ¥{approvedCents / 100m:N2}");
                if (catChanged) commentParts.Add($"核定财务科目：{FinanceTaxonomy.FormatCategoryPath(l1Final, l2Final)}");
                if (!string.IsNullOrWhiteSpace(rsn)) commentParts.Add(rsn);
                var finalComment = commentParts.Count > 0 ? string.Join("；", commentParts) : "审批通过";
                ResetInlineAction();
                await _store.DecideBillExtendedAsync(
                    bill.Id,
                    "approve",
                    finalComment,
                    approvedAmountCents: amountChanged ? approvedCents : null,
                    adjustmentReason: amountChanged ? rsn : null,
                    l1Category: catChanged ? l1Final : null,
                    l2Category: catChanged ? l2Final : null);
                _ = HydrateSelectedDocumentAsync(_hydratedRevealed);
            }));
            actPanel.Children.Add(btnRow);
        }
        else
        {
            var bar = new Grid { ColumnSpacing = 10 };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hintText = isPendingMe ? "快捷键：A 直接通过 · R 退回修改"
                : canResubmit ? "单据已退回/撤回，可原样修改后重新发起审批"
                : canPayOrVoid ? "审批已全部通过，待财务登记实付回单"
                : "首节点尚未审批，申请人可撤回修改";
            bar.Children.Add(new TextBlock
            {
                Text = hintText,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });

            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (canWithdraw)
            {
                btns.Children.Add(UiHelpers.QuietButton("撤回申请", p, S(12), false, async () =>
                {
                    try
                    {
                        await _store.Api.Finance.WithdrawDocumentAsync(bill.Id, full?.Version ?? bill.DocumentVersion);
                        _store.ShowToast("申请已撤回，可修改并重新提交", "checkmark");
                        await _store.RefreshLiveFinanceAsync();
                        _ = HydrateSelectedDocumentAsync(false);
                    }
                    catch (Exception ex) { _store.ShowToast(ex.Message, "warn"); }
                }));
            }
            if (canResubmit && full != null)
            {
                btns.Children.Add(UiHelpers.PrimaryButton("修改并重新提交", p, S(12.5), async () =>
                {
                    if (XamlRoot == null) return;
                    if (await ApprovalComposeModal.ShowAsync(XamlRoot, _store, resubmitFrom: full))
                        _ = HydrateSelectedDocumentAsync(false);
                }));
            }
            if (canPayOrVoid && full != null)
            {
                btns.Children.Add(UiHelpers.DangerButton("作废单据", p, S(12), () => { _inlineActionMode = "void"; BuildDetail(p); }));
                btns.Children.Add(UiHelpers.PrimaryButton("财务登记实付", p, S(12.5), async () =>
                {
                    if (XamlRoot == null) return;
                    if (await ApprovalTemplateEditorModal.ShowPaymentModalAsync(XamlRoot, _store, full))
                        _ = HydrateSelectedDocumentAsync(false);
                }));
            }
            if (isPendingMe)
            {
                btns.Children.Add(UiHelpers.DangerButton("拒绝", p, S(12), () => { _inlineActionMode = "reject"; BuildDetail(p); }));
                btns.Children.Add(UiHelpers.QuietButton("退回修改 (R)", p, S(12), false, () => { _inlineActionMode = "return"; BuildDetail(p); }));
                btns.Children.Add(UiHelpers.QuietButton("调整金额/分类", p, S(12), false, () => { _inlineActionMode = "adjust"; BuildDetail(p); }));
                btns.Children.Add(UiHelpers.PrimaryButton("同意通过 (A)", p, S(12.5), async () =>
                {
                    await _store.DecideBillExtendedAsync(bill.Id, "approve", "审批通过");
                    _ = HydrateSelectedDocumentAsync(_hydratedRevealed);
                }));
            }

            Grid.SetColumn(btns, 1);
            bar.Children.Add(btns);
            actPanel.Children.Add(bar);
        }

        return UiHelpers.Card(actPanel, p, new Thickness(18, 14, 18, 14), 14);
    }

    private async Task OpenAttachmentFileAsync(string fileId, string label)
    {
        try
        {
            _store.ShowToast($"正在下载「{label}」...", "info");
            var file = await _store.Api.Finance.DownloadFileAsync(fileId, inline: true);
            var safeName = string.Join("_", file.FileName.Split(Path.GetInvalidFileNameChars()));
            if (!Path.HasExtension(safeName))
            {
                var ext = file.ContentType.ToLowerInvariant() switch
                {
                    "image/png" => ".png",
                    "image/jpeg" or "image/jpg" => ".jpg",
                    "image/webp" => ".webp",
                    "application/pdf" => ".pdf",
                    _ => ".bin"
                };
                safeName += ext;
            }
            var dir = Path.Combine(Path.GetTempPath(), "YongboOA", "FinanceAttachments");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{fileId[..Math.Min(8, fileId.Length)]}_{safeName}");
            await File.WriteAllBytesAsync(path, file.Bytes);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _store.ShowToast($"打开附件失败：{ex.Message}", "warn");
        }
    }

    // =========================================================================
    // 视图 3：审批管理（飞书 / 企微风格审批模板 & 流程设计中心）
    // =========================================================================

    private ScrollViewer BuildTemplateManagerView(ThemePalette p)
    {
        var root = new StackPanel { Spacing = 18, Padding = new Thickness(24, 20, 24, 32), HorizontalAlignment = HorizontalAlignment.Stretch };

        // 顶部管理操作条 + 指标卡
        var head = new Grid();
        var titleCol = new StackPanel { Spacing = 3 };
        titleCol.Children.Add(new TextBlock { Text = "审批模板管理", FontSize = S(19), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        var levelText = string.Equals(_store.FinanceTemplateLevel, "publish", StringComparison.OrdinalIgnoreCase)
            ? "管理员权限 · 可编辑并直接发布"
            : "编辑权限 · 保存草稿后由管理员发布";
        titleCol.Children.Add(new TextBlock { Text = levelText, FontSize = S(12), Foreground = UiHelpers.Brush(p.Sub) });
        head.Children.Add(titleCol);

        var newBtn = UiHelpers.PrimaryButton("+ 新建模板", p, S(12.5), async () =>
        {
            if (XamlRoot == null) return;
            await ApprovalTemplateEditorModal.ShowTemplateEditorAsync(XamlRoot, _store);
            RenderActiveBody(_store.Settings.CurrentPalette);
        });
        newBtn.HorizontalAlignment = HorizontalAlignment.Right;
        newBtn.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(newBtn);
        root.Children.Add(head);

        // KPI 统计条
        var allTpls = _store.FinanceTemplates;
        var pubCount = allTpls.Count(t => t.IsPublished);
        var draftCount = allTpls.Count - pubCount;
        var kpiGrid = new Grid { ColumnSpacing = 12 };
        for (var i = 0; i < 3; i++) kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void AddKpi(int col, string lbl, string val, RgbColor accent)
        {
            var sp = new StackPanel { Spacing = 3 };
            sp.Children.Add(new TextBlock { Text = lbl, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
            sp.Children.Add(new TextBlock { Text = val, FontSize = S(22), FontWeight = FontWeights.Bold, FontFamily = FontCatalog.MonospaceFont, Foreground = UiHelpers.Brush(accent) });
            var c = UiHelpers.Card(sp, p, new Thickness(16, 12, 16, 12), 12);
            Grid.SetColumn(c, col);
            kpiGrid.Children.Add(c);
        }
        AddKpi(0, "已发布", pubCount.ToString(), p.Good);
        AddKpi(1, "草稿", draftCount.ToString(), p.Gold);
        AddKpi(2, "当前队列单据", _store.Bills.Count.ToString(), p.Accent);
        root.Children.Add(kpiGrid);

        // 现有模板列表
        var listCardStack = new StackPanel { Spacing = 10 };
        listCardStack.Children.Add(new TextBlock { Text = "全部审批模板", FontSize = S(15), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });

        if (allTpls.Count == 0)
        {
            listCardStack.Children.Add(new TextBlock
            {
                Text = "暂无模板，可点击右上角新建或从下方常用模板启用",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(0, 4, 0, 4)
            });
        }
        else
        {
            foreach (var tpl in allTpls)
            {
                var cap = tpl;
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                row.Children.Add(new Border
                {
                    Width = 38,
                    Height = 38,
                    CornerRadius = new CornerRadius(10),
                    Background = UiHelpers.Brush(cap.IsReimbursement ? new RgbColor(37, 99, 235) : new RgbColor(217, 119, 6)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = UiHelpers.Icon(cap.IsReimbursement ? "receipt" : "money", S(17), new SolidColorBrush(Colors.White))
                });

                var meta = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
                var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                titleLine.Children.Add(new TextBlock { Text = cap.Name, FontSize = S(14), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
                titleLine.Children.Add(UiHelpers.StatusPill(cap.IsPublished ? "已发布" : "草稿", p, S(10.5)));
                titleLine.Children.Add(UiHelpers.AnchorPill(cap.NormalizedType, p, S(10.5)));
                var (tplL1, tplL2) = cap.ResolveDefaultCategory();
                titleLine.Children.Add(UiHelpers.TonePill($"{tplL1} · {tplL2}", p.Good, S(10.5)));
                meta.Children.Add(titleLine);

                var fieldCount = cap.GetEffectiveFieldDefinitions().Count;
                var nodeCount = cap.GetEffectiveApprovalNodes().Count;
                var chText = cap.Channels is { Count: > 0 } ? string.Join("/", cap.Channels.Select(OaFinanceDocumentDto.ChannelLabel)) : "通用";
                meta.Children.Add(new TextBlock
                {
                    Text = $"版本 v{Math.Max(1, cap.Version)} · {nodeCount} 级审批流程 · {fieldCount} 个自定义字段 · 支付方式：{chText}",
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(p.Muted)
                });
                Grid.SetColumn(meta, 1);
                row.Children.Add(meta);

                var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
                if (cap.IsPublished)
                    ops.Children.Add(UiHelpers.QuietButton("发起测试", p, S(11.5), false, () => _ = OpenQuickApplyAsync(cap)));
                ops.Children.Add(UiHelpers.PrimaryButton("编辑表单与流程", p, S(11.5), async () =>
                {
                    if (XamlRoot == null) return;
                    await ApprovalTemplateEditorModal.ShowTemplateEditorAsync(XamlRoot, _store, existing: cap);
                    RenderActiveBody(_store.Settings.CurrentPalette);
                }));
                Grid.SetColumn(ops, 2);
                row.Children.Add(ops);

                listCardStack.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(11),
                    Padding = new Thickness(14, 11, 14, 11),
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = row
                });
            }
        }
        root.Children.Add(UiHelpers.Card(listCardStack, p, new Thickness(18, 16, 18, 16), 14));

        // 常用业务模板
        var presetCard = new StackPanel { Spacing = 10 };
        presetCard.Children.Add(new TextBlock { Text = "常用业务模板", FontSize = S(15), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        presetCard.Children.Add(new TextBlock { Text = "已预置常用字段、默认费用分类与凭证提示，配置审批人即可发布", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) });
        presetCard.Children.Add(BuildPresetsGrid(p, ctaLabel: "使用"));
        root.Children.Add(UiHelpers.Card(presetCard, p, new Thickness(18, 16, 18, 16), 14));

        return new ScrollViewer
        {
            Content = root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }

    // =========================================================================
    // 视图 4：权限与财务授权（/oa-api/finance/grants + actions + delegates）
    // =========================================================================

    private async Task LoadGrantsAsync()
    {
        if (!_store.IsLiveConnected) return;
        _grantsLoading = true;
        try
        {
            var resp = await _store.Api.Finance.ListGrantsAsync(page: 1, pageSize: 50, q: string.IsNullOrWhiteSpace(_grantSearch) ? null : _grantSearch);
            UiDispatch.Run(_dq, "ApproveSplitView.LoadGrants", () =>
            {
                _grantUsers = resp.Items;
                _grantsLoading = false;
                if (_activeTab == CenterTab.Grants)
                    RenderActiveBody(_store.Settings.CurrentPalette);
            });
        }
        catch (Exception ex)
        {
            UiDispatch.Run(_dq, "ApproveSplitView.LoadGrantsErr", () =>
            {
                _grantsLoading = false;
                _store.ShowToast($"加载权限列表失败：{ex.Message}", "warn");
            });
        }
    }

    private ScrollViewer BuildGrantsManagerView(ThemePalette p)
    {
        var root = new StackPanel { Spacing = 16, Padding = new Thickness(24, 20, 24, 32), HorizontalAlignment = HorizontalAlignment.Stretch };

        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        var titles = new StackPanel { Spacing = 3 };
        titles.Children.Add(new TextBlock { Text = "权限授权", FontSize = S(19), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        titles.Children.Add(new TextBlock { Text = "配置成员的打款登记、报表查看及模板维护权限", FontSize = S(12), Foreground = UiHelpers.Brush(p.Sub) });
        head.Children.Add(titles);

        var searchBox = new TextBox { PlaceholderText = "搜索姓名 / 工号 / 部门，回车筛选...", Text = _grantSearch, VerticalAlignment = VerticalAlignment.Center };
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                _grantSearch = searchBox.Text.Trim();
                _ = LoadGrantsAsync();
            }
        };
        Grid.SetColumn(searchBox, 1);
        head.Children.Add(searchBox);
        root.Children.Add(head);

        var tableStack = new StackPanel { Spacing = 8 };
        if (_grantsLoading)
        {
            tableStack.Children.Add(new TextBlock { Text = "正在加载成员权限列表...", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), Padding = new Thickness(0, 16, 0, 16) });
        }
        else if (_grantUsers.Count == 0)
        {
            tableStack.Children.Add(new TextBlock { Text = "未找到匹配的成员记录。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), Padding = new Thickness(0, 16, 0, 16) });
        }
        else
        {
            foreach (var u in _grantUsers)
            {
                var user = u;
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock
                {
                    Text = $"{user.Name}{(string.IsNullOrWhiteSpace(user.EmployeeNoText) ? "" : $"（{user.EmployeeNoText}）")}",
                    FontSize = S(13.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg)
                });
                info.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(user.Department) ? "公司成员" : user.Department!,
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(p.Muted)
                });
                row.Children.Add(info);

                // 财务执行权限（付款 / 报表）
                var actBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                actBtns.Children.Add(UiHelpers.QuietButton(user.Pay ? "✓ 付款登记" : "付款登记", p, S(11.5), user.Pay, async () =>
                {
                    try
                    {
                        await _store.Api.Finance.SaveFinanceActionGrantAsync(user.Id, !user.Pay, user.Report);
                        user.Pay = !user.Pay;
                        _store.ShowToast($"已更新「{user.Name}」的付款登记权限", "checkmark");
                        RenderActiveBody(_store.Settings.CurrentPalette);
                    }
                    catch (Exception ex) { _store.ShowToast(ex.Message, "warn"); }
                }));
                actBtns.Children.Add(UiHelpers.QuietButton(user.Report ? "✓ 费用报表" : "费用报表", p, S(11.5), user.Report, async () =>
                {
                    try
                    {
                        await _store.Api.Finance.SaveFinanceActionGrantAsync(user.Id, user.Pay, !user.Report);
                        user.Report = !user.Report;
                        _store.ShowToast($"已更新「{user.Name}」的费用报表权限", "checkmark");
                        RenderActiveBody(_store.Settings.CurrentPalette);
                    }
                    catch (Exception ex) { _store.ShowToast(ex.Message, "warn"); }
                }));
                Grid.SetColumn(actBtns, 1);
                row.Children.Add(actBtns);

                // 模板维护委托级别（none / edit / publish）
                var delBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                foreach (var (lv, lbl) in new[] { ("none", "无模板权"), ("edit", "可编辑"), ("publish", "可发布") })
                {
                    var capLv = lv;
                    var on = string.Equals(user.Level, capLv, StringComparison.OrdinalIgnoreCase);
                    delBtns.Children.Add(UiHelpers.QuietButton(lbl, p, S(11), on, async () =>
                    {
                        if (on) return;
                        try
                        {
                            await _store.Api.Finance.SaveTemplateDelegateAsync(user.Id, capLv);
                            user.Level = capLv;
                            _store.ShowToast($"已将「{user.Name}」的模板权限设为「{lbl}」", "checkmark");
                            RenderActiveBody(_store.Settings.CurrentPalette);
                        }
                        catch (Exception ex) { _store.ShowToast(ex.Message, "warn"); }
                    }));
                }
                Grid.SetColumn(delBtns, 2);
                row.Children.Add(delBtns);

                tableStack.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 10, 14, 10),
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = row
                });
            }
        }

        root.Children.Add(UiHelpers.Card(tableStack, p, new Thickness(18, 16, 18, 16), 14));
        return new ScrollViewer
        {
            Content = root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }

    // ════════════════════════════════════════════════════════════════════════
    //  费用汇总与 Excel 导出（GET /oa-api/finance/reports/summary + /export）
    // ════════════════════════════════════════════════════════════════════════
    private async Task ShowFinanceReportDialogAsync()
    {
        var p = _store.Settings.CurrentPalette;
        if (XamlRoot == null) return;

        var today = DateTime.Today;
        var fromDate = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
        var toDate = today.ToString("yyyy-MM-dd");
        var activeRange = "month";

        var dlgWidth = Math.Min(640.0, Math.Max(460.0, XamlRoot.Size.Width - 120));
        var bodyStack = new StackPanel { Spacing = 14, Width = dlgWidth };

        // 日期快捷切换 + 导出按钮
        var toolbar = new Grid { ColumnSpacing = 12 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var rangeStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var contentHost = new StackPanel { Spacing = 10 };
        Button? exportBtn = null;

        async Task LoadSummaryAsync()
        {
            contentHost.Children.Clear();
            contentHost.Children.Add(new TextBlock
            {
                Text = $"正在汇总 {fromDate} ~ {toDate} 费用数据...",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(0, 12, 0, 12)
            });

            try
            {
                var summaryEl = await _store.Api.Finance.GetReportSummaryAsync(fromDate, toDate);
                contentHost.Children.Clear();

                if (summaryEl == null || summaryEl.Value.ValueKind != JsonValueKind.Object)
                {
                    contentHost.Children.Add(new TextBlock { Text = $"{fromDate} ~ {toDate} 暂无费用汇总数据。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted) });
                    return;
                }

                var rootEl = summaryEl.Value;
                if (rootEl.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
                    rootEl = dataEl;

                // 顶部 KPI 概览
                long totalCents = TryReadLong(rootEl, "total_amount_cents", "total_cents");
                long paidCents = TryReadLong(rootEl, "paid_amount_cents", "paid_cents");
                long pendingCents = TryReadLong(rootEl, "pending_amount_cents", "unpaid_amount_cents", "unpaid_cents");
                long docCount = TryReadLong(rootEl, "document_count", "total_count", "count");

                var kpiGrid = new Grid { ColumnSpacing = 8 };
                for (int i = 0; i < 4; i++) kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                void AddKpi(int col, string title, string val, RgbColor tone)
                {
                    var sp = new StackPanel { Spacing = 3 };
                    sp.Children.Add(new TextBlock { Text = title, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
                    sp.Children.Add(new TextBlock { Text = val, FontFamily = FontCatalog.MonospaceFont, FontSize = S(14.5), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(tone) });
                    var card = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 9, 12, 9), Background = UiHelpers.Brush(p.Feed), BorderBrush = UiHelpers.Brush(p.Line), BorderThickness = new Thickness(1), Child = sp };
                    Grid.SetColumn(card, col);
                    kpiGrid.Children.Add(card);
                }
                AddKpi(0, "汇总金额", $"¥{totalCents / 100m:N2}", p.Fg);
                AddKpi(1, "已付款", $"¥{paidCents / 100m:N2}", p.Good);
                AddKpi(2, "待付款", $"¥{pendingCents / 100m:N2}", p.Gold);
                AddKpi(3, "单据笔数", $"{docCount} 笔", p.AccentFg);
                contentHost.Children.Add(kpiGrid);

                // 按大类/二级明细列表
                JsonElement listEl = default;
                foreach (var prop in new[] { "by_category", "categories", "groups", "items", "rows", "breakdown" })
                {
                    if (rootEl.TryGetProperty(prop, out var candidate) && candidate.ValueKind == JsonValueKind.Array)
                    {
                        listEl = candidate;
                        break;
                    }
                }

                if (listEl.ValueKind == JsonValueKind.Array && listEl.GetArrayLength() > 0)
                {
                    var rowsStack = new StackPanel { Spacing = 5 };
                    foreach (var item in listEl.EnumerateArray())
                    {
                        var l1 = TryReadStr(item, "l1_category", "l1", "category", "name") ?? "未分类";
                        var l2 = TryReadStr(item, "l2_category", "l2", "sub_category");
                        var amt = TryReadLong(item, "amount_cents", "total_amount_cents", "total_cents");
                        var cnt = TryReadLong(item, "count", "document_count");
                        var rowGrid = new Grid { ColumnSpacing = 8 };
                        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        rowGrid.Children.Add(new TextBlock
                        {
                            Text = string.IsNullOrWhiteSpace(l2) ? l1 : $"{l1} / {l2}",
                            FontSize = S(12.5),
                            Foreground = UiHelpers.Brush(p.Fg),
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        var rightText = new TextBlock
                        {
                            Text = $"{cnt} 笔 · ¥{amt / 100m:N2}",
                            FontFamily = FontCatalog.MonospaceFont,
                            FontSize = S(12),
                            FontWeight = FontWeights.SemiBold,
                            Foreground = UiHelpers.Brush(p.AccentFg),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        Grid.SetColumn(rightText, 1);
                        rowGrid.Children.Add(rightText);
                        rowsStack.Children.Add(new Border
                        {
                            CornerRadius = new CornerRadius(8),
                            Padding = new Thickness(12, 8, 12, 8),
                            Background = UiHelpers.Brush(p.Feed),
                            BorderBrush = UiHelpers.Brush(p.Line),
                            BorderThickness = new Thickness(1),
                            Child = rowGrid
                        });
                    }
                    contentHost.Children.Add(new ScrollViewer { MaxHeight = 280, Content = rowsStack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
                }
                else
                {
                    contentHost.Children.Add(new TextBlock
                    {
                        Text = $"{fromDate} ~ {toDate} 暂无费用分类明细。",
                        FontSize = S(12),
                        Foreground = UiHelpers.Brush(p.Muted),
                        Margin = new Thickness(2, 8, 2, 8)
                    });
                }
            }
            catch (YongboApiException apiEx) when (apiEx.IsForbidden)
            {
                contentHost.Children.Clear();
                var alertStack = new StackPanel { Spacing = 10 };
                alertStack.Children.Add(new TextBlock
                {
                    Text = "当前账号尚未开启「费用报表」权限（管理员账号也需要先勾选授权才能查看汇总与导出）。",
                    FontSize = S(12.5),
                    Foreground = UiHelpers.Brush(p.Fg),
                    TextWrapping = TextWrapping.Wrap
                });
                if (CanManageTemplates && _store.CurrentUserId > 0)
                {
                    var enableRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    Button? enableBtn = null;
                    enableBtn = UiHelpers.PrimaryButton("立即为当前账号开启权限", p, S(12), async () =>
                    {
                        if (enableBtn != null) enableBtn.IsEnabled = false;
                        try
                        {
                            var myId = _store.CurrentUserId;
                            var curPay = false;
                            try
                            {
                                var grants = await _store.Api.Finance.ListGrantsAsync(page: 1, pageSize: 50);
                                var me = grants.Items.FirstOrDefault(u => u.Id == myId);
                                if (me != null) curPay = me.Pay;
                            }
                            catch { }
                            await _store.Api.Finance.SaveFinanceActionGrantAsync(myId, curPay, report: true);
                            _store.ShowToast("已开启「费用报表」权限", "checkmark");
                            await LoadSummaryAsync();
                        }
                        catch (Exception ex)
                        {
                            _store.ShowToast($"开启失败：{ex.Message}", "warn");
                            if (enableBtn != null) enableBtn.IsEnabled = true;
                        }
                    });
                    enableRow.Children.Add(enableBtn);
                    alertStack.Children.Add(enableRow);
                }
                contentHost.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 12, 14, 12),
                    Background = UiHelpers.Brush(p.Gold, 18),
                    BorderBrush = UiHelpers.Brush(p.Gold, 80),
                    BorderThickness = new Thickness(1),
                    Child = alertStack
                });
            }
            catch (Exception ex)
            {
                contentHost.Children.Clear();
                contentHost.Children.Add(new TextBlock
                {
                    Text = $"加载费用汇总失败：{ex.Message}",
                    FontSize = S(12.5),
                    Foreground = UiHelpers.Brush(p.Bad),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        void RenderRangeButtons()
        {
            rangeStrip.Children.Clear();
            foreach (var (key, label, start) in new[]
            {
                ("month", "本月", new DateTime(today.Year, today.Month, 1)),
                ("quarter", "近 3 个月", today.AddMonths(-3)),
                ("year", "本年度", new DateTime(today.Year, 1, 1))
            })
            {
                var capKey = key;
                var capStart = start;
                rangeStrip.Children.Add(UiHelpers.QuietButton(label, p, S(11.5), activeRange == capKey, () =>
                {
                    activeRange = capKey;
                    fromDate = capStart.ToString("yyyy-MM-dd");
                    toDate = today.ToString("yyyy-MM-dd");
                    RenderRangeButtons();
                    _ = LoadSummaryAsync();
                }));
            }
        }

        RenderRangeButtons();
        toolbar.Children.Add(rangeStrip);

        exportBtn = UiHelpers.PrimaryButton("导出 Excel", p, S(12), async () =>
        {
            if (exportBtn != null) exportBtn.IsEnabled = false;
            try
            {
                var file = await _store.Api.Finance.ExportReportXlsxAsync(fromDate, toDate);
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YongboOA_Reports");
                Directory.CreateDirectory(dir);
                var fileName = string.IsNullOrWhiteSpace(file.FileName) ? $"费用汇总_{fromDate}_{toDate}.xlsx" : file.FileName;
                var filePath = Path.Combine(dir, fileName);
                await File.WriteAllBytesAsync(filePath, file.Bytes);
                _store.ShowToast($"已导出至 {filePath}", "checkmark");
                try { Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true }); } catch { }
            }
            catch (YongboApiException apiEx) when (apiEx.IsForbidden)
            {
                _store.ShowToast("请先开启「费用报表」权限", "warn");
            }
            catch (Exception ex)
            {
                _store.ShowToast($"导出失败：{ex.Message}", "warn");
            }
            finally
            {
                if (exportBtn != null) exportBtn.IsEnabled = true;
            }
        });
        Grid.SetColumn(exportBtn, 1);
        toolbar.Children.Add(exportBtn);

        bodyStack.Children.Add(toolbar);
        bodyStack.Children.Add(contentHost);

        _ = LoadSummaryAsync();

        var dlg = new ContentDialog
        {
            Title = "费用汇总与导出",
            Content = bodyStack,
            CloseButtonText = "关闭",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };
        dlg.Resources["ContentDialogMaxWidth"] = dlgWidth + 64.0;
        await UiHelpers.ShowDialogSafeAsync(dlg);
    }

    private static long TryReadLong(JsonElement obj, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (obj.TryGetProperty(k, out var el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var n)) return n;
                if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var ns)) return ns;
            }
        }
        return 0;
    }

    private static string? TryReadStr(JsonElement obj, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (obj.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.String)
                return el.GetString();
        }
        return null;
    }
}
