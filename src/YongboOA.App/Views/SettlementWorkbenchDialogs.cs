using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;

/// <summary>计件结算全套业务交互弹窗：批次确认/取消/超管撤销/工资调整、出错 Excel 预检纠错导入、实际扣款覆盖、补录开放/录入/删除、5 类计价规则新增/编辑/版本替代、人员定级。</summary>
public static class SettlementWorkbenchDialogs
{
    private static readonly (string Value, string Label)[] WorkerTypeOptions =
    [
        ("fulltime", "全职"),
        ("parttime", "兼职")
    ];

    private static readonly (string Value, string Label)[] PayrollRowTypeOptions =
    [
        ("normal_piecework", "常规计件"),
        ("supplement_piecework", "补录计件")
    ];

    /// <summary>构建「人员下拉选择 + 可选手动输入 ID」混合选择器，避免管理员记忆内部数字 UID。</summary>
    private static (StackPanel Container, Func<long?> ResolveUserId) BuildPayeePicker(WorkspaceStore store, string header, long? prefillUserId = null)
    {
        var panel = new StackPanel { Spacing = 6 };
        var options = store.GetSettlementPayeeOptions();
        ComboBox? combo = null;
        TextBox? manualBox = null;

        if (options.Count > 0)
        {
            var items = options.Select(o => o.Label).ToList();
            items.Add("其他人员（手动输入 ID）");
            var initIdx = prefillUserId.HasValue ? options.FindIndex(o => o.UserId == prefillUserId.Value) : 0;
            var useManual = prefillUserId.HasValue && initIdx < 0;

            combo = new ComboBox
            {
                Header = header,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = items,
                SelectedIndex = useManual ? items.Count - 1 : Math.Max(0, initIdx)
            };
            manualBox = new TextBox
            {
                PlaceholderText = "输入员工用户 ID",
                Text = useManual ? prefillUserId!.Value.ToString() : "",
                Visibility = useManual ? Visibility.Visible : Visibility.Collapsed
            };
            combo.SelectionChanged += (_, _) =>
            {
                manualBox.Visibility = combo.SelectedIndex == items.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
            };
            panel.Children.Add(combo);
            panel.Children.Add(manualBox);

            return (panel, () =>
            {
                if (combo.SelectedIndex >= 0 && combo.SelectedIndex < options.Count)
                    return options[combo.SelectedIndex].UserId;
                return long.TryParse(manualBox.Text.Trim(), out var id) && id > 0 ? id : null;
            });
        }

        manualBox = new TextBox
        {
            Header = header,
            PlaceholderText = "请输入员工用户 ID（先切一次月度结算或定级页可自动载入姓名下拉）",
            Text = prefillUserId?.ToString() ?? ""
        };
        panel.Children.Add(manualBox);
        return (panel, () => long.TryParse(manualBox.Text.Trim(), out var id) && id > 0 ? id : null);
    }

