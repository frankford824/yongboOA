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

/// <summary>计件结算全套业务交互弹窗：批次取消/超管撤销/工资调整、出错 Excel 预检纠错导入、实际扣款覆盖、补录开放/录入、5 类计价规则新增与版本替代、人员定级。</summary>
public static class SettlementWorkbenchDialogs
{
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
            _ = store.RefreshActiveSettlementTabAsync();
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
            _ = store.RefreshActiveSettlementTabAsync();
        }
        catch (Exception ex) { store.ShowToast($"撤销确认失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateAdjustmentDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, long batchId)
    {
        var p = store.Settings.CurrentPalette;
        var userIdBox = new TextBox { Header = "收款人用户 ID", PlaceholderText = "例如 105" };
        var amountBox = new TextBox { Header = "调整金额（元，正数为加项、负数为扣项）", PlaceholderText = "例如 200 或 -50" };
        var reasonBox = new TextBox { Header = "调整说明（必填）", PlaceholderText = "例如 全勤奖励 / 补差价" };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(userIdBox);
        body.Children.Add(amountBox);
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "新增工资调整项", body, DialogSize.Compact, primaryText: "提交调整", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (!long.TryParse(userIdBox.Text.Trim(), out var uid) || !decimal.TryParse(amountBox.Text.Trim(), out var amount) || string.IsNullOrWhiteSpace(reasonBox.Text))
        {
            store.ShowToast("请输入有效的用户 ID、金额与说明", "warn");
            return;
        }

        try
        {
            await store.Api.WorkbenchSettlement.CreateAdjustmentAsync(batchId, uid, amount, reasonBox.Text.Trim());
            store.ShowToast("已新增工资调整记录", "checkmark");
            _ = store.SelectSettlementBatchAsync(batchId);
        }
        catch (Exception ex) { store.ShowToast($"新增调整失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowSaveActualDeductionDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, string month, long? prefillUserId = null, decimal? prefillAmount = null)
    {
        var p = store.Settings.CurrentPalette;
        var uidBox = new TextBox { Header = "收款人用户 ID", Text = prefillUserId?.ToString() ?? "" };
        var amtBox = new TextBox { Header = "实际扣款金额（元）", Text = prefillAmount?.ToString("F2") ?? "0" };
        var typeCombo = new ComboBox { Header = "工资行类型", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "normal_piecework", "supplement_piecework" }, SelectedIndex = 0 };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock { Text = $"覆盖 {month} 的系统理论扣款为最终人工确认实际扣款：", Foreground = UiHelpers.Brush(p.Sub) });
        body.Children.Add(uidBox);
        body.Children.Add(amtBox);
        body.Children.Add(typeCombo);

        var dlg = YongboDialog.Create(p, xamlRoot, "人工覆盖实际扣款", body, DialogSize.Compact, primaryText: "保存", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (!long.TryParse(uidBox.Text.Trim(), out var uid) || !decimal.TryParse(amtBox.Text.Trim(), out var amt))
        {
            store.ShowToast("请输入有效的用户 ID 和金额", "warn");
            return;
        }

        try
        {
            await store.Api.WorkbenchSettlement.SaveQualityActualDeductionAsync(month, uid, amt, typeCombo.SelectedItem?.ToString() ?? "normal_piecework");
            store.ShowToast("实际扣款已保存", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync();
        }
        catch (Exception ex) { store.ShowToast($"保存实际扣款失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowErrorExcelPreviewAndImportDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, nint hwnd, string businessMonth)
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

        store.ShowToast("正在上传预检出错表，请稍候...", "info");
        List<QualityImportReviewRowDto> rows;
        try
        {
            rows = await store.Api.WorkbenchSettlement.PreviewErrorImportExcelAsync(businessMonth, file.Name, bytes);
        }
        catch (Exception ex)
        {
            store.ShowToast($"出错表预检失败：{ex.Message}", "warn");
            return;
        }

        var p = store.Settings.CurrentPalette;
        var overrideMap = new Dictionary<(int Sheet, int Row), string>();
        var list = new StackPanel { Spacing = 8 };
        var blockingCount = rows.Count(r => r.Blocking);
        var needTypeCount = rows.Count(r => r.NeedsPayrollType);

        list.Children.Add(new TextBlock
        {
            Text = $"文件：{file.Name} · 共 {rows.Count} 行 · 需指定工资行类型 {needTypeCount} 行 · 阻断错误 {blockingCount} 行",
            FontWeight = FontWeights.SemiBold,
            Foreground = blockingCount > 0 ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap
        });

        foreach (var r in rows.Take(60))
        {
            var cap = r;
            var rowPanel = new StackPanel { Spacing = 4, Padding = new Thickness(10, 8, 10, 8) };
            rowPanel.Children.Add(new TextBlock
            {
                Text = $"Sheet {r.Sheet} 第 {r.Row} 行 · {r.PayeeName} · 单号 {r.OrderNo} · 难度 {r.DifficultyClass} · 出错 {r.ErrorCount} 次 · 状态：{r.MatchStatus}",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = r.Blocking ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Fg),
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrWhiteSpace(r.Message))
                rowPanel.Children.Add(new TextBlock { Text = r.Message, FontSize = 11.5, Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap });

            if (r.NeedsPayrollType)
            {
                overrideMap[(r.Sheet, r.Row)] = "normal_piecework";
                var combo = new ComboBox
                {
                    Header = "请指定归属工资行",
                    ItemsSource = new[] { "normal_piecework", "supplement_piecework" },
                    SelectedIndex = 0
                };
                combo.SelectionChanged += (_, _) =>
                {
                    overrideMap[(cap.Sheet, cap.Row)] = combo.SelectedItem?.ToString() ?? "normal_piecework";
                };
                rowPanel.Children.Add(combo);
            }

            list.Children.Add(new Border
            {
                Background = UiHelpers.Brush(p.Feed),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Child = rowPanel
            });
        }

        var dlg = YongboDialog.Create(p, xamlRoot, $"出错表预检与正式导入 ({businessMonth})", list, DialogSize.Wide,
            primaryText: blockingCount > 0 ? null : "确认导入", closeText: "关闭", icon: "upload");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var overrides = overrideMap.Select(kv => new QualityImportRowOverrideDto
        {
            Sheet = kv.Key.Sheet,
            Row = kv.Key.Row,
            PayrollRowType = kv.Value
        }).ToList();

        try
        {
            var batch = await store.Api.WorkbenchSettlement.ImportErrorExcelAsync(businessMonth, file.Name, bytes, overrides);
            store.ShowToast($"出错表导入完成！批次 {batch?.ImportNo}（匹配 {batch?.MatchedRows ?? 0}/{batch?.TotalRows ?? 0} 行）", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync();
        }
        catch (Exception ex) { store.ShowToast($"正式导入失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowUpsertSupplementPermissionDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, string defaultMonth)
    {
        var p = store.Settings.CurrentPalette;
        var uidBox = new TextBox { Header = "员工用户 ID", PlaceholderText = "如 105" };
        var monthBox = new TextBox { Header = "允许补录的业务月份 (YYYY-MM)", Text = defaultMonth };
        var enabledToggle = new ToggleSwitch { Header = "开放自助补录", IsOn = true };
        var reasonBox = new TextBox { Header = "说明", PlaceholderText = "开放或关闭原因" };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(uidBox);
        body.Children.Add(monthBox);
        body.Children.Add(enabledToggle);
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "开放 / 关闭历史月份补录权限", body, DialogSize.Compact, primaryText: "保存权限", closeText: "取消", icon: "people");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (!long.TryParse(uidBox.Text.Trim(), out var uid) || string.IsNullOrWhiteSpace(monthBox.Text))
        {
            store.ShowToast("请填写有效的用户 ID 和月份", "warn");
            return;
        }

        try
        {
            await store.Api.WorkbenchSettlement.UpsertSupplementPermissionAsync(uid, monthBox.Text.Trim(), enabledToggle.IsOn, reasonBox.Text.Trim());
            store.ShowToast("补录权限已更新", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync();
        }
        catch (Exception ex) { store.ShowToast($"更新补录权限失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateAdminSupplementDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, string defaultMonth)
    {
        var p = store.Settings.CurrentPalette;
        var uidBox = new TextBox { Header = "收款人用户 ID", PlaceholderText = "必填" };
        var monthBox = new TextBox { Header = "业务月份 (YYYY-MM)", Text = defaultMonth };
        var orderBox = new TextBox { Header = "单号", PlaceholderText = "必填" };
        var diffBox = new TextBox { Header = "难度等级代码", Text = store.AssetDifficultyClasses.FirstOrDefault()?.Code ?? "A" };
        var pageBox = new TextBox { Header = "页数", Text = "1" };
        var grossBox = new TextBox { Header = "补录金额（元）", Text = "0" };

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(uidBox);
        body.Children.Add(monthBox);
        body.Children.Add(orderBox);
        body.Children.Add(diffBox);
        body.Children.Add(pageBox);
        body.Children.Add(grossBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "管理员手工补录", body, DialogSize.Standard, primaryText: "提交补录", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (!long.TryParse(uidBox.Text.Trim(), out var uid) || string.IsNullOrWhiteSpace(orderBox.Text))
        {
            store.ShowToast("请填写有效的用户 ID 与单号", "warn");
            return;
        }
        int.TryParse(pageBox.Text.Trim(), out var pages);
        decimal.TryParse(grossBox.Text.Trim(), out var gross);

        try
        {
            await store.Api.WorkbenchSettlement.CreateSupplementAsync(uid, monthBox.Text.Trim(), orderBox.Text.Trim(), diffBox.Text.Trim(), Math.Max(1, pages), gross);
            store.ShowToast("补录记录已创建", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync();
        }
        catch (Exception ex) { store.ShowToast($"创建补录失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateOrSupersedePriceMatrixDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, PriceMatrixRowDto? supersedeFrom = null)
    {
        var p = store.Settings.CurrentPalette;
        var wtCombo = new ComboBox { Header = "工种", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "fulltime", "parttime" }, SelectedIndex = supersedeFrom?.WorkerType == "parttime" ? 1 : 0 };
        var gradeBox = new TextBox { Header = "职级", Text = supersedeFrom?.JobGrade ?? "P1", PlaceholderText = "如 P1 / P2 / 高级" };
        var diffBox = new TextBox { Header = "难度等级", Text = supersedeFrom?.DifficultyClass ?? "A", PlaceholderText = "如 A / B / C" };
        var priceBox = new TextBox { Header = "单价（元/件）", Text = supersedeFrom?.UnitPrice.ToString("F2") ?? "10.00" };
        var fromBox = new TextBox { Header = "生效日期 (YYYY-MM-DD)", Text = DateTime.Now.ToString("yyyy-MM-dd") };
        var remarkBox = new TextBox { Header = "备注", Text = supersedeFrom?.Remark ?? "" };

        var body = new StackPanel { Spacing = 8 };
        if (supersedeFrom != null)
            body.Children.Add(new TextBlock { Text = $"将生成新版本替代规则 #{supersedeFrom.Id}（原单价 ¥{supersedeFrom.UnitPrice:F2}），保留历史结算审计链。", Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(wtCombo);
        body.Children.Add(gradeBox);
        body.Children.Add(diffBox);
        body.Children.Add(priceBox);
        body.Children.Add(fromBox);
        body.Children.Add(remarkBox);

        var dlg = YongboDialog.Create(p, xamlRoot, supersedeFrom == null ? "新建单价矩阵规则" : $"版本替代单价规则 #{supersedeFrom.Id}", body, DialogSize.Standard, primaryText: "保存生效", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        if (!decimal.TryParse(priceBox.Text.Trim(), out var unitPrice))
        {
            store.ShowToast("请输入有效单价", "warn");
            return;
        }

        var payload = new
        {
            worker_type = wtCombo.SelectedItem?.ToString() ?? "fulltime",
            job_grade = gradeBox.Text.Trim(),
            difficulty_class = diffBox.Text.Trim(),
            unit_price = unitPrice,
            effective_from = fromBox.Text.Trim(),
            remark = remarkBox.Text.Trim()
        };

        try
        {
            if (supersedeFrom == null)
                await store.Api.WorkbenchPricing.CreatePriceMatrixAsync(payload);
            else
                await store.Api.WorkbenchPricing.SupersedePriceMatrixAsync(supersedeFrom.Id, payload);
            store.ShowToast("单价规则已保存", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync();
        }
        catch (Exception ex) { store.ShowToast($"保存单价规则失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowCreateDifficultyClassDialogAsync(WorkspaceStore store, XamlRoot xamlRoot)
    {
        var p = store.Settings.CurrentPalette;
        var codeBox = new TextBox { Header = "难度代码", PlaceholderText = "例如 S / A / B" };
        var nameBox = new TextBox { Header = "难度名称", PlaceholderText = "例如 精修复杂款" };
        var coeffBox = new TextBox { Header = "难度系数", Text = "1.0" };
        var descBox = new TextBox { Header = "说明" };

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(codeBox);
        body.Children.Add(nameBox);
        body.Children.Add(coeffBox);
        body.Children.Add(descBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "新建难度等级", body, DialogSize.Compact, primaryText: "创建", closeText: "取消");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        decimal.TryParse(coeffBox.Text.Trim(), out var coeff);
        try
        {
            await store.Api.WorkbenchPricing.CreateDifficultyClassAsync(codeBox.Text.Trim(), nameBox.Text.Trim(), coeff <= 0 ? 1m : coeff, descBox.Text.Trim());
            store.ShowToast("难度等级已创建", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync();
        }
        catch (Exception ex) { store.ShowToast($"创建失败：{ex.Message}", "warn"); }
    }

    public static async Task ShowEditProfileDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, AssetWorkbenchProfileDto profile)
    {
        var p = store.Settings.CurrentPalette;
        var noBox = new TextBox { Header = "人员编号", Text = profile.PersonnelNo ?? "" };
        var wtCombo = new ComboBox { Header = "工种", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "fulltime", "parttime" }, SelectedIndex = profile.WorkerType == "parttime" ? 1 : 0 };
        var gradeBox = new TextBox { Header = "职级（用于单价矩阵匹配）", Text = profile.JobGrade };
        var nameBox = new TextBox { Header = "真实姓名", Text = profile.RealName };
        var alipayBox = new TextBox { Header = "收款支付宝账号", Text = profile.AlipayAccount ?? "" };
        var reasonBox = new TextBox { Header = "变更原因", PlaceholderText = "将写入审计日志" };

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(noBox);
        body.Children.Add(wtCombo);
        body.Children.Add(gradeBox);
        body.Children.Add(nameBox);
        body.Children.Add(alipayBox);
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, $"编辑人员定级与档案（UID {profile.UserId}）", body, DialogSize.Standard, primaryText: "保存档案", closeText: "取消", icon: "people");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        try
        {
            await store.Api.WorkbenchAdmin.UpsertProfileAsync(profile.UserId, new
            {
                personnel_no = noBox.Text.Trim(),
                worker_type = wtCombo.SelectedItem?.ToString() ?? "fulltime",
                job_grade = gradeBox.Text.Trim(),
                real_name = nameBox.Text.Trim(),
                alipay_account = alipayBox.Text.Trim(),
                reason = string.IsNullOrWhiteSpace(reasonBox.Text) ? "客户端调整人员定级" : reasonBox.Text.Trim()
            });
            store.ShowToast("人员定级档案已更新", "checkmark");
            _ = store.RefreshActiveSettlementTabAsync();
        }
        catch (Exception ex) { store.ShowToast($"更新档案失败：{ex.Message}", "warn"); }
    }
}
