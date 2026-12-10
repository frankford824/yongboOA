using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 统一「计件结算」工作台（OaModule.Settle）：
/// 7 大业务子工作台（我的收入 / 月度结算 / 出错与扣款 / 补录台账 / 计件统计 / 计价与重算 / 定级与审计），
/// 彻底剥离原混装的 SKU 成本维护，严格遵守 settlement_visible 隐藏态规则与超管高危二次确认。
/// </summary>
public sealed class SettlementWorkbenchView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly nint _hwnd;
    private readonly ScrollViewer _scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public SettlementWorkbenchView(WorkspaceStore store, nint hwnd)
    {
        _store = store;
        _hwnd = hwnd;
        Children.Add(_scroller);
        Rebuild();
    }

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        var root = new StackPanel { Spacing = 15, Padding = new Thickness(26, 20, 26, 36) };

        // 1. 顶部标题与业务月份选择器
        var hero = new Grid { ColumnSpacing = 12 };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 4 };
        left.Children.Add(new TextBlock { Text = "计件结算中心", FontSize = S(22), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        left.Children.Add(new TextBlock
        {
            Text = "覆盖个人收入、月度批次确认、质检出错纠错导入、历史补录、多维计件统计、5 类计价规则与人员定级审计。",
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        hero.Children.Add(left);

        var rightBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };
        var (monthPickerEl, _) = UiHelpers.CreateMonthPicker(
            _store.SettleBusinessMonth,
            p,
            S(12),
            showStepArrows: true,
            onChanged: ym => _store.SetSettleBusinessMonth(ym));
        rightBar.Children.Add(monthPickerEl);
        rightBar.Children.Add(UiHelpers.QuietButton("刷新", p, S(12), false, () => _ = _store.RefreshUnifiedSettlementAsync(force: true)));
        if (_store.HasAppAccess(AppGrantCodes.CustomDelivery))
            rightBar.Children.Add(UiHelpers.QuietButton("前往定制交稿台", p, S(12), false, () => _store.OpenDeliveryModule()));
        Grid.SetColumn(rightBar, 1);
        hero.Children.Add(rightBar);
        root.Children.Add(hero);

        // 2. 7 大子 Tab（按角色能力动态显隐）
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var tabs = new List<(string Key, string Label)> { ("my", "我的收入") };
        if (_store.IsSettlementAdmin)
        {
            tabs.Add(("monthly", "月度结算"));
            tabs.Add(("errors", "出错与扣款"));
            tabs.Add(("supplements", "补录台账"));
            tabs.Add(("stats", "计件统计"));
        }
        if (_store.IsPricingAdmin)
            tabs.Add(("pricing", "计价与重算"));
        if (_store.IsProfileAdmin || _store.IsWorkbenchAdmin)
            tabs.Add(("profiles", "定级与审计"));

        foreach (var (key, label) in tabs)
        {
            var cap = key;
            tabRow.Children.Add(UiHelpers.QuietButton(label, p, S(12.5), _store.SettleActiveTab == key, () => _store.SetSettleActiveTab(cap)));
        }
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = tabRow });

        var bannerCard = UiHelpers.ModuleBannerCard(_store.GetModuleBanner(OaModule.Settle), p, S(12), onRetry: () => _ = _store.RefreshUnifiedSettlementAsync(force: true));
        if (bannerCard != null) root.Children.Add(bannerCard);

        // 3. 当前子 Tab 视图
        switch (_store.SettleActiveTab)
        {
            case "my":
                BuildMyIncomeTab(root, p);
                break;
            case "monthly":
                BuildMonthlySettlementTab(root, p);
                break;
            case "errors":
                BuildErrorsAndDeductionsTab(root, p);
                break;
            case "supplements":
                BuildSupplementsTab(root, p);
                break;
            case "stats":
                BuildStatsReportTab(root, p);
                break;
            case "pricing":
                BuildPricingAndRepriceTab(root, p);
                break;
            case "profiles":
                BuildProfilesAndAuditTab(root, p);
                break;
        }

        _scroller.Content = root;
    }

    // =========================================================================
    // Tab 1: 我的收入（严格区分隐藏态 vs 正常可见态）
    // =========================================================================
    private void BuildMyIncomeTab(StackPanel root, ThemePalette p)
    {
        // 对齐服务端 2c9c2fd1：自助补录权限独立于收入金额可见性开关，即使隐藏收入也可正常发起自助补录
        if (_store.MySupplementMonths.Count > 0)
        {
            var suppBanner = new Grid { ColumnSpacing = 12 };
            suppBanner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            suppBanner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            suppBanner.Children.Add(new TextBlock
            {
                Text = $"管理员已为您开放历史月份自助补录：{string.Join("、", _store.MySupplementMonths)}",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            var suppBtn = UiHelpers.PrimaryButton("立即自助补录", p, S(12), () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowSelfSupplementDialogAsync(_store, XamlRoot);
            });
            Grid.SetColumn(suppBtn, 1);
            suppBanner.Children.Add(suppBtn);
            root.Children.Add(UiHelpers.Card(suppBanner, p));
        }

        if (_store.IsPersonalSettlementExplicitlyHidden)
        {
            var hiddenBox = new StackPanel { Spacing = 8, Padding = new Thickness(16, 22, 16, 22), HorizontalAlignment = HorizontalAlignment.Center };
            hiddenBox.Children.Add(UiHelpers.Icon("lock", S(24), UiHelpers.Brush(p.Muted)));
            hiddenBox.Children.Add(new TextBlock { Text = "个人计件金额已按企业策略隐藏", FontSize = S(15), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Center });
            hiddenBox.Children.Add(new TextBlock
            {
                Text = _store.MySettlementHiddenMessage ?? "当前账号的客户端结算页金额展示已关闭，如需核对请联系财务或结算管理员。",
                FontSize = S(12.5),
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            root.Children.Add(UiHelpers.Card(hiddenBox, p));
            return;
        }

        if (_store.SettlementMetrics.Length > 0)
            root.Children.Add(OperationsViews.BuildMetricsRow(_store.SettlementMetrics, p, S));

        var months = _store.MySettlementDetail?.Months ?? [];
        var table = new StackPanel();
        table.Children.Add(MakeTableHeader([("月份", 1.0, false), ("件数/页数", 1.0, true), ("计件毛额", 1.0, true), ("扣款", 0.9, true), ("补贴/补录/调整", 1.1, true), ("实发净额", 1.1, true), ("状态", 0.9, false)], p));

        if (months.Count == 0)
        {
            table.Children.Add(EmptyHint("暂无个人月度结算数据。", p));
        }
        else
        {
            for (var i = 0; i < months.Count; i++)
            {
                var m = months[i];
                var row = MakeRow([1.0, 1.0, 1.0, 0.9, 1.1, 1.1, 0.9]);
                row.Children.Add(Cell(m.BusinessMonth, p.Fg, bold: true, mono: true));
                AddCell(row, 1, $"{m.ItemCount} 件 / {m.PageCount} 页", p.Fg, mono: true, right: true);
                AddCell(row, 2, ApiValueHelpers.FormatYuan(m.GrossAmount), p.Sub, mono: true, right: true);
                var dedVal = m.QualityActualDeductionAmount ?? m.DeductionAmount;
                AddCell(row, 3, dedVal > 0 ? $"-{ApiValueHelpers.FormatYuan(dedVal)}" : "—", dedVal > 0 ? p.Bad : p.Muted, mono: true, right: true);
                var extra = m.WelfareAmount + m.SupplementAmount + m.AdjustmentAmount;
                AddCell(row, 4, extra != 0 ? ApiValueHelpers.FormatYuan(extra) : "—", p.Sub, mono: true, right: true);
                AddCell(row, 5, ApiValueHelpers.FormatYuan(m.ActualNetAmount ?? m.NetAmount), p.Fg, bold: true, mono: true, right: true);
                AddPill(row, 6, m.Confirmed ? "已确认" : WorkspaceStore.MapSettlementStatus(m.SettlementState), p);
                table.Children.Add(WrapRow(row, i < months.Count - 1, p));
            }
        }
        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
    }

    // =========================================================================
    // Tab 2: 月度结算（预览 + 批次生成/确认/取消/超管撤销/调整/导出工资单）
    // =========================================================================
    private void BuildMonthlySettlementTab(StackPanel root, ThemePalette p)
    {
        var toolRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toolRow.Children.Add(UiHelpers.PrimaryButton($"生成 {_store.SettleBusinessMonth} 结算批次", p, S(12), () =>
        {
            _ = _store.GenerateSettlementBatchWithDiagnosticsAsync();
        }));
        if (_store.SelectedBatchDetail?.Batch is { } selBatch)
        {
            toolRow.Children.Add(UiHelpers.QuietButton("导出选中批次工资单 (.xlsx)", p, S(12), false, () =>
            {
                _ = ExportPayrollRowsAsync(_store.SelectedBatchDetail.PayrollRows, selBatch.BatchNo);
            }));
        }
        else if (_store.CurrentMonthPreview?.PayrollRows is { Count: > 0 } prevRows)
        {
            toolRow.Children.Add(UiHelpers.QuietButton("导出当月预览工资单 (.xlsx)", p, S(12), false, () =>
            {
                _ = ExportPayrollRowsAsync(prevRows, $"{_store.SettleBusinessMonth}_预览");
            }));
        }
        root.Children.Add(toolRow);

        // 克制展示：仅在批次生成/确认未通过时显示紧凑轻提示条（默认最多列 4 人，超额折叠，可一键补全或关闭）
        if (_store.MonthlyBatchIssueNotice is { } notice)
        {
            var box = new StackPanel { Spacing = 6, Padding = new Thickness(12, 10, 12, 10) };

            var head = new Grid { ColumnSpacing = 8 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleLine = new StackPanel { Spacing = 2 };
            titleLine.Children.Add(new TextBlock
            {
                Text = notice.Title,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg)
            });
            titleLine.Children.Add(new TextBlock
            {
                Text = notice.Summary,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap
            });
            head.Children.Add(titleLine);

            var closeBtn = UiHelpers.GhostButton("收起提示", p, S(11), () => _store.DismissMonthlyBatchIssueNotice());
            Grid.SetColumn(closeBtn, 1);
            head.Children.Add(closeBtn);
            box.Children.Add(head);

            if (notice.Issues.Count > 0)
            {
                const int defaultLimit = 4;
                var showList = notice.Expanded ? notice.Issues : notice.Issues.Take(defaultLimit).ToList();
                var listWrap = new StackPanel { Spacing = 3, Margin = new Thickness(0, 2, 0, 0) };
                foreach (var iss in showList)
                {
                    var capIss = iss;
                    var line = new Grid { ColumnSpacing = 8 };
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    line.Children.Add(new TextBlock
                    {
                        Text = $"• {iss.DisplayName}：缺 {string.Join("、", iss.MissingFields)}",
                        FontSize = S(11.5),
                        Foreground = UiHelpers.Brush(p.Sub),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    });

                    if (_store.IsProfileAdmin)
                    {
                        var fixBtn = UiHelpers.GhostButton("补全资料", p, S(11), () =>
                        {
                            if (XamlRoot == null) return;
                            var targetProf = capIss.Profile ?? new AssetWorkbenchProfileDto
                            {
                                UserId = capIss.UserId,
                                RealName = capIss.DisplayName,
                                WorkerType = "fulltime",
                                JobGrade = "P1"
                            };
                            _ = SettlementWorkbenchDialogs.ShowEditProfileDialogAsync(_store, XamlRoot, targetProf);
                        });
                        Grid.SetColumn(fixBtn, 1);
                        line.Children.Add(fixBtn);
                    }
                    listWrap.Children.Add(line);
                }
                box.Children.Add(listWrap);

                if (notice.Issues.Count > defaultLimit)
                {
                    var moreCount = notice.Issues.Count - defaultLimit;
                    box.Children.Add(UiHelpers.GhostButton(
                        notice.Expanded ? "收起名单 ▴" : $"展开其余 {moreCount} 人（共 {notice.Issues.Count} 人待补全）▾",
                        p,
                        S(11),
                        () => _store.ToggleMonthlyBatchIssueExpanded()));
                }
            }

            root.Children.Add(new Border
            {
                Background = UiHelpers.Brush(p.Feed),
                BorderBrush = UiHelpers.Brush(p.LineStrong),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Child = box
            });
        }

        // 批次列表
        var batchTable = new StackPanel();
        batchTable.Children.Add(MakeTableHeader([("批次号 / 月份", 1.8, false), ("计件数", 0.7, true), ("毛额", 0.9, true), ("扣款", 0.8, true), ("净发总额", 1.0, true), ("状态", 0.8, false), ("操作", 2.0, false)], p));

        if (_store.SettlementBatchesFull.Count == 0)
        {
            batchTable.Children.Add(EmptyHint($"{_store.SettleBusinessMonth} 暂无已生成批次，可点击上方按钮立即生成。", p));
        }
        else
        {
            for (var i = 0; i < _store.SettlementBatchesFull.Count; i++)
            {
                var b = _store.SettlementBatchesFull[i];
                var cap = b;
                var row = MakeRow([1.8, 0.7, 0.9, 0.8, 1.0, 0.8, 2.0]);
                row.Children.Add(Cell($"{b.BatchNo} ({b.BusinessMonth})", p.Fg, bold: _store.SelectedBatchId == b.Id, mono: true));
                AddCell(row, 1, $"{b.ItemCount}", p.Fg, mono: true, right: true);
                AddCell(row, 2, ApiValueHelpers.FormatYuan(b.GrossAmount), p.Sub, mono: true, right: true);
                AddCell(row, 3, ApiValueHelpers.FormatYuan(b.DeductionAmount), b.DeductionAmount > 0 ? p.Bad : p.Muted, mono: true, right: true);
                AddCell(row, 4, ApiValueHelpers.FormatYuan(b.NetAmount), p.Fg, bold: true, mono: true, right: true);
                AddPill(row, 5, WorkspaceStore.MapSettlementStatus(b.Status), p);

                var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                ops.Children.Add(UiHelpers.QuietButton("明细", p, S(11), _store.SelectedBatchId == b.Id, () => _ = _store.SelectSettlementBatchAsync(cap.Id)));
                if (string.Equals(b.Status, "generated", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(b.Status, "draft", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(b.Status, "pending", StringComparison.OrdinalIgnoreCase))
                {
                    ops.Children.Add(UiHelpers.QuietButton("确认锁定", p, S(11), false, () =>
                    {
                        if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowConfirmBatchLockDialogAsync(_store, XamlRoot, cap);
                    }));
                    ops.Children.Add(UiHelpers.QuietButton("调整", p, S(11), false, () =>
                    {
                        if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateAdjustmentDialogAsync(_store, XamlRoot, cap.Id);
                    }));
                    ops.Children.Add(UiHelpers.QuietButton("取消", p, S(11), false, () =>
                    {
                        if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCancelBatchDialogAsync(_store, XamlRoot, cap);
                    }));
                }
                else if (string.Equals(b.Status, "confirmed", StringComparison.OrdinalIgnoreCase) && _store.IsSuperAdminUser)
                {
                    ops.Children.Add(UiHelpers.QuietButton("撤销确认", p, S(11), false, () =>
                    {
                        if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowReverseConfirmBatchDialogAsync(_store, XamlRoot, cap);
                    }));
                }
                Grid.SetColumn(ops, 6);
                row.Children.Add(ops);
                batchTable.Children.Add(WrapRow(row, i < _store.SettlementBatchesFull.Count - 1, p));
            }
        }
        root.Children.Add(UiHelpers.Card(batchTable, p, new Thickness(0)));

        // 工资单明细（优先展示选中批次，否则展示当月实时预览）
        var payrollRows = _store.SelectedBatchDetail?.PayrollRows ?? _store.CurrentMonthPreview?.PayrollRows ?? [];
        var payrollTitle = _store.SelectedBatchDetail?.Batch != null
            ? $"批次工资单明细：{_store.SelectedBatchDetail.Batch.BatchNo}"
            : $"{_store.SettleBusinessMonth} 实时结算预览工资单";
        root.Children.Add(new TextBlock { Text = payrollTitle, FontSize = S(14), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });

        var pTable = new StackPanel();
        pTable.Children.Add(MakeTableHeader([("人员 / 编号", 1.5, false), ("类型", 0.9, false), ("件/页", 0.8, true), ("毛额", 0.9, true), ("出错/实扣", 1.1, true), ("福利+调整", 0.9, true), ("实发净额", 1.0, true)], p));
        if (payrollRows.Count == 0)
        {
            pTable.Children.Add(EmptyHint("暂无工资单明细行。", p));
        }
        else
        {
            for (var i = 0; i < payrollRows.Count; i++)
            {
                var r = payrollRows[i];
                var row = MakeRow([1.5, 0.9, 0.8, 0.9, 1.1, 0.9, 1.0]);
                row.Children.Add(Cell($"{r.PayeeName ?? $"UID {r.PayeeUserId}"} ({r.PersonnelNo ?? ""})", p.Fg, bold: true));
                AddCell(row, 1, r.RowType == "supplement_piecework" ? "补录" : "常规", p.Sub);
                AddCell(row, 2, $"{r.ItemCount}/{r.PageCount}", p.Fg, mono: true, right: true);
                AddCell(row, 3, ApiValueHelpers.FormatYuan(r.PieceworkGross), p.Sub, mono: true, right: true);
                var actualDed = r.QualityActualDeductionAmount ?? r.DeductionAmount;
                AddCell(row, 4, $"{r.ErrorCount}次 / {ApiValueHelpers.FormatYuan(actualDed)}", actualDed > 0 ? p.Bad : p.Muted, mono: true, right: true);
                AddCell(row, 5, ApiValueHelpers.FormatYuan(r.WelfareAmount + r.AdjustmentAmount), p.Sub, mono: true, right: true);
                AddCell(row, 6, ApiValueHelpers.FormatYuan(r.ActualNetAmount ?? r.NetAmount), p.Fg, bold: true, mono: true, right: true);
                pTable.Children.Add(WrapRow(row, i < payrollRows.Count - 1, p));
            }
        }
        root.Children.Add(UiHelpers.Card(pTable, p, new Thickness(0)));
    }

    // =========================================================================
    // Tab 3: 出错与扣款（Excel 预检纠错导入 + 实际扣款人工覆盖）
    // =========================================================================
    private void BuildErrorsAndDeductionsTab(StackPanel root, ThemePalette p)
    {
        var topBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        topBar.Children.Add(UiHelpers.PrimaryButton("导入出错表 (预检 -> 纠错 -> 入库)", p, S(12), () =>
        {
            if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowErrorExcelPreviewAndImportDialogAsync(_store, XamlRoot, _hwnd, _store.SettleBusinessMonth);
        }));
        topBar.Children.Add(UiHelpers.QuietButton("人工覆盖实际扣款", p, S(12), false, () =>
        {
            if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowSaveActualDeductionDialogAsync(_store, XamlRoot, _store.SettleBusinessMonth);
        }));
        topBar.Children.Add(UiHelpers.QuietButton("下载标准出错模板 (.xlsx)", p, S(12), false, () => _ = ExportErrorImportTemplateAsync()));
        root.Children.Add(topBar);

        // 出错导入批次列表
        var table = new StackPanel();
        table.Children.Add(MakeTableHeader([("导入批次 / 文件", 2.0, false), ("月份", 0.8, false), ("匹配/总行数", 1.0, true), ("出错数", 0.7, true), ("扣款额", 0.9, true), ("操作", 1.3, false)], p));
        if (_store.ErrorImportBatches.Count == 0)
        {
            table.Children.Add(EmptyHint($"{_store.SettleBusinessMonth} 暂无出错记录导入批次。", p));
        }
        else
        {
            for (var i = 0; i < _store.ErrorImportBatches.Count; i++)
            {
                var b = _store.ErrorImportBatches[i];
                var cap = b;
                var row = MakeRow([2.0, 0.8, 1.0, 0.7, 0.9, 1.3]);
                row.Children.Add(Cell($"{b.ImportNo} · {b.OriginalFilename}", p.Fg, bold: true));
                AddCell(row, 1, b.BusinessMonth, p.Sub, mono: true);
                AddCell(row, 2, $"{b.MatchedRows}/{b.TotalRows}", p.Fg, mono: true, right: true);
                AddCell(row, 3, b.ErrorCount.ToString(), p.Bad, mono: true, right: true);
                AddCell(row, 4, ApiValueHelpers.FormatYuan(b.DeductionAmount), p.Bad, mono: true, right: true);

                var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                var isExpanded = _store.SelectedErrorImportDetail?.Id == b.Id;
                ops.Children.Add(UiHelpers.QuietButton(isExpanded ? "已展开" : "详情", p, S(11), isExpanded, () =>
                {
                    if (isExpanded) _store.ClearSelectedErrorImportDetail();
                    else _ = _store.LoadErrorImportDetailAsync(cap.Id);
                }));
                ops.Children.Add(UiHelpers.QuietButton("删除", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowConfirmDeleteErrorImportDialogAsync(_store, XamlRoot, cap);
                }));
                Grid.SetColumn(ops, 5);
                row.Children.Add(ops);
                table.Children.Add(WrapRow(row, i < _store.ErrorImportBatches.Count - 1, p));
            }
        }
        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));

        // 选中的出错导入批次明细卡片
        if (_store.SelectedErrorImportDetail is { } errDetail)
        {
            var detailHead = new Grid { ColumnSpacing = 10, Padding = new Thickness(14, 12, 14, 10) };
            detailHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            detailHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            detailHead.Children.Add(new TextBlock
            {
                Text = $"出错批次明细：{errDetail.ImportNo} · {errDetail.OriginalFilename}（共 {errDetail.Records?.Count ?? 0} 条记录）",
                FontSize = S(13.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center
            });
            var closeDetailBtn = UiHelpers.QuietButton("收起详情", p, S(11), false, () => _store.ClearSelectedErrorImportDetail());
            Grid.SetColumn(closeDetailBtn, 1);
            detailHead.Children.Add(closeDetailBtn);

            var recTable = new StackPanel();
            recTable.Children.Add(detailHead);
            recTable.Children.Add(MakeTableHeader([("员工", 1.1, false), ("发生日期 / 单号", 1.5, false), ("难度", 0.6, false), ("归属类型", 0.9, false), ("出错数", 0.7, true), ("扣款额", 0.9, true), ("匹配状态", 0.9, false)], p));

            var records = errDetail.Records ?? [];
            if (records.Count == 0)
            {
                recTable.Children.Add(EmptyHint("该导入批次下暂无详细记录。", p));
            }
            else
            {
                for (var i = 0; i < records.Count; i++)
                {
                    var rec = records[i];
                    var rRow = MakeRow([1.1, 1.5, 0.6, 0.9, 0.7, 0.9, 0.9]);
                    var nameText = !string.IsNullOrWhiteSpace(rec.PayeeName)
                        ? rec.PayeeName!
                        : (rec.PayeeUserId.HasValue ? _store.ResolveSettlementPayeeName(rec.PayeeUserId.Value) : "未匹配");
                    rRow.Children.Add(Cell(nameText, p.Fg, bold: true));
                    AddCell(rRow, 1, $"{rec.OccurredDate ?? "—"} · {rec.OrderNo}", p.Sub, mono: true);
                    AddCell(rRow, 2, rec.DifficultyClass, p.Fg, mono: true);
                    AddCell(rRow, 3, MapPayrollRowType(rec.PayrollRowType), p.Sub);
                    AddCell(rRow, 4, rec.ErrorCount.ToString(), p.Bad, mono: true, right: true);
                    AddCell(rRow, 5, ApiValueHelpers.FormatYuan(rec.DeductionAmount), p.Bad, mono: true, right: true);
                    AddPill(rRow, 6, MapMatchStatus(rec.MatchStatus), p);
                    recTable.Children.Add(WrapRow(rRow, i < records.Count - 1, p));
                }
            }
            root.Children.Add(UiHelpers.Card(recTable, p, new Thickness(0)));
        }

        // 当月实际扣款人工覆盖清单
        var dedItems = _store.QualityActualDeductions?.Deductions ?? [];
        if (dedItems.Count > 0)
        {
            var dStack = new StackPanel { Spacing = 6 };
            dStack.Children.Add(new TextBlock
            {
                Text = $"已人工覆盖的实际扣款（{(_store.QualityActualDeductions?.Locked == true ? "已锁定" : "可修改")}）",
                FontSize = S(13.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg)
            });
            foreach (var d in dedItems)
            {
                var cap = d;
                var line = new Grid();
                line.Children.Add(new TextBlock
                {
                    Text = $"{_store.ResolveSettlementPayeeName(d.PayeeUserId)} · {MapPayrollRowType(d.PayrollRowType)} · 实际扣款 {ApiValueHelpers.FormatYuan(d.QualityActualDeductionAmount)}",
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Sub),
                    VerticalAlignment = VerticalAlignment.Center
                });
                if (_store.QualityActualDeductions?.Locked != true)
                {
                    var editBtn = UiHelpers.GhostButton("修改", p, S(11.5), () =>
                    {
                        if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowSaveActualDeductionDialogAsync(_store, XamlRoot, _store.SettleBusinessMonth, cap.PayeeUserId, cap.QualityActualDeductionAmount, cap.PayrollRowType);
                    });
                    editBtn.HorizontalAlignment = HorizontalAlignment.Right;
                    line.Children.Add(editBtn);
                }
                dStack.Children.Add(line);
            }
            root.Children.Add(UiHelpers.Card(dStack, p));
        }
    }

    // =========================================================================
    // Tab 4: 补录台账（权限开放 + 手工/Excel导入 + 批删）
    // =========================================================================
    private void BuildSupplementsTab(StackPanel root, ThemePalette p)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bar.Children.Add(UiHelpers.PrimaryButton("+ 手工录入补录", p, S(12), () =>
        {
            if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateAdminSupplementDialogAsync(_store, XamlRoot, _store.SettleBusinessMonth);
        }));
        bar.Children.Add(UiHelpers.QuietButton("开放 / 关闭补录权限", p, S(12), false, () =>
        {
            if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowUpsertSupplementPermissionDialogAsync(_store, XamlRoot, _store.SettleBusinessMonth);
        }));
        bar.Children.Add(UiHelpers.QuietButton("Excel 批量导入补录", p, S(12), false, () => _ = ImportSupplementsExcelAsync()));
        bar.Children.Add(UiHelpers.QuietButton("导出补录 (.xlsx)", p, S(12), false, () => _ = ExportSupplementsXlsxAsync()));
        if (_store.SelectedSupplementIds.Count > 0)
        {
            bar.Children.Add(UiHelpers.DangerButton($"批量删除已选 ({_store.SelectedSupplementIds.Count})", p, S(12), () =>
            {
                if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowConfirmDeleteSupplementsDialogAsync(_store, XamlRoot, _store.SelectedSupplementIds.ToList());
            }));
        }
        root.Children.Add(bar);

        // 对齐 38475819：补录记录多维筛选栏（单号 / 难度 / 状态 / 补录日期范围）
        var filterRow = new Grid { ColumnSpacing = 8 };
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var orderFilterBox = new TextBox { PlaceholderText = "按单号/作品名筛选...", Text = _store.SettleSuppOrderQuery };
        var diffFilterBox = new TextBox { PlaceholderText = "难度(如A/B)", Text = _store.SettleSuppDifficultyFilter, Width = 104 };
        var statusOptions = new (string Val, string Label)[] { ("", "全部状态"), ("active", "有效"), ("settled", "已入结算"), ("voided", "已作废") };
        var statusCombo = new ComboBox
        {
            ItemsSource = statusOptions.Select(x => x.Label).ToList(),
            SelectedIndex = Math.Max(0, Array.FindIndex(statusOptions, x => string.Equals(x.Val, _store.SettleSuppStatusFilter, StringComparison.OrdinalIgnoreCase))),
            Width = 112
        };
        var dateFromPicker = UiHelpers.CreateDatePicker(_store.SettleSuppDateFrom, p, placeholder: "补录起始日", defaultToToday: false);
        dateFromPicker.Width = 136;
        var dateToPicker = UiHelpers.CreateDatePicker(_store.SettleSuppDateTo, p, placeholder: "补录截止日", defaultToToday: false);
        dateToPicker.Width = 136;

        void ApplySuppFilters()
        {
            _store.SettleSuppOrderQuery = orderFilterBox.Text.Trim();
            _store.SettleSuppDifficultyFilter = diffFilterBox.Text.Trim();
            _store.SettleSuppStatusFilter = statusOptions[Math.Clamp(statusCombo.SelectedIndex, 0, statusOptions.Length - 1)].Val;
            _store.SettleSuppDateFrom = UiHelpers.ReadDateString(dateFromPicker, "");
            _store.SettleSuppDateTo = UiHelpers.ReadDateString(dateToPicker, "");
            _ = _store.RefreshActiveSettlementTabAsync(force: true);
        }

        orderFilterBox.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) ApplySuppFilters(); };
        diffFilterBox.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) ApplySuppFilters(); };

        var filterBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        filterBtns.Children.Add(UiHelpers.QuietButton("筛选", p, S(12), true, ApplySuppFilters));
        filterBtns.Children.Add(UiHelpers.QuietButton("重置", p, S(12), false, () =>
        {
            _store.SettleSuppOrderQuery = "";
            _store.SettleSuppDifficultyFilter = "";
            _store.SettleSuppStatusFilter = "";
            _store.SettleSuppDateFrom = "";
            _store.SettleSuppDateTo = "";
            _ = _store.RefreshActiveSettlementTabAsync(force: true);
        }));

        filterRow.Children.Add(orderFilterBox);
        Grid.SetColumn(diffFilterBox, 1); filterRow.Children.Add(diffFilterBox);
        Grid.SetColumn(statusCombo, 2); filterRow.Children.Add(statusCombo);
        Grid.SetColumn(dateFromPicker, 3); filterRow.Children.Add(dateFromPicker);
        Grid.SetColumn(dateToPicker, 4); filterRow.Children.Add(dateToPicker);
        Grid.SetColumn(filterBtns, 5); filterRow.Children.Add(filterBtns);
        root.Children.Add(UiHelpers.Card(filterRow, p, new Thickness(12, 10, 12, 10)));

        // 已配置的自助补录权限清单
        if (_store.SupplementPermissions.Count > 0)
        {
            var permHeader = new TextBlock
            {
                Text = $"自助补录权限配置（{_store.SettleBusinessMonth}，共 {_store.SupplementPermissions.Count} 条）",
                FontSize = S(13.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                Margin = new Thickness(14, 12, 14, 8)
            };
            var permTable = new StackPanel();
            permTable.Children.Add(permHeader);
            permTable.Children.Add(MakeTableHeader([("员工", 1.4, false), ("开放月份", 0.9, false), ("状态", 0.8, false), ("说明", 1.8, false), ("操作", 1.1, false)], p));

            for (var i = 0; i < _store.SupplementPermissions.Count; i++)
            {
                var perm = _store.SupplementPermissions[i];
                var capPerm = perm;
                var pRow = MakeRow([1.4, 0.9, 0.8, 1.8, 1.1]);
                pRow.Children.Add(Cell(_store.ResolveSettlementPayeeName(perm.PayeeUserId), p.Fg, bold: true));
                AddCell(pRow, 1, perm.BusinessMonth, p.Sub, mono: true);
                AddPill(pRow, 2, perm.Enabled ? "已开放" : "已关闭", p);
                AddCell(pRow, 3, string.IsNullOrWhiteSpace(perm.Reason) ? "—" : perm.Reason, p.Sub);

                var toggleBtn = UiHelpers.QuietButton(perm.Enabled ? "关闭权限" : "重新开放", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _store.Api.WorkbenchSettlement.UpsertSupplementPermissionAsync(
                                capPerm.PayeeUserId,
                                capPerm.BusinessMonth,
                                !capPerm.Enabled,
                                capPerm.Enabled ? "管理员关闭自助补录权限" : "管理员重新开放自助补录权限");
                            _store.ShowToast(capPerm.Enabled ? "已关闭该员工自助补录权限" : "已重新开放自助补录权限", "checkmark");
                            _ = _store.RefreshActiveSettlementTabAsync(force: true);
                        }
                        catch (Exception ex) { _store.ShowToast($"操作失败：{ex.Message}", "warn"); }
                    });
                });
                Grid.SetColumn(toggleBtn, 4);
                pRow.Children.Add(toggleBtn);
                permTable.Children.Add(WrapRow(pRow, i < _store.SupplementPermissions.Count - 1, p));
            }
            root.Children.Add(UiHelpers.Card(permTable, p, new Thickness(0)));
        }

        // 补录记录表
        var table = new StackPanel();
        table.Children.Add(MakeTableHeader([("选择 / ID", 0.8, false), ("员工", 1.1, false), ("月份 / 单号", 1.5, false), ("难度 / 页数", 0.9, false), ("金额", 0.9, true), ("状态", 0.9, false), ("操作", 0.8, false)], p));
        if (_store.SettlementSupplements.Count == 0)
        {
            table.Children.Add(EmptyHint($"{_store.SettleBusinessMonth} 暂无补录记录。", p));
        }
        else
        {
            for (var i = 0; i < _store.SettlementSupplements.Count; i++)
            {
                var s = _store.SettlementSupplements[i];
                var cap = s;
                var row = MakeRow([0.8, 1.1, 1.5, 0.9, 0.9, 0.9, 0.8]);

                var chk = new CheckBox { Content = $"#{s.Id}", IsChecked = _store.SelectedSupplementIds.Contains(s.Id), MinWidth = 0 };
                chk.Click += (_, _) => _store.ToggleSelectSupplement(cap.Id);
                row.Children.Add(chk);
                AddCell(row, 1, _store.ResolveSettlementPayeeName(s.PayeeUserId), p.Fg, bold: true);
                AddCell(row, 2, $"{s.BusinessMonth} · {s.OrderNo}", p.Fg, bold: true, mono: true);
                AddCell(row, 3, $"{s.DifficultyClass} · {s.PageCount} 页", p.Sub);
                AddCell(row, 4, ApiValueHelpers.FormatYuan(s.GrossAmount), p.Fg, bold: true, mono: true, right: true);
                AddPill(row, 5, MapSupplementStatus(s.Status), p);

                var delBtn = UiHelpers.QuietButton("删除", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowConfirmDeleteSupplementsDialogAsync(_store, XamlRoot, [cap.Id]);
                });
                Grid.SetColumn(delBtn, 6);
                row.Children.Add(delBtn);
                table.Children.Add(WrapRow(row, i < _store.SettlementSupplements.Count - 1, p));
            }
        }
        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
    }

    // =========================================================================
    // Tab 5: 计件统计与多 Sheet .xlsx 导出
    // =========================================================================
    private void BuildStatsReportTab(StackPanel root, ThemePalette p)
    {
        var bar = new Grid { ColumnSpacing = 10 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (fk, fl) in new[] { ("all", "全部人员"), ("fulltime", "仅全职"), ("parttime", "仅兼职") })
        {
            var cap = fk;
            filters.Children.Add(UiHelpers.QuietButton(fl, p, S(12), _store.SettleStatsWorkerFilter == fk, () =>
            {
                _store.SettleStatsWorkerFilter = cap;
                Rebuild();
            }));
        }
        bar.Children.Add(filters);

        var expBtn = UiHelpers.PrimaryButton("导出计件统计多 Sheet (.xlsx)", p, S(12), () => _ = ExportSettlementReportXlsxAsync());
        Grid.SetColumn(expBtn, 1);
        bar.Children.Add(expBtn);
        root.Children.Add(bar);

        var report = _store.CurrentSettlementReport;
        if (report == null)
        {
            root.Children.Add(UiHelpers.Card(EmptyHint("暂无该月计件统计报表。", p), p));
            return;
        }

        if (report.Totals is { } tot)
        {
            root.Children.Add(OperationsViews.BuildMetricsRow([
                ("总计件/总页数", $"{tot.ItemCount} / {tot.PageCount}", $"{report.BusinessMonth} · {tot.OrderCount} 单", true),
                ("计件毛总额", ApiValueHelpers.FormatYuan(tot.PieceworkGross), $"系数合计 {tot.MonthlyCoefficient:F2}", false),
                ("质检实际扣款", ApiValueHelpers.FormatYuan(tot.QualityActualDeductionAmount), $"出错 {tot.ErrorCount} 次 · 出错率 {tot.MonthlyErrorRate * 100:F2}%", false),
                ("应发净额合计", ApiValueHelpers.FormatYuan(tot.ActualNetAmount != 0 || tot.QualityActualDeductionAmount != 0 ? tot.ActualNetAmount : tot.NetAmount), "含福利/补录/调整", false)
            ], p, S));
        }

        var rows = report.Rows.Where(r => _store.SettleStatsWorkerFilter == "all" || string.Equals(r.WorkerType, _store.SettleStatsWorkerFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        var table = new StackPanel();
        table.Children.Add(MakeTableHeader([("设计师 / 工种职级", 1.6, false), ("行类型", 0.7, false), ("件/页", 0.8, true), ("月系数", 0.7, true), ("出错率", 0.8, true), ("毛额", 0.9, true), ("实发净额", 1.0, true)], p));
        if (rows.Count == 0)
        {
            table.Children.Add(EmptyHint("当前筛选条件下无统计数据。", p));
        }
        else
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var row = MakeRow([1.6, 0.7, 0.8, 0.7, 0.8, 0.9, 1.0]);
                row.Children.Add(Cell($"{r.CreatorName} ({WorkspaceStore.MapWorkerTypeLabel(r.WorkerType)} · {r.JobGrade})", p.Fg, bold: true));
                AddCell(row, 1, r.RowType == "supplement_piecework" ? "补录" : (r.RowType == "total" ? "合计" : "常规"), p.Sub);
                AddCell(row, 2, $"{r.ItemCount}/{r.PageCount}", p.Fg, mono: true, right: true);
                AddCell(row, 3, r.MonthlyCoefficient.ToString("F2"), p.Sub, mono: true, right: true);
                AddCell(row, 4, $"{r.MonthlyErrorRate * 100:F2}%", r.MonthlyErrorRate > 0.05m ? p.Bad : p.Sub, mono: true, right: true);
                AddCell(row, 5, ApiValueHelpers.FormatYuan(r.PieceworkGross), p.Sub, mono: true, right: true);
                var effNet = r.ActualNetAmount != 0 || r.QualityActualDeductionAmount != 0 ? r.ActualNetAmount : r.NetAmount;
                AddCell(row, 6, ApiValueHelpers.FormatYuan(effNet), effNet < 0 ? p.Bad : p.Fg, bold: true, mono: true, right: true);
                table.Children.Add(WrapRow(row, i < rows.Count - 1, p));
            }
        }
        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
    }

    // =========================================================================
    // Tab 6: 计价与重算（5 类规则 + supersede + reprice-batch 两步安全流）
    // =========================================================================
    private void BuildPricingAndRepriceTab(StackPanel root, ThemePalette p)
    {
        var subRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (sk, sl) in new[]
        {
            ("price_matrix", $"单价矩阵 ({_store.PricingMatrixRows.Count})"),
            ("difficulty", $"难度等级 ({_store.PricingDifficultyClasses.Count})"),
            ("deduction", $"扣款规则 ({_store.PricingDeductionRules.Count})"),
            ("welfare", $"福利补贴 ({_store.PricingWelfareRules.Count})"),
            ("promo", $"促销加价券 ({_store.PricingPromoCoupons.Count})"),
            ("reprice", "批量重算 (预检/确认)")
        })
        {
            var cap = sk;
            subRow.Children.Add(UiHelpers.QuietButton(sl, p, S(11.5), _store.SettlePricingSubTab == sk, () => _store.SetSettlePricingSubTab(cap)));
        }
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = subRow });

        if (_store.SettlePricingSubTab == "price_matrix")
        {
            root.Children.Add(UiHelpers.PrimaryButton("+ 新建单价矩阵规则", p, S(12), () =>
            {
                if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedePriceMatrixDialogAsync(_store, XamlRoot);
            }));

            var orderedMatrix = _store.PricingMatrixRows
                .OrderBy(r => r.WorkerType, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.DifficultyClass, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.JobGrade, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(r => r.Enabled)
                .ToList();
            var table = new StackPanel();
            table.Children.Add(MakeTableHeader([("ID / 工种职级", 1.35, false), ("难度", 0.65, false), ("单价", 0.85, true), ("生效区间", 1.35, false), ("状态", 0.65, false), ("操作", 2.05, false)], p));
            for (var i = 0; i < orderedMatrix.Count; i++)
            {
                var r = orderedMatrix[i];
                var cap = r;
                var row = MakeRow([1.35, 0.65, 0.85, 1.35, 0.65, 2.05]);
                row.Children.Add(Cell($"#{r.Id} · {WorkspaceStore.MapWorkerTypeLabel(r.WorkerType)} / {r.JobGrade}", p.Fg, bold: true));
                AddCell(row, 1, r.DifficultyClass, p.Fg, mono: true);
                AddCell(row, 2, ApiValueHelpers.FormatYuan(r.UnitPrice), p.Fg, bold: true, mono: true, right: true);
                AddCell(row, 3, $"{r.EffectiveFrom} ~ {r.EffectiveTo ?? "长期"}", p.Sub, mono: true);
                AddPill(row, 4, r.Enabled ? "启用" : "停用", p);

                var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                ops.Children.Add(UiHelpers.QuietButton("版本替代", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedePriceMatrixDialogAsync(_store, XamlRoot, supersedeFrom: cap);
                }));
                ops.Children.Add(UiHelpers.QuietButton("复制", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedePriceMatrixDialogAsync(_store, XamlRoot, copyFrom: cap);
                }));
                ops.Children.Add(UiHelpers.QuietButton(r.Enabled ? "停用" : "启用", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _store.Api.WorkbenchPricing.SetPriceMatrixEnabledAsync(cap.Id, !cap.Enabled, "客户端切换规则状态");
                            _ = _store.RefreshActiveSettlementTabAsync(force: true);
                        }
                        catch (Exception ex) { _store.ShowToast($"切换失败：{ex.Message}", "warn"); }
                    });
                }));
                Grid.SetColumn(ops, 5);
                row.Children.Add(ops);
                table.Children.Add(WrapRow(row, i < orderedMatrix.Count - 1, p));
            }
            root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
        }
        else if (_store.SettlePricingSubTab == "difficulty")
        {
            root.Children.Add(UiHelpers.PrimaryButton("+ 新建难度等级", p, S(12), () =>
            {
                if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowUpsertDifficultyClassDialogAsync(_store, XamlRoot);
            }));
            var table = new StackPanel();
            table.Children.Add(MakeTableHeader([("代码", 0.7, false), ("名称", 1.2, false), ("难度系数", 0.8, true), ("说明", 1.5, false), ("状态", 0.7, false), ("操作", 1.4, false)], p));
            for (var i = 0; i < _store.PricingDifficultyClasses.Count; i++)
            {
                var d = _store.PricingDifficultyClasses[i];
                var cap = d;
                var row = MakeRow([0.7, 1.2, 0.8, 1.5, 0.7, 1.4]);
                row.Children.Add(Cell(d.Code, p.Fg, bold: true, mono: true));
                AddCell(row, 1, d.Name, p.Fg);
                AddCell(row, 2, d.DifficultyCoefficient.ToString("F2"), p.Fg, mono: true, right: true);
                AddCell(row, 3, d.Description ?? "—", p.Sub);
                AddPill(row, 4, d.Enabled ? "启用" : "停用", p);
                var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                ops.Children.Add(UiHelpers.QuietButton("编辑", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowUpsertDifficultyClassDialogAsync(_store, XamlRoot, cap);
                }));
                ops.Children.Add(UiHelpers.QuietButton(d.Enabled ? "停用" : "启用", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _store.Api.WorkbenchPricing.UpdateDifficultyClassAsync(cap.Code, cap.Name, cap.DifficultyCoefficient, !cap.Enabled, cap.Description, cap.SortOrder);
                            _ = _store.RefreshActiveSettlementTabAsync(force: true);
                        }
                        catch (Exception ex) { _store.ShowToast($"操作失败：{ex.Message}", "warn"); }
                    });
                }));
                Grid.SetColumn(ops, 5);
                row.Children.Add(ops);
                table.Children.Add(WrapRow(row, i < _store.PricingDifficultyClasses.Count - 1, p));
            }
            root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
        }
        else if (_store.SettlePricingSubTab == "deduction")
        {
            root.Children.Add(UiHelpers.PrimaryButton("+ 新建扣款规则", p, S(12), () =>
            {
                if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedeDeductionRuleDialogAsync(_store, XamlRoot);
            }));
            var table = new StackPanel();
            table.Children.Add(MakeTableHeader([("ID / 工种职级", 1.4, false), ("难度", 0.7, false), ("单次扣款", 0.9, true), ("生效区间", 1.4, false), ("状态", 0.7, false), ("操作", 1.6, false)], p));
            for (var i = 0; i < _store.PricingDeductionRules.Count; i++)
            {
                var r = _store.PricingDeductionRules[i];
                var cap = r;
                var row = MakeRow([1.4, 0.7, 0.9, 1.4, 0.7, 1.6]);
                row.Children.Add(Cell($"#{r.Id} · {WorkspaceStore.MapWorkerTypeLabel(r.WorkerType)} / {r.JobGrade}", p.Fg, bold: true));
                AddCell(row, 1, r.DifficultyClass, p.Fg, mono: true);
                AddCell(row, 2, ApiValueHelpers.FormatYuan(r.DeductionAmount), p.Bad, bold: true, mono: true, right: true);
                AddCell(row, 3, $"{r.EffectiveFrom} ~ {r.EffectiveTo ?? "长期"}", p.Sub, mono: true);
                AddPill(row, 4, r.Enabled ? "启用" : "停用", p);
                var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                ops.Children.Add(UiHelpers.QuietButton("版本替代", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedeDeductionRuleDialogAsync(_store, XamlRoot, cap);
                }));
                ops.Children.Add(UiHelpers.QuietButton(r.Enabled ? "停用" : "启用", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try { await _store.Api.WorkbenchPricing.SetDeductionRuleEnabledAsync(cap.Id, !cap.Enabled); _ = _store.RefreshActiveSettlementTabAsync(force: true); }
                        catch (Exception ex) { _store.ShowToast($"操作失败：{ex.Message}", "warn"); }
                    });
                }));
                Grid.SetColumn(ops, 5);
                row.Children.Add(ops);
                table.Children.Add(WrapRow(row, i < _store.PricingDeductionRules.Count - 1, p));
            }
            root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
        }
        else if (_store.SettlePricingSubTab == "welfare")
        {
            root.Children.Add(UiHelpers.PrimaryButton("+ 新建福利补贴", p, S(12), () =>
            {
                if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedeWelfareRuleDialogAsync(_store, XamlRoot);
            }));
            var table = new StackPanel();
            table.Children.Add(MakeTableHeader([("规则名称", 1.5, false), ("工种 / 职级", 1.1, false), ("类型", 0.9, false), ("金额", 0.9, true), ("状态", 0.7, false), ("操作", 1.6, false)], p));
            for (var i = 0; i < _store.PricingWelfareRules.Count; i++)
            {
                var r = _store.PricingWelfareRules[i];
                var cap = r;
                var row = MakeRow([1.5, 1.1, 0.9, 0.9, 0.7, 1.6]);
                row.Children.Add(Cell(r.RuleName, p.Fg, bold: true));
                AddCell(row, 1, $"{WorkspaceStore.MapWorkerTypeLabel(r.WorkerType)} / {(string.IsNullOrWhiteSpace(r.JobGrade) ? "不限" : r.JobGrade)}", p.Sub);
                AddCell(row, 2, MapWelfareRuleType(r.RuleType), p.Sub);
                AddCell(row, 3, ApiValueHelpers.FormatYuan(r.Amount), p.Fg, bold: true, mono: true, right: true);
                AddPill(row, 4, r.Enabled ? "启用" : "停用", p);
                var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                ops.Children.Add(UiHelpers.QuietButton("版本替代", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedeWelfareRuleDialogAsync(_store, XamlRoot, cap);
                }));
                ops.Children.Add(UiHelpers.QuietButton(r.Enabled ? "停用" : "启用", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try { await _store.Api.WorkbenchPricing.SetWelfareRuleEnabledAsync(cap.Id, !cap.Enabled); _ = _store.RefreshActiveSettlementTabAsync(force: true); }
                        catch (Exception ex) { _store.ShowToast($"操作失败：{ex.Message}", "warn"); }
                    });
                }));
                Grid.SetColumn(ops, 5);
                row.Children.Add(ops);
                table.Children.Add(WrapRow(row, i < _store.PricingWelfareRules.Count - 1, p));
            }
            root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
        }
        else if (_store.SettlePricingSubTab == "promo")
        {
            root.Children.Add(UiHelpers.PrimaryButton("+ 新建促销加价券", p, S(12), () =>
            {
                if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedePromoCouponDialogAsync(_store, XamlRoot);
            }));
            var table = new StackPanel();
            table.Children.Add(MakeTableHeader([("券码 / 名称", 1.5, false), ("模式 / 幅度", 1.2, false), ("适用范围", 1.2, false), ("状态", 0.7, false), ("操作", 1.6, false)], p));
            for (var i = 0; i < _store.PricingPromoCoupons.Count; i++)
            {
                var r = _store.PricingPromoCoupons[i];
                var cap = r;
                var row = MakeRow([1.5, 1.2, 1.2, 0.7, 1.6]);
                row.Children.Add(Cell($"{r.CouponCode} · {r.CouponName}", p.Fg, bold: true));
                var valStr = r.Amount.HasValue ? $"+¥{r.Amount.Value:F2}" : (r.Percent.HasValue ? $"+{r.Percent.Value:F1}%" : "—");
                AddCell(row, 1, $"{MapPromoMode(r.Mode)} {valStr}", p.Fg);
                AddCell(row, 2, $"{WorkspaceStore.MapWorkerTypeLabel(r.WorkerType)} / {(string.IsNullOrWhiteSpace(r.JobGrade) ? "全职级" : r.JobGrade)} / {(string.IsNullOrWhiteSpace(r.DifficultyClass) ? "全难度" : r.DifficultyClass)}", p.Sub);
                AddPill(row, 3, r.Enabled ? "启用" : "停用", p);
                var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                ops.Children.Add(UiHelpers.QuietButton("版本替代", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowCreateOrSupersedePromoCouponDialogAsync(_store, XamlRoot, cap);
                }));
                ops.Children.Add(UiHelpers.QuietButton(r.Enabled ? "停用" : "启用", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try { await _store.Api.WorkbenchPricing.SetPromoCouponEnabledAsync(cap.Id, !cap.Enabled); _ = _store.RefreshActiveSettlementTabAsync(force: true); }
                        catch (Exception ex) { _store.ShowToast($"操作失败：{ex.Message}", "warn"); }
                    });
                }));
                Grid.SetColumn(ops, 4);
                row.Children.Add(ops);
                table.Children.Add(WrapRow(row, i < _store.PricingPromoCoupons.Count - 1, p));
            }
            root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
        }
        else
        {
            // 对齐 ef6b5eb2 / cfb51171：批量重算（按规则生效日联动提交日期区间 + 多选指定人员 + 两步预检确认 + 确认回执）
            var form = new StackPanel { Spacing = 10 };
            form.Children.Add(new TextBlock { Text = "批量重算安全流程（按作品原提交日匹配，已入结算批次的作品自动跳过）", FontSize = S(13.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });

            if (_store.LastBatchRepriceReceipt is { } receipt)
            {
                var diffAmt = receipt.NewGross - receipt.OldGross;
                var recStack = new StackPanel { Spacing = 6, Padding = new Thickness(12, 10, 12, 10) };
                recStack.Children.Add(new TextBlock { Text = "✓ 批量重算已执行完成（确认回执）", FontSize = S(13), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Good) });
                if (!string.IsNullOrWhiteSpace(_store.LastBatchRepriceReceiptSummary))
                    recStack.Children.Add(new TextBlock { Text = _store.LastBatchRepriceReceiptSummary, FontSize = S(12), Foreground = UiHelpers.Brush(p.Fg) });
                recStack.Children.Add(new TextBlock
                {
                    Text = $"更新条数：{receipt.Updated} 条 · 原计件总额：{ApiValueHelpers.FormatYuan(receipt.OldGross)} → 新计件总额：{ApiValueHelpers.FormatYuan(receipt.NewGross)}（差额 {(diffAmt >= 0 ? "+" : "")}{ApiValueHelpers.FormatYuan(diffAmt)}）",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Fg),
                    TextWrapping = TextWrapping.Wrap
                });
                recStack.Children.Add(UiHelpers.QuietButton("关闭回执并继续重算", p, S(11.5), false, () => _store.ClearBatchRepriceReceipt()));
                form.Children.Add(new Border
                {
                    Background = UiHelpers.Brush(p.GoodBg),
                    BorderBrush = UiHelpers.Brush(p.Good),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Child = recStack
                });
            }

            FrameworkElement ruleInput;
            Func<PriceMatrixRowDto?> resolveRuleObj;
            Func<long?> resolveRuleId;
            if (_store.PricingMatrixRows.Count > 0)
            {
                var ruleOptions = _store.PricingMatrixRows;
                var ruleCombo = new ComboBox
                {
                    Header = "目标单价规则",
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    ItemsSource = ruleOptions.Select(r => $"#{r.Id} · {WorkspaceStore.MapWorkerTypeLabel(r.WorkerType)} / {r.JobGrade} · 难度 {r.DifficultyClass} · {ApiValueHelpers.FormatYuan(r.UnitPrice)}（生效 {r.EffectiveFrom}）{(r.Enabled ? "" : "（已停用）")}").ToList(),
                    SelectedIndex = 0
                };
                ruleInput = ruleCombo;
                resolveRuleObj = () => ruleOptions[Math.Clamp(ruleCombo.SelectedIndex, 0, ruleOptions.Count - 1)];
                resolveRuleId = () => resolveRuleObj()?.Id;
            }
            else
            {
                var ruleIdBox = new TextBox { Header = "目标单价规则 ID", PlaceholderText = "请输入单价规则 ID" };
                ruleInput = ruleIdBox;
                resolveRuleObj = () => null;
                resolveRuleId = () => long.TryParse(ruleIdBox.Text.Trim(), out var rid) && rid > 0 ? rid : null;
            }

            var (monthPickerEl, getRepriceMonth) = UiHelpers.CreateMonthPicker(_store.SettleBusinessMonth, p, S(12), header: "业务月份", showStepArrows: false);
            var initRule = resolveRuleObj();
            var monthStart = $"{_store.SettleBusinessMonth}-01";
            var suggestedFrom = initRule != null && !string.IsNullOrWhiteSpace(initRule.EffectiveFrom) && string.CompareOrdinal(initRule.EffectiveFrom.Length >= 10 ? initRule.EffectiveFrom[..10] : initRule.EffectiveFrom, monthStart) > 0
                ? (initRule.EffectiveFrom.Length >= 10 ? initRule.EffectiveFrom[..10] : initRule.EffectiveFrom)
                : monthStart;

            var dateGrid = new Grid { ColumnSpacing = 10 };
            dateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var fromDatePicker = UiHelpers.CreateDatePicker(suggestedFrom, p, header: "提交起始日（默认联动生效日）", defaultToToday: false);
            var toDatePicker = UiHelpers.CreateDatePicker("", p, header: "提交截止日（可选，留空至月末）", defaultToToday: false);
            dateGrid.Children.Add(fromDatePicker);
            Grid.SetColumn(toDatePicker, 1);
            dateGrid.Children.Add(toDatePicker);

            // 多选指定人员（留空 = 全部适用人员）
            var payeeOptions = _store.GetSettlementPayeeOptions();
            var peopleSection = new StackPanel { Spacing = 6 };
            peopleSection.Children.Add(new TextBlock
            {
                Text = _store.SettleRepriceSelectedPayeeIds.Count == 0
                    ? "人员范围：全部适用人员（如需限定多人，在下方勾选）"
                    : $"人员范围：已选 {_store.SettleRepriceSelectedPayeeIds.Count} 人（清空勾选即恢复全部适用人员）",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Sub)
            });
            if (payeeOptions.Count > 0)
            {
                var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                if (_store.SettleRepriceSelectedPayeeIds.Count > 0)
                {
                    chips.Children.Add(UiHelpers.QuietButton("清空已选（全部人员）", p, S(11), false, () =>
                    {
                        _store.SettleRepriceSelectedPayeeIds.Clear();
                        Rebuild();
                    }));
                }
                foreach (var (uid, label) in payeeOptions.Take(40))
                {
                    var capUid = uid;
                    var sel = _store.SettleRepriceSelectedPayeeIds.Contains(uid);
                    chips.Children.Add(UiHelpers.QuietButton(sel ? $"✓ {label}" : label, p, S(11), sel, () =>
                    {
                        if (!_store.SettleRepriceSelectedPayeeIds.Add(capUid))
                            _store.SettleRepriceSelectedPayeeIds.Remove(capUid);
                        Rebuild();
                    }));
                }
                peopleSection.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = chips });
            }

            var includePricedChk = new CheckBox { Content = "包含已计价记录（重算已有价格）", IsChecked = true };
            form.Children.Add(ruleInput);
            form.Children.Add(monthPickerEl);
            form.Children.Add(dateGrid);
            form.Children.Add(peopleSection);
            form.Children.Add(includePricedChk);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            btns.Children.Add(UiHelpers.PrimaryButton("1. 执行重算预检", p, S(12), () =>
            {
                var rid = resolveRuleId();
                if (rid == null)
                {
                    _store.ShowToast("请选择或输入有效的单价规则", "warn");
                    return;
                }
                var fromStr = UiHelpers.ReadDateString(fromDatePicker, "");
                var toStr = UiHelpers.ReadDateString(toDatePicker, "");
                if (!string.IsNullOrWhiteSpace(fromStr) && !string.IsNullOrWhiteSpace(toStr) && string.CompareOrdinal(fromStr, toStr) > 0)
                {
                    _store.ShowToast("开始日期不能晚于结束日期", "warn");
                    return;
                }
                _ = _store.RunBatchRepricePreviewAsync(new BatchRepriceScopeDto
                {
                    RuleId = rid.Value,
                    BusinessMonth = getRepriceMonth(),
                    PayeeUserIds = _store.SettleRepriceSelectedPayeeIds.Count > 0 ? _store.SettleRepriceSelectedPayeeIds.ToList() : null,
                    SubmittedFrom = string.IsNullOrWhiteSpace(fromStr) ? null : fromStr,
                    SubmittedTo = string.IsNullOrWhiteSpace(toStr) ? null : toStr,
                    IncludePriced = includePricedChk.IsChecked == true
                });
            }));

            if (_store.LastBatchRepricePreview is { } prev)
            {
                btns.Children.Add(UiHelpers.PrimaryButton($"2. 确认执行重算 ({prev.Count} 条 · 差额 {ApiValueHelpers.FormatYuan(prev.NewGross - prev.OldGross)})", p, S(12), () =>
                {
                    _ = _store.ConfirmBatchRepriceAsync();
                }));
            }
            form.Children.Add(btns);

            if (_store.LastBatchRepricePreview is { } pInfo)
            {
                form.Children.Add(new TextBlock
                {
                    Text = $"预检结果：影响 {pInfo.Count} 条 · 原总额 {ApiValueHelpers.FormatYuan(pInfo.OldGross)} -> 新总额 {ApiValueHelpers.FormatYuan(pInfo.NewGross)}（Token 有效期内点击确认）",
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.AccentFg)
                });
            }

            root.Children.Add(UiHelpers.Card(form, p));
        }
    }

    // =========================================================================
    // Tab 7: 定级与审计（工作台人员档案定级 + 结算可见性切换 + 删除溯源导出）
    // =========================================================================
    private void BuildProfilesAndAuditTab(StackPanel root, ThemePalette p)
    {
        var move = new StackPanel { Spacing = 10 };
        move.Children.Add(new TextBlock
        {
            Text = "人员定级、外包档案与工作台应用授权已统一收拢至「组织与人员」中心，可在一处同时维护花名册、定级与应用开关。",
            FontSize = S(13),
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        move.Children.Add(UiHelpers.PrimaryButton("前往组织与人员中心 →", p, S(12.5), () => _store.OpenPeopleOutsourceGrading()));
        root.Children.Add(UiHelpers.Card(move, p));

        var searchBar = new Grid { ColumnSpacing = 8 };
        searchBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var qBox = new TextBox { PlaceholderText = "搜索姓名、人员编号或职级...", Text = _store.SettleProfilesQuery };
        qBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { _store.SettleProfilesQuery = qBox.Text.Trim(); _ = _store.RefreshActiveSettlementTabAsync(force: true); }
        };
        searchBar.Children.Add(qBox);
        var qBtn = UiHelpers.QuietButton("搜索人员", p, S(12), false, () => { _store.SettleProfilesQuery = qBox.Text.Trim(); _ = _store.RefreshActiveSettlementTabAsync(force: true); });
        Grid.SetColumn(qBtn, 1);
        searchBar.Children.Add(qBtn);

        // 对齐 8d15f407：待定级列表默认排除已停用账号，允许按需切换查看
        var hideDisBtn = UiHelpers.QuietButton(
            _store.SettleProfilesHideDisabled ? "已隐藏停用账号" : "显示含停用账号",
            p,
            S(12),
            _store.SettleProfilesHideDisabled,
            () => { _store.SettleProfilesHideDisabled = !_store.SettleProfilesHideDisabled; Rebuild(); });
        Grid.SetColumn(hideDisBtn, 2);
        searchBar.Children.Add(hideDisBtn);

        var traceExpBtn = UiHelpers.PrimaryButton("全量导出删除溯源 (.xlsx)", p, S(12), () => _ = ExportDeletionTraceAsync());
        Grid.SetColumn(traceExpBtn, 3);
        searchBar.Children.Add(traceExpBtn);
        root.Children.Add(searchBar);

        // 人员定级表
        var visibleProfiles = _store.SettleProfilesHideDisabled
            ? _store.WorkbenchProfiles.Where(x => !x.AccessDisabled).ToList()
            : _store.WorkbenchProfiles;
        var table = new StackPanel();
        table.Children.Add(MakeTableHeader([("姓名 / 编号", 1.5, false), ("工种 / 职级", 1.1, false), ("收款信息", 0.9, false), ("客户端结算可见", 1.1, false), ("操作", 1.5, false)], p));
        for (var i = 0; i < visibleProfiles.Count; i++)
        {
            var prof = visibleProfiles[i];
            var cap = prof;
            var row = MakeRow([1.5, 1.1, 0.9, 1.1, 1.5]);
            var nameTag = prof.AccessDisabled ? $"{prof.RealName} [已停用]" : $"{prof.RealName} ({prof.PersonnelNo ?? $"UID {prof.UserId}"})";
            row.Children.Add(Cell(nameTag, prof.AccessDisabled ? p.Muted : p.Fg, bold: !prof.AccessDisabled));
            AddCell(row, 1, $"{WorkspaceStore.MapWorkerTypeLabel(prof.WorkerType)} · {prof.JobGrade}", p.Sub);
            AddPill(row, 2, prof.PiiCompleted ? "已完善" : "待完善", p);
            var vis = prof.SettlementVisible != false;
            AddPill(row, 3, vis ? "可见" : "已隐藏", p);

            var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            ops.Children.Add(UiHelpers.QuietButton("编辑定级", p, S(11), false, () =>
            {
                if (XamlRoot != null) _ = SettlementWorkbenchDialogs.ShowEditProfileDialogAsync(_store, XamlRoot, cap);
            }));
            ops.Children.Add(UiHelpers.QuietButton(vis ? "隐藏金额" : "恢复可见", p, S(11), false, () =>
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _store.Api.WorkbenchAdmin.SetSettlementVisibilityAsync(cap.UserId, !vis);
                        _store.ShowToast($"已将「{cap.RealName}」结算页设为{(!vis ? "可见" : "隐藏")}", "checkmark");
                        _ = _store.RefreshActiveSettlementTabAsync(force: true);
                    }
                    catch (Exception ex) { _store.ShowToast($"切换可见性失败：{ex.Message}", "warn"); }
                });
            }));
            Grid.SetColumn(ops, 4);
            row.Children.Add(ops);
            table.Children.Add(WrapRow(row, i < visibleProfiles.Count - 1, p));
        }
        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));

        // 对齐 c23af60c：审计日志与删除溯源专项视图筛选（全部 / 仅删除溯源 + 按日期筛选）
        var evBar = new Grid { ColumnSpacing = 8 };
        evBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        evBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        evBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        evBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        evBar.Children.Add(new TextBlock
        {
            Text = _store.SettleEventsViewMode == "deletions" ? "删除与作废审计溯源（服务端专项视图）" : "近期全部操作审计日志",
            FontSize = S(14),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        });
        var modeSwitch = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        modeSwitch.Children.Add(UiHelpers.QuietButton("仅删除溯源", p, S(11.5), _store.SettleEventsViewMode == "deletions", () =>
        {
            _store.SettleEventsViewMode = "deletions";
            _ = _store.RefreshActiveSettlementTabAsync(force: true);
        }));
        modeSwitch.Children.Add(UiHelpers.QuietButton("全部日志", p, S(11.5), _store.SettleEventsViewMode == "all", () =>
        {
            _store.SettleEventsViewMode = "all";
            _ = _store.RefreshActiveSettlementTabAsync(force: true);
        }));
        Grid.SetColumn(modeSwitch, 1);
        evBar.Children.Add(modeSwitch);

        var evDatePicker = UiHelpers.CreateDatePicker(_store.SettleEventsDateFilter, p, placeholder: "按日志日期筛选", defaultToToday: false);
        evDatePicker.Width = 148;
        Grid.SetColumn(evDatePicker, 2);
        evBar.Children.Add(evDatePicker);

        var evDateBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        evDateBtns.Children.Add(UiHelpers.QuietButton("按日筛选", p, S(11.5), false, () =>
        {
            _store.SettleEventsDateFilter = UiHelpers.ReadDateString(evDatePicker, "");
            _ = _store.RefreshActiveSettlementTabAsync(force: true);
        }));
        if (!string.IsNullOrWhiteSpace(_store.SettleEventsDateFilter))
        {
            evDateBtns.Children.Add(UiHelpers.QuietButton("清除日期", p, S(11.5), false, () =>
            {
                _store.SettleEventsDateFilter = "";
                _ = _store.RefreshActiveSettlementTabAsync(force: true);
            }));
        }
        Grid.SetColumn(evDateBtns, 3);
        evBar.Children.Add(evDateBtns);
        root.Children.Add(evBar);

        var evTable = new StackPanel();
        evTable.Children.Add(MakeTableHeader([("时间", 1.2, false), ("操作人", 0.9, false), ("事件类型", 1.1, false), ("原因 / 删除溯源", 2.3, false)], p));
        if (_store.WorkbenchAuditEvents.Count == 0)
        {
            evTable.Children.Add(EmptyHint("当前筛选条件下暂无审计记录。", p));
        }
        else
        {
            for (var i = 0; i < _store.WorkbenchAuditEvents.Count; i++)
            {
                var ev = _store.WorkbenchAuditEvents[i];
                var row = MakeRow([1.2, 0.9, 1.1, 2.3]);
                row.Children.Add(Cell(FormatAuditTime(ev.CreatedAt), p.Muted, mono: true));
                AddCell(row, 1, ev.ActorDisplayName ?? ev.ActorUsername ?? "-", p.Fg);
                AddCell(row, 2, MapAuditEventType(ev.EventType), p.Sub);
                var trace = ev.DeletionTrace != null
                    ? $"[删溯] {ev.DeletionTrace.SubmissionNo} · {ev.DeletionTrace.Filename ?? $"作品#{ev.DeletionTrace.WorkId}"} ({ev.DeletionTrace.BusinessMonth}) · {ev.Reason}"
                    : ev.Reason;
                AddCell(row, 3, trace, p.Fg);
                evTable.Children.Add(WrapRow(row, i < _store.WorkbenchAuditEvents.Count - 1, p));
            }
        }
        root.Children.Add(UiHelpers.Card(evTable, p, new Thickness(0)));
    }

    // ---- 导出与导入辅助 ----

    private async Task ImportSupplementsExcelAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".xlsx");
        picker.FileTypeFilter.Add(".xls");
        InitializeWithWindow.Initialize(picker, _hwnd);
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        try
        {
            var bytes = await File.ReadAllBytesAsync(file.Path);
            var res = await _store.Api.WorkbenchSettlement.ImportSupplementsExcelAsync(_store.SettleBusinessMonth, file.Name, bytes);
            _store.ShowToast($"补录导入完成：成功 {res?.Created.Count ?? 0} 条，失败 {res?.Failures.Count ?? 0} 条", "checkmark");
            _ = _store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { _store.ShowToast($"导入补录 Excel 失败：{ex.Message}", "warn"); }
    }

    private async Task ExportPayrollRowsAsync(List<SettlementPayrollRowDto> rows, string label)
    {
        try
        {
            var sheet = new SheetSpec(
                "批次工资单",
                ["人员编号", "UID", "姓名", "工种", "类型", "件数", "页数", "计件毛额", "出错数", "理论扣款", "实际扣款", "福利", "补录", "调整", "实发净额"],
                rows.Select(r => (IReadOnlyList<string>)
                [
                    r.PersonnelNo ?? "", r.PayeeUserId.ToString(), r.PayeeName ?? "", WorkspaceStore.MapWorkerTypeLabel(r.WorkerType),
                    MapPayrollRowType(r.RowType), r.ItemCount.ToString(), r.PageCount.ToString(), r.PieceworkGross.ToString("F2"), r.ErrorCount.ToString(),
                    r.DeductionAmount.ToString("F2"), (r.QualityActualDeductionAmount ?? r.DeductionAmount).ToString("F2"),
                    r.WelfareAmount.ToString("F2"), r.SupplementAmount.ToString("F2"), r.AdjustmentAmount.ToString("F2"),
                    (r.ActualNetAmount ?? r.NetAmount).ToString("F2")
                ]).ToList());
            var bytes = SpreadsheetExportHelper.BuildXlsx([sheet]);
            var path = SaveToDownloads($"工资单_{label}_{DateTime.Now:HHmmss}.xlsx", bytes);
            _store.ShowToast($"已导出工资单：{path}", "checkmark");
            WorkspaceStore.OpenLocalPathInExplorer(path);
        }
        catch (Exception ex) { _store.ShowToast($"导出失败：{ex.Message}", "warn"); }
        await Task.CompletedTask;
    }

    private async Task ExportSettlementReportXlsxAsync()
    {
        var report = _store.CurrentSettlementReport;
        if (report == null) { _store.ShowToast("暂无可导出的报表数据", "info"); return; }
        try
        {
            var summarySheet = new SheetSpec(
                "计件统计汇总",
                ["人员编号", "姓名", "工种", "职级", "类型", "单数", "件数", "页数", "月系数", "贡献率", "出错率", "毛额", "实际扣款", "福利", "调整", "实发净额"],
                report.Rows.Select(r => (IReadOnlyList<string>)
                [
                    r.PersonnelNo, r.CreatorName, WorkspaceStore.MapWorkerTypeLabel(r.WorkerType), r.JobGrade, MapPayrollRowType(r.RowType),
                    r.OrderCount.ToString(), r.ItemCount.ToString(), r.PageCount.ToString(), r.MonthlyCoefficient.ToString("F2"),
                    $"{r.MonthlyContributionRate * 100:F2}%", $"{r.MonthlyErrorRate * 100:F2}%", r.PieceworkGross.ToString("F2"),
                    r.QualityActualDeductionAmount.ToString("F2"), r.WelfareAmount.ToString("F2"), r.AdjustmentAmount.ToString("F2"),
                    (r.ActualNetAmount != 0 || r.QualityActualDeductionAmount != 0 ? r.ActualNetAmount : r.NetAmount).ToString("F2")
                ]).ToList());

            var diffRows = new List<IReadOnlyList<string>>();
            foreach (var r in report.Rows)
            {
                foreach (var dm in r.DifficultyMetrics)
                {
                    diffRows.Add([
                        r.PersonnelNo, r.CreatorName, dm.DifficultyClass, dm.DifficultyCoefficient.ToString("F2"),
                        dm.OrderCount.ToString(), dm.ItemCount.ToString(), dm.PageCount.ToString(),
                        dm.GrossAmount.ToString("F2"), dm.ErrorCount.ToString(), dm.DeductionAmount.ToString("F2")
                    ]);
                }
            }
            var detailSheet = new SheetSpec(
                "难度等级明细",
                ["人员编号", "姓名", "难度", "系数", "单数", "件数", "页数", "毛额", "出错数", "扣款"],
                diffRows);

            var bytes = SpreadsheetExportHelper.BuildXlsx([summarySheet, detailSheet]);
            var path = SaveToDownloads($"计件统计_{report.BusinessMonth}_{DateTime.Now:HHmmss}.xlsx", bytes);
            _store.ShowToast($"已导出计件统计多 Sheet 报表：{path}", "checkmark");
            WorkspaceStore.OpenLocalPathInExplorer(path);
        }
        catch (Exception ex) { _store.ShowToast($"导出统计报表失败：{ex.Message}", "warn"); }
        await Task.CompletedTask;
    }

    private async Task ExportSupplementsXlsxAsync()
    {
        try
        {
            _store.ShowToast("正在拉取当前筛选条件的全部补录记录...", "info");
            var all = new List<SettlementSupplementDto>();
            for (var page = 1; page <= 50; page++)
            {
                var res = await _store.Api.WorkbenchSettlement.ListSupplementsAsync(
                    businessMonth: _store.SettleBusinessMonth,
                    page: page,
                    pageSize: 100,
                    difficultyClass: string.IsNullOrWhiteSpace(_store.SettleSuppDifficultyFilter) ? null : _store.SettleSuppDifficultyFilter.Trim(),
                    orderNo: string.IsNullOrWhiteSpace(_store.SettleSuppOrderQuery) ? null : _store.SettleSuppOrderQuery.Trim(),
                    status: string.IsNullOrWhiteSpace(_store.SettleSuppStatusFilter) ? null : _store.SettleSuppStatusFilter.Trim(),
                    supplementDateFrom: string.IsNullOrWhiteSpace(_store.SettleSuppDateFrom) ? null : _store.SettleSuppDateFrom.Trim(),
                    supplementDateTo: string.IsNullOrWhiteSpace(_store.SettleSuppDateTo) ? null : _store.SettleSuppDateTo.Trim(),
                    sortBy: "supplement_date",
                    sortDir: "desc");
                if (res.Data.Count == 0) break;
                all.AddRange(res.Data);
                if (res.Data.Count < 100) break;
            }
            if (all.Count == 0)
            {
                _store.ShowToast("当前筛选条件下没有可导出的补录记录", "info");
                return;
            }

            var sheet = new SheetSpec(
                "补录记录",
                ["结算月", "补录人员编号", "补录人员", "文件/作品名称", "关联文件", "补录日期", "分类", "张数", "状态", "金额（元）"],
                all.Select(r => (IReadOnlyList<string>)
                [
                    r.BusinessMonth,
                    r.PayeeUserId.ToString(),
                    _store.ResolveSettlementPayeeName(r.PayeeUserId),
                    r.OrderNo,
                    string.Join("、", (r.Files ?? []).Select(f => f.BestName).Where(s => !string.IsNullOrWhiteSpace(s))),
                    r.SupplementDate ?? "",
                    r.DifficultyClass,
                    r.PageCount.ToString(),
                    MapSupplementStatus(r.Status),
                    r.GrossAmount.ToString("F2")
                ]).ToList());
            var bytes = SpreadsheetExportHelper.BuildXlsx([sheet]);
            var path = SaveToDownloads($"补录记录_{_store.SettleBusinessMonth}_{DateTime.Now:HHmmss}.xlsx", bytes);
            _store.ShowToast($"已导出补录记录（{all.Count} 条）：{path}", "checkmark");
            WorkspaceStore.OpenLocalPathInExplorer(path);
        }
        catch (Exception ex) { _store.ShowToast($"导出补录记录失败：{ex.Message}", "warn"); }
    }

    private async Task ExportErrorImportTemplateAsync()
    {
        try
        {
            // 对齐服务端 3851f30b / d2bb38ed 最新 12 列质检出错标准模板（严格匹配后端解析表头名，前 4 列必填）
            var sheet = new SheetSpec(
                "出错记录导入表",
                ["日期", "出错人", "出错分类", "出错张数", "问题描述", "抽查/售后", "处理方法", "登记人", "备注", "工资条类型", "文件名", "线上订单号"],
                [
                    [$"{_store.SettleBusinessMonth}-01", "张三", "C类", "1", "年龄做错了", "抽查", "重修", "李四", "★ 前四列(日期/出错人/出错分类/出错张数)必填，填线上订单号或完整文件名自动归类", "", "示例作品.psd", ""]
                ]);
            var bytes = SpreadsheetExportHelper.BuildXlsx([sheet]);
            var path = SaveToDownloads($"出错记录标准模板_{_store.SettleBusinessMonth}.xlsx", bytes);
            _store.ShowToast($"已生成 12 列新版出错记录模板（前4列必填）：{path}", "checkmark");
            WorkspaceStore.OpenLocalPathInExplorer(path);
        }
        catch (Exception ex) { _store.ShowToast($"生成模板失败：{ex.Message}", "warn"); }
        await Task.CompletedTask;
    }

    private async Task ExportDeletionTraceAsync()
    {
        try
        {
            _store.ShowToast("正在按游标全量拉取删除与作废审计溯源...", "info");
            var traces = await _store.Api.WorkbenchAdmin.ListAllDeletionTracesAsync(
                date: string.IsNullOrWhiteSpace(_store.SettleEventsDateFilter) ? null : _store.SettleEventsDateFilter.Trim());
            if (traces.Count == 0)
            {
                _store.ShowToast("当前筛选条件下暂无删除溯源记录", "info");
                return;
            }

            // 对齐服务端 c23af60c deletionTraces.ts：双 Sheet（作废作品 + 删除文件）
            var workRows = new List<IReadOnlyList<string>>();
            var fileRows = new List<IReadOnlyList<string>>();
            foreach (var e in traces)
            {
                var t = e.DeletionTrace;
                var actor = e.ActorDisplayName ?? e.ActorUsername ?? (e.ActorUserId.HasValue ? $"人员#{e.ActorUserId}" : "系统");
                var timeStr = FormatAuditTime(e.CreatedAt);
                if (string.Equals(e.EventType, "file.deleted", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(e.EventType, "file.delete", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(e.EventType, "drive.delete", StringComparison.OrdinalIgnoreCase))
                {
                    fileRows.Add([
                        e.Id.ToString(), timeStr, actor, e.ActorUserId?.ToString() ?? "",
                        t?.WorkId?.ToString() ?? "", t?.OrderNo ?? "", e.Reason, t?.SubmissionNo ?? "",
                        t?.DifficultyClass ?? "", t?.BusinessMonth ?? "",
                        e.EntityId?.ToString() ?? "", t?.Filename ?? "", t?.RelativePath ?? "", t?.Directory ?? ""
                    ]);
                }
                else
                {
                    workRows.Add([
                        e.Id.ToString(), timeStr, actor, e.ActorUserId?.ToString() ?? "",
                        t?.WorkId?.ToString() ?? "", t?.OrderNo ?? "", e.Reason, t?.SubmissionNo ?? "",
                        t?.DifficultyClass ?? "", t?.BusinessMonth ?? "",
                        FormatAuditTime(t?.VoidedAt)
                    ]);
                }
            }

            var worksSheet = new SheetSpec(
                "作废作品",
                ["审计事件编号", "日志时间", "操作者", "操作者编号", "作品编号", "系统订单号", "原因", "提交编号", "难度分类", "账期", "作废快照时间"],
                workRows);
            var filesSheet = new SheetSpec(
                "删除文件",
                ["审计事件编号", "日志时间", "操作者", "操作者编号", "作品编号", "系统订单号", "原因", "提交编号", "难度分类", "账期", "文件编号", "原始文件名", "原始相对路径", "上传目录"],
                fileRows);

            var bytes = SpreadsheetExportHelper.BuildXlsx([worksSheet, filesSheet]);
            var dateTag = string.IsNullOrWhiteSpace(_store.SettleEventsDateFilter) ? "全部日期" : _store.SettleEventsDateFilter;
            var path = SaveToDownloads($"工作台删除痕迹_{dateTag}_{DateTime.Now:HHmmss}.xlsx", bytes);
            _store.ShowToast($"已全量导出删除溯源（作废作品 {workRows.Count} 条 / 删除文件 {fileRows.Count} 条）：{path}", "checkmark");
            WorkspaceStore.OpenLocalPathInExplorer(path);
        }
        catch (Exception ex) { _store.ShowToast($"导出删除溯源失败：{ex.Message}", "warn"); }
    }

    private static string SaveToDownloads(string fileName, byte[] bytes)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, WorkspaceStore.SanitizeLocalFileName(fileName));
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // ---- 表格布局助手 ----

    private Grid MakeRow(double[] weights)
    {
        var g = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
        foreach (var w in weights) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        return g;
    }

    private Border MakeTableHeader((string Title, double Weight, bool Right)[] cols, ThemePalette p)
    {
        var g = MakeRow(cols.Select(c => c.Weight).ToArray());
        for (var i = 0; i < cols.Length; i++)
        {
            var tb = new TextBlock
            {
                Text = cols[i].Title,
                FontSize = S(11),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Muted),
                HorizontalAlignment = cols[i].Right ? HorizontalAlignment.Right : HorizontalAlignment.Left
            };
            Grid.SetColumn(tb, i);
            g.Children.Add(tb);
        }
        return new Border
        {
            Background = UiHelpers.Brush(12, 128, 128, 128),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = g
        };
    }

    private TextBlock Cell(string text, RgbColor color, bool bold = false, bool mono = false, bool right = false) => new()
    {
        Text = text,
        FontSize = S(12),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        FontFamily = mono ? FontCatalog.MonospaceFont : FontCatalog.Resolve(_store.Settings.Font),
        Foreground = UiHelpers.Brush(color),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static string MapPayrollRowType(string? rowType) => (rowType ?? "").Trim().ToLowerInvariant() switch
    {
        "supplement_piecework" => "补录计件",
        "total" => "合计",
        "" or "normal_piecework" => "常规计件",
        var other => other
    };

    private static string MapMatchStatus(string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        "matched" or "ok" => "已匹配",
        "unmatched" => "未匹配",
        "ambiguous" => "存在歧义",
        "" => "—",
        var other => other
    };

    private static string MapSupplementStatus(string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        "active" or "open" or "pending" => "有效",
        "linked" or "settled" or "confirmed" => "已入结算",
        "voided" or "deleted" or "cancelled" => "已作废",
        "" => "—",
        var other => other
    };

    private static string MapWelfareRuleType(string? type) => (type ?? "").Trim().ToLowerInvariant() switch
    {
        "fixed_monthly" or "fixed" => "按月固定",
        "per_item" => "按件补贴",
        "bonus" => "激励奖金",
        "" => "—",
        var other => other
    };

    private static string MapPromoMode(string? mode) => (mode ?? "").Trim().ToLowerInvariant() switch
    {
        "fixed_amount" or "fixed" or "amount" => "固定加价",
        "percent" or "percentage" => "比例加价",
        "" => "加价",
        var other => other
    };

    private static string MapAuditEventType(string? eventType) => (eventType ?? "").Trim().ToLowerInvariant() switch
    {
        "file.deleted" or "file.delete" or "drive.delete" => "删除文件",
        "item.voided" or "submission.void" => "作废作品/提交单",
        "batch.confirm" => "确认结算批次",
        "batch.cancel" => "取消结算批次",
        "batch.reverse_confirm" => "撤销批次确认",
        "profile.update" => "更新人员定级",
        "profile.settlement_visibility" => "切换结算可见性",
        "supplement.create" => "新增补录",
        "supplement.delete" => "删除补录",
        "" => "—",
        var other => other
    };

    private static string FormatAuditTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "—";
        return DateTimeOffset.TryParse(raw, out var dto) ? dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : raw!;
    }

    private void AddCell(Grid row, int col, string text, RgbColor color, bool bold = false, bool mono = false, bool right = false)
    {
        var tb = Cell(text, color, bold, mono, right);
        Grid.SetColumn(tb, col);
        row.Children.Add(tb);
    }

    private void AddPill(Grid row, int col, string text, ThemePalette p)
    {
        var wrap = new Border { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Child = UiHelpers.StatusPill(text, p, S(10)) };
        Grid.SetColumn(wrap, col);
        row.Children.Add(wrap);
    }

    private static Border WrapRow(Grid row, bool hasBorder, ThemePalette p) => new()
    {
        BorderBrush = hasBorder ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
        BorderThickness = hasBorder ? new Thickness(0, 0, 0, 1) : new Thickness(0),
        Child = row
    };

    private TextBlock EmptyHint(string text, ThemePalette p) => new()
    {
        Text = text,
        FontSize = S(12.5),
        Foreground = UiHelpers.Brush(p.Muted),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(14, 24, 14, 24)
    };
}