    private static ComboBox BuildWorkerTypeCombo(string? initialValue)
    {
        var idx = string.Equals(initialValue, "parttime", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        return new ComboBox
        {
            Header = "工种",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = WorkerTypeOptions.Select(x => x.Label).ToList(),
            SelectedIndex = idx
        };
    }

    private static string ReadWorkerType(ComboBox combo)
        => combo.SelectedIndex == 1 ? "parttime" : "fulltime";

    private static ComboBox BuildPayrollTypeCombo(string header, string? initialValue = null)
    {
        var idx = string.Equals(initialValue, "supplement_piecework", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        return new ComboBox
        {
            Header = header,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = PayrollRowTypeOptions.Select(x => x.Label).ToList(),
            SelectedIndex = idx
        };
    }

    private static string ReadPayrollType(ComboBox combo)
        => combo.SelectedIndex == 1 ? "supplement_piecework" : "normal_piecework";

    // =========================================================================
    // 批次确认 / 取消 / 超管撤销 / 工资调整
    // =========================================================================

    public static async Task ShowConfirmBatchLockDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, SettlementBatchFullDto batch)
    {
        var p = store.Settings.CurrentPalette;
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = $"确认锁定结算批次 {batch.BatchNo}（{batch.BusinessMonth}）？",
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new TextBlock
        {
            Text = $"计件数 {batch.ItemCount} 件 · 净发总额 {ApiValueHelpers.FormatYuan(batch.NetAmount)}。\n确认后该批次将锁定生效，普通结算管理员无法再修改或取消，仅超级管理员可在未打款前撤销。",
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });

        var dlg = YongboDialog.Create(p, xamlRoot, "确认锁定结算批次", body, DialogSize.Compact, primaryText: "确认锁定", closeText: "取消", icon: "checkmark");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        try
        {
            await store.ConfirmSettlementBatchWithDiagnosticsAsync(batch);
        }
        catch (Exception ex) { store.ShowToast($"确认失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCancelBatchDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, SettlementBatchFullDto batch)
    {
        var p = store.Settings.CurrentPalette;
        var reasonBox = new TextBox { Header = "取消原因", PlaceholderText = "请填写取消批次的原因" };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = $"确认取消结算批次 {batch.BatchNo}（{batch.BusinessMonth}）？", Foreground = UiHelpers.Brush(p.Sub) });
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "取消结算批次", body, DialogSize.Compact, primaryText: "确认取消", closeText: "返回", primaryDanger: true, icon: "warn");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        try
        {
            await store.Api.WorkbenchSettlement.CancelBatchAsync(batch.Id, string.IsNullOrWhiteSpace(reasonBox.Text) ? "管理员取消批次" : reasonBox.Text.Trim());
            store.ShowToast($"已取消批次 {batch.BatchNo}", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"取消失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowReverseConfirmBatchDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, SettlementBatchFullDto batch)
    {
        var p = store.Settings.CurrentPalette;
        var batchNoBox = new TextBox { Header = $"请重新输入批次号确认：{batch.BatchNo}", PlaceholderText = batch.BatchNo };
        var reasonBox = new TextBox { Header = "撤销确认原因（必填）", PlaceholderText = "说明为何撤销已确认批次" };
        var unpaidChk = new CheckBox { Content = "我已核实本批次尚未向收款人实际打款", IsChecked = false };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock { Text = "超管高危操作：撤销已确认结算批次将回退至可修改状态，操作将全程写入审计日志。", Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(batchNoBox);
        body.Children.Add(reasonBox);
        body.Children.Add(unpaidChk);

        var dlg = YongboDialog.Create(p, xamlRoot, "超管撤销批次确认", body, DialogSize.Standard, primaryText: "确认撤销", closeText: "取消", primaryDanger: true, icon: "warn");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (!string.Equals(batchNoBox.Text.Trim(), batch.BatchNo, StringComparison.Ordinal) || unpaidChk.IsChecked != true || string.IsNullOrWhiteSpace(reasonBox.Text))
        {
            store.ShowToast("请完整核对批次号、填写原因并勾选未打款确认", "warn");
            return;
        }

        try
        {
            await store.Api.WorkbenchSettlement.ReverseBatchConfirmationAsync(batch.Id, batch.BatchNo, reasonBox.Text.Trim(), confirmUnpaid: true);
            store.ShowToast($"已撤销批次 {batch.BatchNo} 的确认状态", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"撤销确认失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateAdjustmentDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, long batchId)
    {
        var p = store.Settings.CurrentPalette;
        var (payeePicker, resolveUid) = BuildPayeePicker(store, "收款人");
        var amountBox = new TextBox { Header = "调整金额（元，正数为加项、负数为扣项）", PlaceholderText = "例如 200 或 -50" };
        var reasonBox = new TextBox { Header = "调整说明（必填）", PlaceholderText = "例如 全勤奖励 / 补差价" };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(payeePicker);
        body.Children.Add(amountBox);
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "新增工资调整项", body, DialogSize.Compact, primaryText: "提交调整", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var uid = resolveUid();
        if (uid == null || !decimal.TryParse(amountBox.Text.Trim(), out var amount) || string.IsNullOrWhiteSpace(reasonBox.Text))
        {
            store.ShowToast("请选择有效收款人并填写金额与说明", "warn");
            return;
        }

        try
        {
            await store.Api.WorkbenchSettlement.CreateAdjustmentAsync(batchId, uid.Value, amount, reasonBox.Text.Trim());
            store.ShowToast("已新增工资调整记录", "checkmark");
            store.InvalidateSettlementCache();
            _ = store.SelectSettlementBatchAsync(batchId);
        }
        catch (Exception ex) { store.ShowToast($"新增调整失败：{ex.Message}", "warn"); }
    }

    // =========================================================================
    // 出错与扣款
    // =========================================================================

    public static async Task ShowConfirmDeleteErrorImportDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, ErrorImportBatchDto batch)
    {
        var p = store.Settings.CurrentPalette;
        var reasonBox = new TextBox { Header = "删除原因", PlaceholderText = "例如 导入数据有误需重新导入" };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = $"确认删除出错导入批次 {batch.ImportNo}（{batch.OriginalFilename}，共 {batch.ErrorCount} 次出错 / 扣款 {ApiValueHelpers.FormatYuan(batch.DeductionAmount)}）？",
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "删除出错导入批次", body, DialogSize.Compact, primaryText: "确认删除", closeText: "取消", primaryDanger: true, icon: "warn");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        try
        {
            var reason = string.IsNullOrWhiteSpace(reasonBox.Text) ? "管理员删除出错导入批次" : reasonBox.Text.Trim();
            await store.Api.WorkbenchSettlement.DeleteErrorImportAsync(batch.Id, reason);
            if (store.SelectedErrorImportDetail?.Id == batch.Id)
                store.ClearSelectedErrorImportDetail();
            store.ShowToast($"已删除出错批次 {batch.ImportNo}", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"删除失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowSaveActualDeductionDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, string month, long? prefillUserId = null, decimal? prefillAmount = null, string? prefillRowType = null)
    {
        var p = store.Settings.CurrentPalette;
        var (payeePicker, resolveUid) = BuildPayeePicker(store, "收款人", prefillUserId);
        var amtBox = new TextBox { Header = "实际扣款金额（元）", Text = prefillAmount?.ToString("F2") ?? "0" };
        var typeCombo = BuildPayrollTypeCombo("工资行类型", prefillRowType);

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock { Text = $"将 {month} 的系统理论扣款覆盖为人工确认的实际扣款：", Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(payeePicker);
        body.Children.Add(amtBox);
        body.Children.Add(typeCombo);

        var dlg = YongboDialog.Create(p, xamlRoot, "人工覆盖实际扣款", body, DialogSize.Compact, primaryText: "保存", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var uid = resolveUid();
        if (uid == null || !decimal.TryParse(amtBox.Text.Trim(), out var amt) || amt < 0)
        {
            store.ShowToast("请选择有效收款人并输入非负金额", "warn");
            return;
        }

        try
        {
            await store.Api.WorkbenchSettlement.SaveQualityActualDeductionAsync(month, uid.Value, amt, ReadPayrollType(typeCombo));
            store.ShowToast("实际扣款已保存", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"保存实际扣款失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowErrorExcelPreviewAndImportDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, nint hwnd, string businessMonth)
    {
        var currentMonth = string.IsNullOrWhiteSpace(businessMonth) ? store.SettleBusinessMonth : businessMonth;
        while (true)
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".xlsx");
            picker.FileTypeFilter.Add(".xls");
            InitializeWithWindow.Initialize(picker, hwnd);
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            byte[] bytes;
            try { bytes = await File.ReadAllBytesAsync(file.Path); }
            catch (Exception ex) { store.ShowToast($"读取 Excel 失败：{ex.Message}", "warn"); return; }

            var p = store.Settings.CurrentPalette;
            store.ShowToast($"正在预检 {currentMonth} 质检出错表，请稍候...", "info");
            List<QualityImportReviewRowDto>? rows = null;
            string? previewError = null;
            try
            {
                rows = await store.Api.WorkbenchSettlement.PreviewErrorImportExcelAsync(currentMonth, file.Name, bytes);
            }
            catch (Exception ex)
            {
                previewError = ex.Message;
            }

            var list = new StackPanel { Spacing = 8 };
            list.Children.Add(new TextBlock
            {
                Text = $"目标结算月：{currentMonth} · 工作簿：{file.Name}（系统已自动按原始作品归属日常或补录计件）",
                FontSize = 12,
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap
            });

            if (!string.IsNullOrWhiteSpace(previewError) || rows == null)
            {
                var errBox = new StackPanel { Spacing = 4, Padding = new Thickness(12, 10, 12, 10) };
                errBox.Children.Add(new TextBlock { Text = "预检未通过，请按以下明细修正 Excel 后重新选择：", FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Bad) });
                foreach (var line in (previewError ?? "未知错误").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    errBox.Children.Add(new TextBlock { Text = line.Trim(), FontSize = 12, Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap });
                list.Children.Add(new Border
                {
                    Background = UiHelpers.Brush(p.BadBg),
                    BorderBrush = UiHelpers.Brush(p.Bad),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Child = errBox
                });

                var errDlg = YongboDialog.Create(p, xamlRoot, $"出错表预检失败 ({currentMonth})", list, DialogSize.Wide,
                    primaryText: "重新选择 Excel", closeText: "关闭", icon: "warn");
                if (await YongboDialog.ShowAsync(errDlg) == ContentDialogResult.Primary)
                    continue;
                return;
            }

            var blockingCount = rows.Count(r => r.Blocking);
            var matchedNormal = rows.Count(r => !r.Blocking && r.MatchStatus == "matched" && r.PayrollRowType == "normal_piecework");
            var matchedSupp = rows.Count(r => !r.Blocking && r.MatchStatus == "matched" && r.PayrollRowType == "supplement_piecework");
            var unmatchedCount = rows.Count(r => !r.Blocking && r.MatchStatus != "matched");

            list.Children.Add(new TextBlock
            {
                Text = $"共 {rows.Count} 行 · 日常计件 {matchedNormal} 行 · 补录计件 {matchedSupp} 行 · 未计入 {unmatchedCount} 行 · 阻断错误 {blockingCount} 行",
                FontWeight = FontWeights.SemiBold,
                Foreground = blockingCount > 0 ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Fg),
                TextWrapping = TextWrapping.Wrap
            });

            if (blockingCount > 0)
            {
                list.Children.Add(new Border
                {
                    Background = UiHelpers.Brush(p.BadBg),
                    BorderBrush = UiHelpers.Brush(p.Bad),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 10, 8),
                    Child = new TextBlock
                    {
                        Text = $"有 {blockingCount} 行未通过校对，请按下方原因修正 Excel 后点击「重新选择 Excel」替换重检。",
                        FontSize = 12,
                        Foreground = UiHelpers.Brush(p.Bad),
                        TextWrapping = TextWrapping.Wrap
                    }
                });
            }

            // 优先展示阻断与需关注行
            var orderedRows = rows.OrderByDescending(r => r.Blocking).ThenBy(r => r.MatchStatus == "matched" ? 1 : 0).Take(80).ToList();
            foreach (var r in orderedRows)
            {
                var payrollLabel = r.MatchStatus != "matched"
                    ? "—"
                    : (r.PayrollRowType == "supplement_piecework" ? "补录计件" : (r.PayrollRowType == "normal_piecework" ? "日常计件" : "待核对"));
                var rowPanel = new StackPanel { Spacing = 3, Padding = new Thickness(10, 8, 10, 8) };
                rowPanel.Children.Add(new TextBlock
                {
                    Text = $"Sheet {r.Sheet} 第 {r.Row} 行 · {r.PayeeName} · 分类 {r.DifficultyClass} · 出错 {r.ErrorCount} 次 · 归属：{payrollLabel} · 状态：{r.MatchStatus}",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = r.Blocking ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Fg),
                    TextWrapping = TextWrapping.Wrap
                });
                if (!string.IsNullOrWhiteSpace(r.OrderNo) || !string.IsNullOrWhiteSpace(r.FileName))
                    rowPanel.Children.Add(new TextBlock { Text = $"线索：单号 {r.OrderNo}  文件 {r.FileName}", FontSize = 11.5, Foreground = UiHelpers.Brush(p.Muted), TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrWhiteSpace(r.Message))
                    rowPanel.Children.Add(new TextBlock { Text = r.Message, FontSize = 11.5, Foreground = r.Blocking ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap });

                list.Children.Add(new Border
                {
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = r.Blocking ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Child = rowPanel
                });
            }

            var dlg = YongboDialog.Create(p, xamlRoot, $"出错表预检与正式导入 ({currentMonth})", list, DialogSize.Wide,
                primaryText: blockingCount > 0 ? "重新选择 Excel" : "确认导入",
                secondaryText: blockingCount > 0 ? null : "重新选择 Excel",
                closeText: "关闭",
                icon: blockingCount > 0 ? "warn" : "upload");
            var res = await YongboDialog.ShowAsync(dlg);

            if ((blockingCount > 0 && res == ContentDialogResult.Primary)
                || (blockingCount == 0 && res == ContentDialogResult.Secondary))
            {
                continue;
            }
            if (blockingCount > 0 || res != ContentDialogResult.Primary)
                return;

            try
            {
                var batch = await store.Api.WorkbenchSettlement.ImportErrorExcelAsync(currentMonth, file.Name, bytes);
                store.ShowToast($"出错表导入完成！批次 {batch?.ImportNo}（匹配 {batch?.MatchedRows ?? 0}/{batch?.TotalRows ?? 0} 行）", "checkmark");
                _ = store.RefreshActiveSettlementTabAsync(force: true);
                return;
            }
            catch (Exception ex)
            {
                store.ShowToast($"正式导入失败：{ex.Message}", "warn");
                return;
            }
        }
    }

    // =========================================================================
    // 补录权限 & 补录台账
    // =========================================================================

    public static async Task ShowUpsertSupplementPermissionDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, string defaultMonth, long? prefillUserId = null, bool defaultEnabled = true)
    {
        var p = store.Settings.CurrentPalette;
        var (payeePicker, resolveUid) = BuildPayeePicker(store, "员工", prefillUserId);
        var (monthPickerEl, getMonth) = UiHelpers.CreateMonthPicker(defaultMonth, p, 12.5, header: "允许补录的业务月份", showStepArrows: false);
        var enabledToggle = new ToggleSwitch { Header = "开放自助补录", IsOn = defaultEnabled };
        var reasonBox = new TextBox { Header = "说明", PlaceholderText = "开放或关闭原因" };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(payeePicker);
        body.Children.Add(monthPickerEl);
        body.Children.Add(enabledToggle);
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "开放 / 关闭历史月份补录权限", body, DialogSize.Compact, primaryText: "保存权限", closeText: "取消", icon: "people");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var uid = resolveUid();
        var selectedMonth = getMonth();
        if (uid == null || string.IsNullOrWhiteSpace(selectedMonth))
        {
            store.ShowToast("请选择有效员工并选择月份", "warn");
            return;
        }

        try
        {
            await store.Api.WorkbenchSettlement.UpsertSupplementPermissionAsync(uid.Value, selectedMonth, enabledToggle.IsOn, reasonBox.Text.Trim());
            store.ShowToast("补录权限已更新", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"更新补录权限失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateAdminSupplementDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, string defaultMonth)
    {
        var p = store.Settings.CurrentPalette;
        var (payeePicker, resolveUid) = BuildPayeePicker(store, "收款人");
        var (monthPickerEl, getMonth) = UiHelpers.CreateMonthPicker(defaultMonth, p, 12.5, header: "业务月份", showStepArrows: false);
        var orderBox = new TextBox { Header = "单号", PlaceholderText = "必填" };

        FrameworkElement diffControl;
        Func<string> readDiff;
        if (store.AssetDifficultyClasses.Count > 0)
        {
            var diffCombo = new ComboBox
            {
                Header = "难度等级",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = store.AssetDifficultyClasses.Select(d => $"{d.Code} · {d.Name}").ToList(),
                SelectedIndex = 0
            };
            diffControl = diffCombo;
            readDiff = () => store.AssetDifficultyClasses[Math.Clamp(diffCombo.SelectedIndex, 0, store.AssetDifficultyClasses.Count - 1)].Code;
        }
        else
        {
            var diffBox = new TextBox { Header = "难度等级代码", Text = "A" };
            diffControl = diffBox;
            readDiff = () => diffBox.Text.Trim();
        }

        var pageBox = new TextBox { Header = "页数", Text = "1" };
        var grossBox = new TextBox { Header = "补录金额（元）", Text = "0" };

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(payeePicker);
        body.Children.Add(monthPickerEl);
        body.Children.Add(orderBox);
        body.Children.Add(diffControl);
        body.Children.Add(pageBox);
        body.Children.Add(grossBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "管理员手工补录", body, DialogSize.Standard, primaryText: "提交补录", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var uid = resolveUid();
        if (uid == null || string.IsNullOrWhiteSpace(orderBox.Text))
        {
            store.ShowToast("请选择有效收款人并填写单号", "warn");
            return;
        }
        int.TryParse(pageBox.Text.Trim(), out var pages);
        decimal.TryParse(grossBox.Text.Trim(), out var gross);

        try
        {
            await store.Api.WorkbenchSettlement.CreateSupplementAsync(uid.Value, getMonth(), orderBox.Text.Trim(), readDiff(), Math.Max(1, pages), gross);
            store.ShowToast("补录记录已创建", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"创建补录失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowConfirmDeleteSupplementsDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, List<long> ids)
    {
        if (ids.Count == 0) return;
        var p = store.Settings.CurrentPalette;
        var reasonBox = new TextBox { Header = "删除原因", PlaceholderText = "说明为何删除补录记录" };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = ids.Count == 1
                ? $"确认删除补录记录 #{ids[0]}？删除后将从对应月份结算中移除。"
                : $"确认批量删除已选中的 {ids.Count} 条补录记录？",
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, ids.Count == 1 ? "删除补录记录" : "批量删除补录记录", body, DialogSize.Compact, primaryText: "确认删除", closeText: "取消", primaryDanger: true, icon: "warn");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var reason = string.IsNullOrWhiteSpace(reasonBox.Text) ? "管理员删除补录记录" : reasonBox.Text.Trim();
        try
        {
            if (ids.Count == 1)
                await store.Api.WorkbenchSettlement.DeleteSupplementAsync(ids[0], reason);
            else
                await store.Api.WorkbenchSettlement.BatchDeleteSupplementsAsync(ids, reason);
            store.ShowToast(ids.Count == 1 ? $"已删除补录 #{ids[0]}" : $"已批量删除 {ids.Count} 条补录", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"删除补录失败：{ex.Message}", "warn"); }
    }

    // =========================================================================
    // 5 类计价规则：单价矩阵 / 难度等级 / 扣款规则 / 福利补贴 / 促销加价券
    // =========================================================================

    public static async Task ShowCreateOrSupersedePriceMatrixDialogAsync(
        WorkspaceStore store,
        XamlRoot xamlRoot,
        PriceMatrixRowDto? supersedeFrom = null,
        PriceMatrixRowDto? copyFrom = null)
    {
        var p = store.Settings.CurrentPalette;
        var seed = supersedeFrom ?? copyFrom;
        var isCopy = copyFrom != null && supersedeFrom == null;
        var wtCombo = BuildWorkerTypeCombo(seed?.WorkerType);
        var gradeBox = new TextBox { Header = "职级", Text = seed?.JobGrade ?? "P1", PlaceholderText = "如 P1 / P2 / 高级" };
        var diffBox = new TextBox { Header = "难度等级", Text = seed?.DifficultyClass ?? "A", PlaceholderText = "如 A / B / C" };
        var priceBox = new TextBox { Header = "单价（元/件）", Text = seed?.UnitPrice.ToString("F2") ?? "10.00" };
        var fromPicker = UiHelpers.CreateDatePicker(DateTime.Now.ToString("yyyy-MM-dd"), p, header: "生效日期", defaultToToday: true);
        var toPicker = UiHelpers.CreateDatePicker(seed?.EffectiveTo, p, header: "失效日期（可选，留空表示长期有效）", defaultToToday: false);
        var remarkBox = new TextBox { Header = "备注", Text = seed?.Remark ?? "" };

        var body = new StackPanel { Spacing = 8 };
        if (supersedeFrom != null)
            body.Children.Add(new TextBlock { Text = $"将生成新版本替代规则 #{supersedeFrom.Id}（原单价 ¥{supersedeFrom.UnitPrice:F2}），保留历史结算审计链。", Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap });
        else if (isCopy)
            body.Children.Add(new TextBlock { Text = $"基于规则 #{copyFrom!.Id} 复制创建新单价规则：请更改人员类型、职级或难度等级（不可与原规则目标完全相同）。", Foreground = UiHelpers.Brush(p.AccentFg), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(wtCombo);
        body.Children.Add(gradeBox);
        body.Children.Add(diffBox);
        body.Children.Add(priceBox);
        body.Children.Add(fromPicker);
        body.Children.Add(toPicker);
        body.Children.Add(remarkBox);

        var dlgTitle = supersedeFrom != null
            ? $"版本替代单价规则 #{supersedeFrom.Id}"
            : (isCopy ? $"复制单价规则 #{copyFrom!.Id} 到新目标" : "新建单价矩阵规则");
        var dlg = YongboDialog.Create(p, xamlRoot, dlgTitle, body, DialogSize.Standard, primaryText: "保存生效", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var wt = ReadWorkerType(wtCombo);
        var grade = gradeBox.Text.Trim();
        var diff = diffBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(grade) || string.IsNullOrWhiteSpace(diff) || !decimal.TryParse(priceBox.Text.Trim(), out var unitPrice) || unitPrice < 0)
        {
            store.ShowToast("请完整填写职级、难度等级与有效单价", "warn");
            return;
        }
        if (isCopy
            && string.Equals(wt, copyFrom!.WorkerType, StringComparison.OrdinalIgnoreCase)
            && string.Equals(grade, copyFrom.JobGrade, StringComparison.OrdinalIgnoreCase)
            && string.Equals(diff, copyFrom.DifficultyClass, StringComparison.OrdinalIgnoreCase))
        {
            store.ShowToast("复制规则时请更改人员类型、职级或难度等级，再保存新增", "warn");
            return;
        }

        var effectiveFrom = UiHelpers.ReadDateString(fromPicker, DateTime.Now.ToString("yyyy-MM-dd"));
        var effectiveTo = UiHelpers.ReadDateString(toPicker, "");
        if (!string.IsNullOrWhiteSpace(effectiveTo) && string.CompareOrdinal(effectiveTo, effectiveFrom) < 0)
        {
            store.ShowToast("失效日期不能早于生效日期", "warn");
            return;
        }

        var payload = new
        {
            worker_type = wt,
            job_grade = grade,
            difficulty_class = diff,
            unit_price = unitPrice,
            effective_from = effectiveFrom,
            effective_to = string.IsNullOrWhiteSpace(effectiveTo) ? null : effectiveTo,
            remark = remarkBox.Text.Trim()
        };

        try
        {
            if (supersedeFrom == null)
                await store.Api.WorkbenchPricing.CreatePriceMatrixAsync(payload);
            else
                await store.Api.WorkbenchPricing.SupersedePriceMatrixAsync(supersedeFrom.Id, payload);
            store.ShowToast(isCopy ? "已复制并创建新单价规则" : "单价规则已保存", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"保存单价规则失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowUpsertDifficultyClassDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, DifficultyClassDto? editing = null)
    {
        var p = store.Settings.CurrentPalette;
        var codeBox = new TextBox { Header = "难度代码", Text = editing?.Code ?? "", PlaceholderText = "例如 S / A / B", IsEnabled = editing == null };
        var nameBox = new TextBox { Header = "难度名称", Text = editing?.Name ?? "", PlaceholderText = "例如 精修复杂款" };
        var coeffBox = new TextBox { Header = "难度系数", Text = editing?.DifficultyCoefficient.ToString("F2") ?? "1.00" };
        var descBox = new TextBox { Header = "说明", Text = editing?.Description ?? "" };
        var sortBox = new TextBox { Header = "排序号", Text = editing?.SortOrder.ToString() ?? "0" };

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(codeBox);
        body.Children.Add(nameBox);
        body.Children.Add(coeffBox);
        body.Children.Add(descBox);
        body.Children.Add(sortBox);

        var dlg = YongboDialog.Create(p, xamlRoot, editing == null ? "新建难度等级" : $"编辑难度等级：{editing.Code}", body, DialogSize.Compact, primaryText: editing == null ? "创建" : "保存", closeText: "取消");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var code = codeBox.Text.Trim();
        var name = nameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
        {
            store.ShowToast("请填写难度代码与名称", "warn");
            return;
        }
        decimal.TryParse(coeffBox.Text.Trim(), out var coeff);
        int.TryParse(sortBox.Text.Trim(), out var sortOrder);

        try
        {
            if (editing == null)
                await store.Api.WorkbenchPricing.CreateDifficultyClassAsync(code, name, coeff <= 0 ? 1m : coeff, descBox.Text.Trim(), sortOrder);
            else
                await store.Api.WorkbenchPricing.UpdateDifficultyClassAsync(editing.Code, name, coeff <= 0 ? 1m : coeff, editing.Enabled, descBox.Text.Trim(), sortOrder);
            store.ShowToast(editing == null ? "难度等级已创建" : "难度等级已更新", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"保存难度等级失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateOrSupersedeDeductionRuleDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, DeductionRuleRowDto? supersedeFrom = null)
    {
        var p = store.Settings.CurrentPalette;
        var wtCombo = BuildWorkerTypeCombo(supersedeFrom?.WorkerType);
        var gradeBox = new TextBox { Header = "职级", Text = supersedeFrom?.JobGrade ?? "P1", PlaceholderText = "如 P1 / P2" };
        var diffBox = new TextBox { Header = "难度等级", Text = supersedeFrom?.DifficultyClass ?? "A", PlaceholderText = "如 A / B / C" };
        var amtBox = new TextBox { Header = "单次出错扣款（元）", Text = supersedeFrom?.DeductionAmount.ToString("F2") ?? "5.00" };
        var fromPicker = UiHelpers.CreateDatePicker(DateTime.Now.ToString("yyyy-MM-dd"), p, header: "生效日期", defaultToToday: true);
        var remarkBox = new TextBox { Header = "备注", Text = supersedeFrom?.Remark ?? "" };

        var body = new StackPanel { Spacing = 8 };
        if (supersedeFrom != null)
            body.Children.Add(new TextBlock { Text = $"将生成新版本替代扣款规则 #{supersedeFrom.Id}（原扣款 ¥{supersedeFrom.DeductionAmount:F2}），保留历史结算审计链。", Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(wtCombo);
        body.Children.Add(gradeBox);
        body.Children.Add(diffBox);
        body.Children.Add(amtBox);
        body.Children.Add(fromPicker);
        body.Children.Add(remarkBox);

        var dlg = YongboDialog.Create(p, xamlRoot, supersedeFrom == null ? "新建扣款规则" : $"版本替代扣款规则 #{supersedeFrom.Id}", body, DialogSize.Standard, primaryText: "保存生效", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (!decimal.TryParse(amtBox.Text.Trim(), out var amount) || amount < 0)
        {
            store.ShowToast("请输入有效的扣款金额", "warn");
            return;
        }

        var payload = new
        {
            worker_type = ReadWorkerType(wtCombo),
            job_grade = gradeBox.Text.Trim(),
            difficulty_class = diffBox.Text.Trim(),
            deduction_amount = amount,
            effective_from = UiHelpers.ReadDateString(fromPicker, DateTime.Now.ToString("yyyy-MM-dd")),
            remark = remarkBox.Text.Trim()
        };

        try
        {
            if (supersedeFrom == null)
                await store.Api.WorkbenchPricing.CreateDeductionRuleAsync(payload);
            else
                await store.Api.WorkbenchPricing.SupersedeDeductionRuleAsync(supersedeFrom.Id, payload);
            store.ShowToast("扣款规则已保存", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"保存扣款规则失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateOrSupersedeWelfareRuleDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, WelfareRuleRowDto? supersedeFrom = null)
    {
        var p = store.Settings.CurrentPalette;
        var nameBox = new TextBox { Header = "补贴规则名称", Text = supersedeFrom?.RuleName ?? "", PlaceholderText = "如 全勤奖 / 月度餐补" };
        var wtCombo = BuildWorkerTypeCombo(supersedeFrom?.WorkerType);
        var gradeBox = new TextBox { Header = "适用职级（可留空表示不限）", Text = supersedeFrom?.JobGrade ?? "" };
        var typeOptions = new (string Value, string Label)[]
        {
            ("fixed_monthly", "按月固定补贴"),
            ("per_item", "按件补贴"),
            ("bonus", "阶梯 / 激励奖金")
        };
        var initTypeIdx = Array.FindIndex(typeOptions, x => string.Equals(x.Value, supersedeFrom?.RuleType, StringComparison.OrdinalIgnoreCase));
        var typeCombo = new ComboBox
        {
            Header = "补贴类型",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = typeOptions.Select(x => x.Label).ToList(),
            SelectedIndex = initTypeIdx >= 0 ? initTypeIdx : 0
        };
        var amtBox = new TextBox { Header = "补贴金额（元）", Text = supersedeFrom?.Amount.ToString("F2") ?? "100.00" };
        var fromPicker = UiHelpers.CreateDatePicker(DateTime.Now.ToString("yyyy-MM-dd"), p, header: "生效日期", defaultToToday: true);
        var remarkBox = new TextBox { Header = "备注", Text = supersedeFrom?.Remark ?? "" };

        var body = new StackPanel { Spacing = 8 };
        if (supersedeFrom != null)
            body.Children.Add(new TextBlock { Text = $"将生成新版本替代福利规则 #{supersedeFrom.Id}（原金额 ¥{supersedeFrom.Amount:F2}）。", Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(nameBox);
        body.Children.Add(wtCombo);
        body.Children.Add(gradeBox);
        body.Children.Add(typeCombo);
        body.Children.Add(amtBox);
        body.Children.Add(fromPicker);
        body.Children.Add(remarkBox);

        var dlg = YongboDialog.Create(p, xamlRoot, supersedeFrom == null ? "新建福利补贴规则" : $"版本替代福利规则 #{supersedeFrom.Id}", body, DialogSize.Standard, primaryText: "保存生效", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (string.IsNullOrWhiteSpace(nameBox.Text) || !decimal.TryParse(amtBox.Text.Trim(), out var amount))
        {
            store.ShowToast("请填写补贴名称与有效金额", "warn");
            return;
        }

        var payload = new
        {
            rule_name = nameBox.Text.Trim(),
            worker_type = ReadWorkerType(wtCombo),
            job_grade = gradeBox.Text.Trim(),
            rule_type = typeOptions[Math.Clamp(typeCombo.SelectedIndex, 0, typeOptions.Length - 1)].Value,
            amount,
            effective_from = UiHelpers.ReadDateString(fromPicker, DateTime.Now.ToString("yyyy-MM-dd")),
            remark = remarkBox.Text.Trim()
        };

        try
        {
            if (supersedeFrom == null)
                await store.Api.WorkbenchPricing.CreateWelfareRuleAsync(payload);
            else
                await store.Api.WorkbenchPricing.SupersedeWelfareRuleAsync(supersedeFrom.Id, payload);
            store.ShowToast("福利补贴规则已保存", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"保存福利规则失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateOrSupersedePromoCouponDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, PromoCouponRowDto? supersedeFrom = null)
    {
        var p = store.Settings.CurrentPalette;
        var codeBox = new TextBox { Header = "券码", Text = supersedeFrom?.CouponCode ?? "", PlaceholderText = "如 DOUBLE11" };
        var nameBox = new TextBox { Header = "名称", Text = supersedeFrom?.CouponName ?? "", PlaceholderText = "如 大促期间加价" };
        var modeOptions = new (string Value, string Label)[]
        {
            ("fixed_amount", "固定加价（元）"),
            ("percent", "按比例加价（%）")
        };
        var initModeIdx = string.Equals(supersedeFrom?.Mode, "percent", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        var modeCombo = new ComboBox
        {
            Header = "加价模式",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = modeOptions.Select(x => x.Label).ToList(),
            SelectedIndex = initModeIdx
        };
        var valBox = new TextBox
        {
            Header = initModeIdx == 1 ? "加价比例（%）" : "加价金额（元）",
            Text = initModeIdx == 1 ? (supersedeFrom?.Percent?.ToString("F1") ?? "10.0") : (supersedeFrom?.Amount?.ToString("F2") ?? "5.00")
        };
        modeCombo.SelectionChanged += (_, _) =>
        {
            valBox.Header = modeCombo.SelectedIndex == 1 ? "加价比例（%）" : "加价金额（元）";
        };
        var wtCombo = BuildWorkerTypeCombo(supersedeFrom?.WorkerType);
        var gradeBox = new TextBox { Header = "适用职级（可留空）", Text = supersedeFrom?.JobGrade ?? "" };
        var diffBox = new TextBox { Header = "适用难度（可留空）", Text = supersedeFrom?.DifficultyClass ?? "" };
        var fromPicker = UiHelpers.CreateDatePicker(DateTime.Now.ToString("yyyy-MM-dd"), p, header: "生效日期", defaultToToday: true);
        var remarkBox = new TextBox { Header = "备注", Text = supersedeFrom?.Remark ?? "" };

        var body = new StackPanel { Spacing = 8 };
        if (supersedeFrom != null)
            body.Children.Add(new TextBlock { Text = $"将生成新版本替代加价券 #{supersedeFrom.Id}（{supersedeFrom.CouponName}）。", Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(codeBox);
        body.Children.Add(nameBox);
        body.Children.Add(modeCombo);
        body.Children.Add(valBox);
        body.Children.Add(wtCombo);
        body.Children.Add(gradeBox);
        body.Children.Add(diffBox);
        body.Children.Add(fromPicker);
        body.Children.Add(remarkBox);

        var dlg = YongboDialog.Create(p, xamlRoot, supersedeFrom == null ? "新建促销加价券" : $"版本替代加价券 #{supersedeFrom.Id}", body, DialogSize.Standard, primaryText: "保存生效", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (string.IsNullOrWhiteSpace(codeBox.Text) || string.IsNullOrWhiteSpace(nameBox.Text) || !decimal.TryParse(valBox.Text.Trim(), out var numVal))
        {
            store.ShowToast("请完整填写券码、名称与有效数值", "warn");
            return;
        }

        var isPercent = modeCombo.SelectedIndex == 1;
        var payload = new
        {
            coupon_code = codeBox.Text.Trim(),
            coupon_name = nameBox.Text.Trim(),
            mode = isPercent ? "percent" : "fixed_amount",
            amount = isPercent ? (decimal?)null : numVal,
            percent = isPercent ? numVal : (decimal?)null,
            priority = supersedeFrom?.Priority ?? 10,
            worker_type = ReadWorkerType(wtCombo),
            job_grade = gradeBox.Text.Trim(),
            difficulty_class = diffBox.Text.Trim(),
            effective_from = UiHelpers.ReadDateString(fromPicker, DateTime.Now.ToString("yyyy-MM-dd")),
            remark = remarkBox.Text.Trim()
        };

        try
        {
            if (supersedeFrom == null)
                await store.Api.WorkbenchPricing.CreatePromoCouponAsync(payload);
            else
                await store.Api.WorkbenchPricing.SupersedePromoCouponAsync(supersedeFrom.Id, payload);
            store.ShowToast("促销加价券已保存", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"保存加价券失败：{ex.Message}", "warn"); }
    }

    // =========================================================================
    // 人员定级档案
    // =========================================================================

    public static async Task ShowEditProfileDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, AssetWorkbenchProfileDto profile)
    {
        var p = store.Settings.CurrentPalette;
        var noBox = new TextBox { Header = "人员编号", Text = profile.PersonnelNo ?? "" };
        var wtCombo = BuildWorkerTypeCombo(profile.WorkerType);
        var gradeBox = new TextBox { Header = "职级（用于单价矩阵匹配）", Text = profile.JobGrade };
        var nameBox = new TextBox { Header = "真实姓名", Text = profile.RealName };
        var alipayBox = new TextBox { Header = "收款支付宝账号", Text = profile.AlipayAccount ?? "" };
        var idCardBox = new TextBox { Header = "身份证号（实名发薪校验）", Text = profile.IdCard ?? "", PlaceholderText = "如已录入且保持不变可留空" };
        var reasonBox = new TextBox { Header = "变更原因", PlaceholderText = "将写入审计日志" };

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(noBox);
        body.Children.Add(wtCombo);
        body.Children.Add(gradeBox);
        body.Children.Add(nameBox);
        body.Children.Add(alipayBox);
        body.Children.Add(idCardBox);
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, $"编辑人员定级与档案（{profile.RealName}）", body, DialogSize.Standard, primaryText: "保存档案", closeText: "取消", icon: "people");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        try
        {
            var idCardVal = idCardBox.Text.Trim();
            await store.Api.WorkbenchAdmin.UpsertProfileAsync(profile.UserId, new
            {
                personnel_no = noBox.Text.Trim(),
                worker_type = ReadWorkerType(wtCombo),
                job_grade = gradeBox.Text.Trim(),
                real_name = nameBox.Text.Trim(),
                alipay_account = alipayBox.Text.Trim(),
                id_card = string.IsNullOrWhiteSpace(idCardVal) ? null : idCardVal,
                reason = string.IsNullOrWhiteSpace(reasonBox.Text) ? "客户端调整人员定级" : reasonBox.Text.Trim()
            });
            store.ShowToast("人员定级档案已更新", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync(force: true);
        }
        catch (Exception ex) { store.ShowToast($"更新档案失败：{ex.Message}", "warn"); }
    }
}
