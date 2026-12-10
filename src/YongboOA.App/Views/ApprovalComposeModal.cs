using System.Globalization;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 发起申请 / 修改重提弹窗：
/// 两步清晰分页（1 申请内容与订单匹配 / 2 收款与凭证），内置 Ctrl+V 一键粘贴截图/文件与 Windows 本地轻量 OCR 解析。
/// </summary>
public static class ApprovalComposeModal
{
    private sealed class ExpenseRowState
    {
        public string Level1 { get; set; } = "管理费用";
        public string Level2 { get; set; } = "办公费用";
        public bool IsManuallySet { get; set; }
        public string? AutoCue { get; set; }
        public bool ShowCategoryPicker { get; set; }
        public string OccurredOn { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
        public string AmountYuan { get; set; } = "";
        public string TaxYuan { get; set; } = "0.00";
        public string InvoiceNo { get; set; } = "";
        public string Description { get; set; } = "";
    }

    private sealed class LinkedOrderState
    {
        public OaFinanceLinkedOrderDto Data { get; set; } = new();
        public bool IsLookingUp { get; set; }
    }

    private sealed record UploadedFileItem(string FileId, string Name, long Size, byte[]? LocalImageBytes = null);

    public static async Task<bool> ShowAsync(
        XamlRoot xamlRoot,
        WorkspaceStore store,
        OaFinanceTemplateDto? initialTemplate = null,
        OaFinanceDocumentDto? resubmitFrom = null)
    {
        var p = store.Settings.CurrentPalette;
        double S(double v) => store.Settings.ScaleUi(v);

        var templates = store.FinancePublishedTemplates.Count > 0
            ? store.FinancePublishedTemplates
            : store.FinanceTemplates;

        var selectedTemplate = initialTemplate
            ?? (resubmitFrom?.Template != null ? templates.FirstOrDefault(t => t.Id == resubmitFrom.Template.Id) ?? resubmitFrom.Template : null)
            ?? templates.FirstOrDefault();

        if (selectedTemplate == null)
        {
            store.ShowToast("请先在「审批管理」中发布模板", "warn");
            return false;
        }

        var currentTpl = selectedTemplate;
        var currentChannel = resubmitFrom?.Channel ?? (currentTpl.Channels?.FirstOrDefault() ?? "bank");
        var reasonText = resubmitFrom?.Reason ?? "";
        var amountYuanText = resubmitFrom is { AmountCents: > 0 }
            ? (resubmitFrom.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture)
            : "";
        var holderText = resubmitFrom?.Holder ?? "";
        var bankText = resubmitFrom?.Bank ?? "";
        var accountText = resubmitFrom?.Account ?? "";
        var sourceNumberText = resubmitFrom?.SourceReference?.Number ?? "";

        var extraValues = new Dictionary<string, string>(StringComparer.Ordinal);
        if (resubmitFrom?.Extra != null)
        {
            foreach (var kv in resubmitFrom.Extra)
                extraValues[kv.Key] = kv.Value.ValueKind == JsonValueKind.String
                    ? (kv.Value.GetString() ?? "")
                    : kv.Value.ToString();
        }

        var (tplDefL1, tplDefL2) = currentTpl.ResolveDefaultCategory();
        var hasExplicitPayCat = (extraValues.TryGetValue("二级科目", out var pL2) && !string.IsNullOrWhiteSpace(pL2))
            || !string.IsNullOrWhiteSpace(resubmitFrom?.L2Category);
        var paymentLevel1 = !string.IsNullOrWhiteSpace(resubmitFrom?.L1Category)
            ? resubmitFrom.L1Category!
            : (extraValues.TryGetValue("一级科目", out var pL1) && !string.IsNullOrWhiteSpace(pL1) ? pL1 : tplDefL1);
        var paymentLevel2 = !string.IsNullOrWhiteSpace(resubmitFrom?.L2Category)
            ? resubmitFrom.L2Category!
            : (!string.IsNullOrWhiteSpace(pL2) ? pL2! : tplDefL2);
        if (FinanceTaxonomy.ResolveLevel1(paymentLevel2) is { } resolvedPayL1)
            paymentLevel1 = resolvedPayL1;
        var paymentCatManual = hasExplicitPayCat;
        string? paymentCatCue = null;
        var showPaymentCategoryPicker = false;

        var expenseRows = new List<ExpenseRowState>();
        if (resubmitFrom?.Items is { Count: > 0 })
        {
            foreach (var it in resubmitFrom.Items)
            {
                var (l1, l2) = FinanceTaxonomy.ParseCategoryPath(it.Category, it.L1Category, it.L2Category);
                expenseRows.Add(new ExpenseRowState
                {
                    Level1 = string.IsNullOrWhiteSpace(l1) ? tplDefL1 : l1,
                    Level2 = string.IsNullOrWhiteSpace(l2) ? tplDefL2 : l2,
                    IsManuallySet = true,
                    OccurredOn = string.IsNullOrWhiteSpace(it.OccurredOn) ? DateTime.Today.ToString("yyyy-MM-dd") : it.OccurredOn,
                    AmountYuan = (it.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                    TaxYuan = (it.TaxCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                    InvoiceNo = it.InvoiceNo ?? "",
                    Description = it.Description ?? ""
                });
            }
        }
        else
        {
            expenseRows.Add(new ExpenseRowState { Level1 = tplDefL1, Level2 = tplDefL2 });
        }

        // 关联订单状态（从重提单据恢复，或按模板配置默认开启）
        var linkedOrders = (resubmitFrom?.GetEffectiveLinkedOrders() ?? [])
            .Select(o => new LinkedOrderState { Data = o, IsLookingUp = false })
            .ToList();
        var showOrderSection = currentTpl.EffectiveOrderLinkMode != "none" || linkedOrders.Count > 0;
        var orderInputDraft = "";

        var uploadedFiles = (resubmitFrom?.Files ?? [])
            .Select((id, idx) => new UploadedFileItem(id, $"历史附件 {idx + 1}", 0))
            .ToList();

        // 本地 OCR 识别结果待确认状态
        ApprovalTextParser.OcrParseResult? pendingOcr = null;
        var ocrBusy = false;

        var isResubmit = resubmitFrom != null;
        var submitSucceeded = false;
        var activeStep = 0; // 0=申请内容, 1=收款与附件

        long ComputeTotalCents() =>
            currentTpl.IsReimbursement
                ? expenseRows.Sum(r => ParseYuanToCents(r.AmountYuan))
                : ParseYuanToCents(amountYuanText);

        var outer = new StackPanel { Spacing = 10, Width = 680, AllowDrop = true };

        // 错误提示条
        var errorBanner = new Border
        {
            Visibility = Visibility.Collapsed,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 12, 8),
            Background = UiHelpers.Brush(26, 224, 49, 49),
            BorderBrush = UiHelpers.Brush(p.Bad),
            BorderThickness = new Thickness(1)
        };
        var errorText = new TextBlock { FontSize = S(12), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorText;

        void ShowError(string? msg)
        {
            errorBanner.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
            errorText.Text = msg ?? "";
        }

        // OCR 智能识别结果条（仅在粘贴/识别到内容时出现，不打扰常态界面）
        var ocrBannerHost = new Grid { Visibility = Visibility.Collapsed };

        // 顶部两步切换条 + 右侧轻量「粘贴识别」快捷按钮
        var topRow = new Grid { ColumnSpacing = 8 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var stepBar = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(4),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1)
        };
        var stepGrid = new Grid { ColumnSpacing = 4 };
        stepGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stepGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stepBar.Child = stepGrid;
        topRow.Children.Add(stepBar);

        var stepContentHost = new Grid { MinHeight = 360 };

        // 底部常驻摘要条（合计金额 + 财务大写 + 审批流预览）
        var summaryTotalTb = new TextBlock { FontFamily = FontCatalog.MonospaceFont, FontSize = S(13.5), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.AccentFg) };
        var summaryUpperTb = new TextBlock { FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) };
        var summaryRouteTb = new TextBlock { FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Sub), TextTrimming = TextTrimming.CharacterEllipsis };

        var bottomBarInner = new StackPanel { Spacing = 4 };
        var sumTopLine = new Grid();
        sumTopLine.Children.Add(summaryTotalTb);
        summaryUpperTb.HorizontalAlignment = HorizontalAlignment.Right;
        summaryUpperTb.VerticalAlignment = VerticalAlignment.Center;
        sumTopLine.Children.Add(summaryUpperTb);
        bottomBarInner.Children.Add(sumTopLine);
        bottomBarInner.Children.Add(summaryRouteTb);
        var bottomBar = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 10),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = bottomBarInner
        };

        CancellationTokenSource? routeCts = null;
        void UpdateFooterSummary(bool fetchRoute = true)
        {
            var cents = ComputeTotalCents();
            var matchedOrderCents = linkedOrders.Where(o => o.Data.Matched && o.Data.OrderAmountCents is > 0).Sum(o => o.Data.OrderAmountCents!.Value);
            summaryTotalTb.Text = matchedOrderCents > 0
                ? $"申请总额：¥{cents / 100m:N2}  （关联订单合计 ¥{matchedOrderCents / 100m:N2}）"
                : $"申请总额：¥{cents / 100m:N2}";
            summaryUpperTb.Text = FinanceTaxonomy.ToChineseRmbUpper(cents);
            if (!fetchRoute) return;

            routeCts?.Cancel();
            routeCts = new CancellationTokenSource();
            var ct = routeCts.Token;
            summaryRouteTb.Text = "审批流：计算中...";

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(220, ct);
                    var preview = await store.Api.Finance.PreviewRouteAsync(currentTpl.Id, Math.Max(100, cents), resubmitFrom?.Id, ct);
                    if (ct.IsCancellationRequested) return;
                    var parts = new List<string> { "发起人" };
                    if (preview?.Steps is { Count: > 0 })
                    {
                        foreach (var st in preview.Steps)
                        {
                            var names = st.Approvers is { Count: > 0 }
                                ? string.Join("/", st.Approvers.Select(a => a.Name))
                                : (string.IsNullOrWhiteSpace(st.Name) ? "审批人" : st.Name!);
                            parts.Add(names);
                        }
                    }
                    else if (preview?.RouteNodes is { Count: > 0 })
                    {
                        parts.AddRange(preview.RouteNodes.Select(r => r.Name ?? $"#{r.Id}"));
                    }
                    parts.Add("财务打款");
                    summaryRouteTb.DispatcherQueue.TryEnqueue(() =>
                    {
                        if (!ct.IsCancellationRequested)
                            summaryRouteTb.Text = "审批流：" + string.Join(" → ", parts);
                    });
                }
                catch
                {
                    if (!ct.IsCancellationRequested)
                        summaryRouteTb.DispatcherQueue.TryEnqueue(() => summaryRouteTb.Text = "审批流：按模板流程流转");
                }
            }, ct);
        }

        // 前置声明，供互调
        Action renderStepAction = () => { };

        async Task AddAndMatchOrdersAsync(IEnumerable<string> rawOrderNos)
        {
            var existing = linkedOrders.Select(o => o.Data.OnlineOrderNo).ToHashSet(StringComparer.Ordinal);
            var pending = rawOrderNos.Select(n => n.Trim()).Where(n => n.Length > 0 && existing.Add(n))
                .Select(n => new LinkedOrderState { Data = new() { OnlineOrderNo = n }, IsLookingUp = true }).ToList();
            if (pending.Count == 0) return;
            if (linkedOrders.Count + pending.Count > 50) { ShowError("每张单据最多关联 50 笔订单"); return; }
            linkedOrders.AddRange(pending);
            showOrderSection = true;
            renderStepAction();
            try
            {
                var result = await store.Api.Finance.LookupOrdersAsync(pending.Select(s => s.Data.OnlineOrderNo));
                var matches = result.ToDictionary(order => order.OnlineOrderNo, StringComparer.Ordinal);
                foreach (var item in pending)
                    if (matches.TryGetValue(item.Data.OnlineOrderNo, out var order)) item.Data = order;
                var shops = linkedOrders.Where(item => item.Data.Matched).Select(item => item.Data.ShopName)
                    .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToList();
                var shopField = currentTpl.GetEffectiveFieldDefinitions().FirstOrDefault(field => field.Name.Contains("店铺", StringComparison.Ordinal));
                if (shops.Count == 1 && shopField != null && !extraValues.ContainsKey(shopField.Name)) extraValues[shopField.Name] = shops[0]!;
            }
            catch (Exception ex)
            {
                foreach (var item in pending) linkedOrders.Remove(item);
                ShowError($"订单核验失败：{ex.Message}");
            }
            finally
            {
                foreach (var item in pending) item.IsLookingUp = false;
                renderStepAction();
                UpdateFooterSummary(fetchRoute: false);
            }
        }

        // --- OCR 识别结果渲染与一键回填 ---
        void RenderOcrBanner()
        {
            ocrBannerHost.Children.Clear();
            if (!ocrBusy && (pendingOcr == null || !pendingOcr.HasAnyMatch))
            {
                ocrBannerHost.Visibility = Visibility.Collapsed;
                return;
            }

            ocrBannerHost.Visibility = Visibility.Visible;
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (ocrBusy)
            {
                grid.Children.Add(new TextBlock
                {
                    Text = "本地 OCR 识别中...",
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Sub),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else if (pendingOcr != null)
            {
                var summary = pendingOcr.BuildPreviewSummary();
                var textStack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
                textStack.Children.Add(new TextBlock
                {
                    Text = $"本地识别：{summary}",
                    FontSize = S(12),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.AccentFg),
                    TextWrapping = TextWrapping.Wrap
                });
                grid.Children.Add(textStack);

                var actRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                actRow.Children.Add(UiHelpers.PrimaryButton("一键填入", p, S(11.5), async () =>
                {
                    var res = pendingOcr;
                    pendingOcr = null;
                    RenderOcrBanner();
                    if (res == null) return;

                    var filled = new List<string>();
                    if (res.AmountYuan.HasValue)
                    {
                        var amtStr = res.AmountYuan.Value.ToString("0.00", CultureInfo.InvariantCulture);
                        if (currentTpl.IsReimbursement)
                        {
                            var emptyRow = expenseRows.FirstOrDefault(r => ParseYuanToCents(r.AmountYuan) <= 0);
                            if (emptyRow != null)
                                emptyRow.AmountYuan = amtStr;
                            else
                                expenseRows.Add(new ExpenseRowState { AmountYuan = amtStr, OccurredOn = res.OccurredDate ?? DateTime.Today.ToString("yyyy-MM-dd") });
                        }
                        else if (ParseYuanToCents(amountYuanText) <= 0)
                        {
                            amountYuanText = amtStr;
                        }
                        filled.Add("金额");
                    }

                    if (!string.IsNullOrWhiteSpace(res.OccurredDate) && currentTpl.IsReimbursement && expenseRows.Count > 0)
                    {
                        expenseRows[0].OccurredOn = res.OccurredDate!;
                    }

                    if (!string.IsNullOrWhiteSpace(res.InvoiceNo) && currentTpl.IsReimbursement && expenseRows.Count > 0 &&
                        string.IsNullOrWhiteSpace(expenseRows[0].InvoiceNo))
                    {
                        expenseRows[0].InvoiceNo = res.InvoiceNo!;
                        filled.Add("发票号");
                    }

                    if (!string.IsNullOrWhiteSpace(res.HolderName) && string.IsNullOrWhiteSpace(holderText))
                    {
                        holderText = res.HolderName!;
                        filled.Add("户名");
                    }
                    if (!string.IsNullOrWhiteSpace(res.BankName) && string.IsNullOrWhiteSpace(bankText))
                    {
                        bankText = res.BankName!;
                        filled.Add("开户行");
                    }
                    if (!string.IsNullOrWhiteSpace(res.BankCardOrAccount) && string.IsNullOrWhiteSpace(accountText))
                    {
                        accountText = res.BankCardOrAccount!;
                        filled.Add("账号");
                    }

                    if (res.OrderNumbers.Count > 0)
                    {
                        filled.Add($"{res.OrderNumbers.Count} 条订单");
                        await AddAndMatchOrdersAsync(res.OrderNumbers);
                    }

                    renderStepAction();
                    UpdateFooterSummary();
                    if (filled.Count > 0)
                        store.ShowToast($"已填入：{string.Join("、", filled)}", "checkmark");
                }));
                actRow.Children.Add(UiHelpers.QuietButton("忽略", p, S(11), false, () =>
                {
                    pendingOcr = null;
                    RenderOcrBanner();
                }));
                Grid.SetColumn(actRow, 1);
                grid.Children.Add(actRow);
            }

            ocrBannerHost.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 8, 12, 8),
                Background = UiHelpers.Brush(p.AccentSoft),
                BorderBrush = UiHelpers.Brush(p.Accent),
                BorderThickness = new Thickness(1),
                Child = grid
            });
        }

        async Task RunLocalOcrOnImageAsync(byte[] imageBytes)
        {
            if (!LocalOcrHelper.IsAvailable) return;
            ocrBusy = true;
            RenderOcrBanner();
            try
            {
                var parsed = await LocalOcrHelper.RecognizeImageBytesAsync(imageBytes);
                if (parsed.HasAnyMatch)
                    pendingOcr = parsed;
            }
            finally
            {
                ocrBusy = false;
                RenderOcrBanner();
            }
        }

        async Task UploadAndOptionallyOcrAsync(string fileName, byte[] bytes, string contentType, bool isImage, bool runOcr)
        {
            if (uploadedFiles.Count >= 15) { ShowError("最多上传 15 个附件"); return; }
            if (bytes.Length > 10 * 1024 * 1024) { ShowError($"「{fileName}」超过 10MB"); return; }

            var ocrTask = (runOcr && isImage) ? RunLocalOcrOnImageAsync(bytes) : Task.CompletedTask;
            try
            {
                var up = await store.Api.Finance.UploadFileAsync(fileName, bytes, contentType);
                if (up != null && !string.IsNullOrWhiteSpace(up.Id))
                {
                    uploadedFiles.Add(new UploadedFileItem(up.Id, fileName, bytes.Length, isImage ? bytes : null));
                    renderStepAction();
                }
            }
            catch (Exception ex)
            {
                ShowError($"上传失败：{ex.Message}");
            }
            await ocrTask;
        }

        async Task HandleClipboardPasteAsync(bool allowTextParse)
        {
            ShowError(null);
            var payload = await LocalOcrHelper.ReadClipboardAsync();
            if (payload.Files.Count > 0)
            {
                var firstImage = true;
                foreach (var f in payload.Files)
                {
                    await UploadAndOptionallyOcrAsync(f.FileName, f.Bytes, f.ContentType, f.IsImage, runOcr: f.IsImage && firstImage);
                    if (f.IsImage) firstImage = false;
                }
                store.ShowToast($"已粘贴 {payload.Files.Count} 个附件", "checkmark");
                return;
            }

            if (allowTextParse && !string.IsNullOrWhiteSpace(payload.PlainText))
            {
                var parsed = ApprovalTextParser.ParseOcrText(payload.PlainText);
                if (parsed.HasAnyMatch)
                {
                    pendingOcr = parsed;
                    RenderOcrBanner();
                }
                else
                {
                    store.ShowToast("剪贴板中未检测到截图、文件或可识别字段", "info");
                }
            }
            else if (allowTextParse)
            {
                store.ShowToast("请先截图或复制文件后再粘贴", "info");
            }
        }

        async Task PickAndScanFilesAsync(bool imagesPreferred = false)
        {
            if (uploadedFiles.Count >= 15) { ShowError("最多上传 15 个附件"); return; }
            try
            {
                var picker = new FileOpenPicker();
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentApp.MainWindow));
                if (imagesPreferred)
                {
                    picker.FileTypeFilter.Add(".png");
                    picker.FileTypeFilter.Add(".jpg");
                    picker.FileTypeFilter.Add(".jpeg");
                    picker.FileTypeFilter.Add(".webp");
                    picker.FileTypeFilter.Add(".bmp");
                    picker.FileTypeFilter.Add("*");
                }
                else
                {
                    picker.FileTypeFilter.Add("*");
                }
                var files = await picker.PickMultipleFilesAsync();
                if (files == null || files.Count == 0) return;
                var ranOcr = false;
                foreach (var sf in files)
                {
                    if (uploadedFiles.Count >= 15) break;
                    var bytes = await File.ReadAllBytesAsync(sf.Path);
                    var isImg = LocalOcrHelper.IsImageFileName(sf.Name);
                    await UploadAndOptionallyOcrAsync(
                        sf.Name,
                        bytes,
                        string.IsNullOrWhiteSpace(sf.ContentType) ? LocalOcrHelper.GuessContentType(sf.Name) : sf.ContentType,
                        isImg,
                        runOcr: isImg && !ranOcr);
                    if (isImg) ranOcr = true;
                }
            }
            catch (Exception ex) { ShowError($"上传失败：{ex.Message}"); }
        }

        // 右上角显式快捷按钮（随时选图识别发票/截图，或直接粘贴剪贴板截图）
        var quickOcrRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Stretch };
        var pickInvoiceBtn = UiHelpers.QuietButton("识别发票/截图", p, S(11.5), false, () => _ = PickAndScanFilesAsync(imagesPreferred: true));
        pickInvoiceBtn.VerticalAlignment = VerticalAlignment.Stretch;
        ToolTipService.SetToolTip(pickInvoiceBtn, "选择发票图片或订单截图，自动上传并提取金额、发票号、订单号与收款信息");
        var quickPasteBtn = UiHelpers.QuietButton("粘贴截图", p, S(11.5), false, () => _ = HandleClipboardPasteAsync(allowTextParse: true));
        quickPasteBtn.VerticalAlignment = VerticalAlignment.Stretch;
        ToolTipService.SetToolTip(quickPasteBtn, "支持 Ctrl+V 直接粘贴剪贴板截图或订单号文本");
        quickOcrRow.Children.Add(pickInvoiceBtn);
        quickOcrRow.Children.Add(quickPasteBtn);
        Grid.SetColumn(quickOcrRow, 1);
        topRow.Children.Add(quickOcrRow);

        void RenderStep()
        {
            stepGrid.Children.Clear();
            var step1Sub = linkedOrders.Count > 0
                ? $"{linkedOrders.Count} 单已关联"
                : (currentTpl.IsReimbursement ? $"{expenseRows.Count} 条明细" : currentTpl.NormalizedType);
            var tabs = new[]
            {
                ("1", "申请内容", step1Sub),
                ("2", "收款与附件", uploadedFiles.Count > 0 ? $"{uploadedFiles.Count} 个附件" : "选账户/传凭证")
            };
            for (var i = 0; i < tabs.Length; i++)
            {
                var idx = i;
                var on = activeStep == idx;
                var (num, title, sub) = tabs[idx];
                var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center };
                inner.Children.Add(new Border
                {
                    Width = 20,
                    Height = 20,
                    CornerRadius = new CornerRadius(10),
                    Background = on ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.Card),
                    Child = new TextBlock
                    {
                        Text = num,
                        FontSize = S(11),
                        FontWeight = FontWeights.Bold,
                        Foreground = on ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(p.Muted),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
                inner.Children.Add(new TextBlock
                {
                    Text = title,
                    FontSize = S(12.5),
                    FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = on ? UiHelpers.Brush(p.Fg) : UiHelpers.Brush(p.Sub),
                    VerticalAlignment = VerticalAlignment.Center
                });
                inner.Children.Add(new TextBlock
                {
                    Text = sub,
                    FontSize = S(11),
                    Foreground = on ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Muted),
                    VerticalAlignment = VerticalAlignment.Center
                });

                var btn = new Button
                {
                    Content = inner,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 7, 8, 7),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(0),
                    Background = on ? UiHelpers.Brush(p.Card) : new SolidColorBrush(Colors.Transparent)
                };
                if (on)
                    UiHelpers.ApplyButtonVisualStates(btn, UiHelpers.Brush(p.Card), UiHelpers.Brush(p.Card));
                else
                    UiHelpers.ApplySurfaceHover(btn, p, active: false, transparentWhenIdle: true);
                btn.Click += (_, _) => { activeStep = idx; RenderStep(); };
                Grid.SetColumn(btn, idx);
                stepGrid.Children.Add(btn);
            }

            stepContentHost.Children.Clear();
            stepContentHost.Children.Add(activeStep == 0 ? BuildStepContent() : BuildStepPayAndFiles());
        }
        renderStepAction = RenderStep;

        // --- 步骤 1：申请内容、明细与关联订单 ---
        UIElement BuildStepContent()
        {
            var sp = new StackPanel { Spacing = 14, Padding = new Thickness(4, 4, 12, 8) };

            if (!isResubmit && templates.Count > 1)
            {
                var tplCombo = new ComboBox { Header = "审批类型", HorizontalAlignment = HorizontalAlignment.Stretch };
                foreach (var t in templates) tplCombo.Items.Add(new ComboBoxItem { Content = t.Name, Tag = t });
                tplCombo.SelectedIndex = Math.Max(0, templates.FindIndex(t => t.Id == currentTpl.Id));
                tplCombo.SelectionChanged += (_, _) =>
                {
                    if (tplCombo.SelectedItem is ComboBoxItem ci && ci.Tag is OaFinanceTemplateDto t && t.Id != currentTpl.Id)
                    {
                        currentTpl = t;
                        if (t.Channels is { Count: > 0 } && !t.Channels.Contains(currentChannel))
                            currentChannel = t.Channels[0];
                        var (newL1, newL2) = currentTpl.ResolveDefaultCategory();
                        if (!paymentCatManual)
                        {
                            paymentLevel1 = newL1;
                            paymentLevel2 = newL2;
                            paymentCatCue = null;
                        }
                        foreach (var r in expenseRows.Where(x => !x.IsManuallySet))
                        {
                            r.Level1 = newL1;
                            r.Level2 = newL2;
                            r.AutoCue = null;
                        }
                        showOrderSection = currentTpl.EffectiveOrderLinkMode != "none" || linkedOrders.Count > 0;
                        RenderStep();
                        UpdateFooterSummary();
                    }
                };
                sp.Children.Add(tplCombo);
            }

            Action? refreshPayMappingLabel = null;
            var reasonBox = new TextBox
            {
                Header = "申请事由",
                PlaceholderText = "简述本次申请的用途（如：采购打包胶带、顺丰寄样品、头程货代费）",
                Text = reasonText,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 52
            };
            reasonBox.TextChanged += (_, _) =>
            {
                reasonText = reasonBox.Text;
                if (!currentTpl.IsReimbursement && !paymentCatManual)
                {
                    var (defL1, defL2) = currentTpl.ResolveDefaultCategory();
                    var inf = FinanceTaxonomy.InferFromBusinessText(reasonText, defL1, defL2);
                    paymentLevel1 = inf.Level1;
                    paymentLevel2 = inf.Level2;
                    paymentCatCue = inf.AutoMatched ? inf.MatchedCue : null;
                    refreshPayMappingLabel?.Invoke();
                }
            };
            sp.Children.Add(reasonBox);

            // === 关联订单号匹配区（始终可触达：模板开启时直接展开，未开启时提供一键展开入口）===
            var linkMode = currentTpl.EffectiveOrderLinkMode;
            if (showOrderSection)
            {
                var ordWrap = new StackPanel { Spacing = 8 };
                var ordHead = new Grid();
                var ordTitleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                ordTitleRow.Children.Add(new TextBlock { Text = "搜索并关联订单", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
                ordTitleRow.Children.Add(UiHelpers.AnchorPill(linkMode == "required" ? "必填" : "自动核对店铺与实付金额", p, S(10.5)));
                ordHead.Children.Add(ordTitleRow);
                ordWrap.Children.Add(ordHead);

                var inputRow = new Grid { ColumnSpacing = 8 };
                inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var ordInput = new TextBox
                {
                    PlaceholderText = "输入或粘贴网店订单号（支持天猫/淘宝/拼多多/抖音/亚马逊，回车搜索）",
                    Text = orderInputDraft
                };
                ordInput.TextChanged += (_, _) => orderInputDraft = ordInput.Text;

                async Task TriggerOrderMatchAsync()
                {
                    var nos = ApprovalTextParser.ExtractOrderNumbers(orderInputDraft, allowPlainTokens: true);
                    if (nos.Count == 0) return;
                    orderInputDraft = "";
                    ordInput.Text = "";
                    await AddAndMatchOrdersAsync(nos);
                }

                ordInput.KeyDown += (_, e) =>
                {
                    if (e.Key == VirtualKey.Enter)
                    {
                        e.Handled = true;
                        _ = TriggerOrderMatchAsync();
                    }
                };
                inputRow.Children.Add(ordInput);

                var matchBtn = UiHelpers.QuietButton("搜索订单", p, S(11.5), false, () => _ = TriggerOrderMatchAsync());
                Grid.SetColumn(matchBtn, 1);
                inputRow.Children.Add(matchBtn);
                ordWrap.Children.Add(inputRow);

                // 已关联的订单核验卡片列表
                for (var i = 0; i < linkedOrders.Count; i++)
                {
                    var idx = i;
                    var item = linkedOrders[idx];
                    var d = item.Data;

                    var row = new Grid { ColumnSpacing = 8 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var left = new StackPanel { Spacing = 2 };
                    var topLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    topLine.Children.Add(new TextBlock
                    {
                        Text = d.OnlineOrderNo,
                        FontFamily = FontCatalog.MonospaceFont,
                        FontSize = S(12),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(p.Fg),
                        VerticalAlignment = VerticalAlignment.Center
                    });

                    if (item.IsLookingUp)
                    {
                        topLine.Children.Add(new TextBlock { Text = "匹配中...", FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center });
                    }
                    else if (d.Matched)
                    {
                        topLine.Children.Add(UiHelpers.TonePill("已命中", p.Good, S(10)));
                        if (d.IsBrush)
                            topLine.Children.Add(UiHelpers.TonePill("刷单", p.Gold, S(10)));
                    }
                    else
                    {
                        topLine.Children.Add(UiHelpers.TonePill(d.Ambiguous ? "匹配多笔，请核对单号" : "未查到", p.Muted, S(10)));
                    }

                    var dupNo = d.EffectiveDuplicateDocNo;
                    if (!string.IsNullOrWhiteSpace(dupNo))
                        topLine.Children.Add(UiHelpers.TonePill($"已关联 {dupNo}", p.Bad, S(10)));
                    else if (d.DuplicateRisk)
                        topLine.Children.Add(UiHelpers.TonePill("已有单据关联", p.Bad, S(10)));

                    left.Children.Add(topLine);

                    if (d.Matched)
                    {
                        var metaParts = new List<string>();
                        if (!string.IsNullOrWhiteSpace(d.ShopName)) metaParts.Add(d.ShopName!);
                        if (!string.IsNullOrWhiteSpace(d.Platform)) metaParts.Add(d.Platform!);
                        if (d.OrderAmountCents is > 0) metaParts.Add($"实付 ¥{d.OrderAmountCents.Value / 100m:N2}");
                        if (!string.IsNullOrWhiteSpace(d.OrderTime)) metaParts.Add(d.OrderTime!.Length >= 10 ? d.OrderTime[..10] : d.OrderTime);
                        left.Children.Add(new TextBlock
                        {
                            Text = string.Join(" · ", metaParts),
                            FontSize = S(11),
                            Foreground = UiHelpers.Brush(p.Sub)
                        });
                    }
                    row.Children.Add(left);

                    var rmBtn = UiHelpers.QuietButton("移除", p, S(10.5), false, () =>
                    {
                        linkedOrders.RemoveAt(idx);
                        RenderStep();
                        UpdateFooterSummary(fetchRoute: false);
                    });
                    rmBtn.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(rmBtn, 1);
                    row.Children.Add(rmBtn);

                    ordWrap.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 6, 10, 6),
                        Background = UiHelpers.Brush(p.Card),
                        BorderBrush = d.DuplicateRisk || !string.IsNullOrWhiteSpace(d.DuplicateDocNo) ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1),
                        Child = row
                    });
                }

                sp.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 10, 12, 10),
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = ordWrap
                });
            }
            else
            {
                var ordToggleBar = new Grid { ColumnSpacing = 8 };
                ordToggleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                ordToggleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ordToggleBar.Children.Add(new TextBlock
                {
                    Text = "支持直接搜索网店订单号，或按 Ctrl+V 粘贴发票/订单截图自动识别填写",
                    FontSize = S(11.5),
                    Foreground = UiHelpers.Brush(p.Muted),
                    VerticalAlignment = VerticalAlignment.Center
                });
                var openOrdBtn = UiHelpers.QuietButton("+ 搜索关联订单", p, S(11), false, () =>
                {
                    showOrderSection = true;
                    RenderStep();
                });
                Grid.SetColumn(openOrdBtn, 1);
                ordToggleBar.Children.Add(openOrdBtn);
                sp.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(12, 7, 10, 7),
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = ordToggleBar
                });
            }
            // 金额与科目
            if (currentTpl.IsReimbursement)
            {
                var expHead = new Grid();
                expHead.Children.Add(new TextBlock { Text = "费用明细", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
                var addBtn = UiHelpers.QuietButton("+ 加一条", p, S(11.5), false, () =>
                {
                    var (defL1, defL2) = currentTpl.ResolveDefaultCategory();
                    var last = expenseRows.LastOrDefault();
                    expenseRows.Add(new ExpenseRowState { Level1 = last?.Level1 ?? defL1, Level2 = last?.Level2 ?? defL2 });
                    RenderStep();
                });
                addBtn.HorizontalAlignment = HorizontalAlignment.Right;
                expHead.Children.Add(addBtn);
                sp.Children.Add(expHead);

                for (var i = 0; i < expenseRows.Count; i++)
                {
                    var idx = i;
                    var rowState = expenseRows[idx];
                    var cardStack = new StackPanel { Spacing = 8 };

                    // 第 1 行：普通员工最先填写业务用途 + 金额 + 日期（说人话，不逼着背财务科目）
                    var topGrid = new Grid { ColumnSpacing = 8 };
                    topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
                    topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
                    topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });
                    topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var mapTextTb = new TextBlock
                    {
                        FontSize = S(11.5),
                        Foreground = UiHelpers.Brush(p.Sub),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    var mapBadgeTb = new TextBlock
                    {
                        FontSize = S(10.5),
                        Foreground = UiHelpers.Brush(p.AccentFg),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    void RefreshRowMapText()
                    {
                        mapTextTb.Text = $"费用分类：{rowState.Level1} · {rowState.Level2}";
                        mapBadgeTb.Text = rowState.IsManuallySet
                            ? "已修改"
                            : (!string.IsNullOrWhiteSpace(rowState.AutoCue) ? "自动匹配" : "默认");
                    }
                    RefreshRowMapText();

                    var descBox = new TextBox { PlaceholderText = "消费内容（如：打包胶带 / 高铁票 / 寄样品）", Text = rowState.Description };
                    descBox.TextChanged += (_, _) =>
                    {
                        rowState.Description = descBox.Text;
                        if (!rowState.IsManuallySet)
                        {
                            var (dL1, dL2) = currentTpl.ResolveDefaultCategory();
                            var inf = FinanceTaxonomy.InferFromBusinessText(rowState.Description, dL1, dL2);
                            rowState.Level1 = inf.Level1;
                            rowState.Level2 = inf.Level2;
                            rowState.AutoCue = inf.AutoMatched ? inf.MatchedCue : null;
                            RefreshRowMapText();
                        }
                    };
                    topGrid.Children.Add(descBox);

                    var amtBox = new TextBox { PlaceholderText = "金额(元)", Text = rowState.AmountYuan, FontFamily = FontCatalog.MonospaceFont };
                    amtBox.TextChanged += (_, _) => { rowState.AmountYuan = amtBox.Text; UpdateFooterSummary(); };
                    Grid.SetColumn(amtBox, 1);
                    topGrid.Children.Add(amtBox);

                    var datePicker = UiHelpers.CreateDatePicker(
                        rowState.OccurredOn,
                        p,
                        placeholder: "选择发生日期",
                        defaultToToday: true,
                        onChanged: d => rowState.OccurredOn = d);
                    Grid.SetColumn(datePicker, 2);
                    topGrid.Children.Add(datePicker);

                    if (expenseRows.Count > 1)
                    {
                        var rmBtn = UiHelpers.QuietButton("删", p, S(11), false, () => { expenseRows.RemoveAt(idx); RenderStep(); UpdateFooterSummary(); });
                        Grid.SetColumn(rmBtn, 3);
                        topGrid.Children.Add(rmBtn);
                    }
                    cardStack.Children.Add(topGrid);

                    // 第 2 行：发票号（选填，识别发票自动填入）+ 费用分类自动匹配条
                    var invAndMapRow = new Grid { ColumnSpacing = 8 };
                    invAndMapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
                    invAndMapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
                    invAndMapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var invBox = new TextBox
                    {
                        PlaceholderText = "发票号（选填，识别发票自动填入）",
                        Text = rowState.InvoiceNo,
                        FontFamily = FontCatalog.MonospaceFont
                    };
                    invBox.TextChanged += (_, _) => rowState.InvoiceNo = invBox.Text;
                    invAndMapRow.Children.Add(invBox);

                    var mapLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                    mapLeft.Children.Add(mapTextTb);
                    mapLeft.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(7, 1, 7, 1),
                        Background = UiHelpers.Brush(p.AccentSoft),
                        Child = mapBadgeTb
                    });
                    Grid.SetColumn(mapLeft, 1);
                    invAndMapRow.Children.Add(mapLeft);

                    var toggleRowCatBtn = UiHelpers.QuietButton(rowState.ShowCategoryPicker ? "收起" : "更改", p, S(10.5), rowState.ShowCategoryPicker, () =>
                    {
                        rowState.ShowCategoryPicker = !rowState.ShowCategoryPicker;
                        RenderStep();
                    });
                    Grid.SetColumn(toggleRowCatBtn, 2);
                    invAndMapRow.Children.Add(toggleRowCatBtn);
                    cardStack.Children.Add(invAndMapRow);

                    if (rowState.ShowCategoryPicker)
                    {
                        var catPickGrid = new Grid { ColumnSpacing = 8 };
                        catPickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        catPickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });

                        var l1Combo = new ComboBox { PlaceholderText = "费用大类", HorizontalAlignment = HorizontalAlignment.Stretch };
                        foreach (var l1 in FinanceTaxonomy.Level1Names) l1Combo.Items.Add(l1);
                        l1Combo.SelectedItem = FinanceTaxonomy.Level1Names.Contains(rowState.Level1) ? rowState.Level1 : FinanceTaxonomy.Level1Names[0];
                        catPickGrid.Children.Add(l1Combo);

                        var l2Combo = new ComboBox { PlaceholderText = "具体分类", HorizontalAlignment = HorizontalAlignment.Stretch };
                        var initPicker = true;
                        void FillL2(string selL1, string? prefL2)
                        {
                            l2Combo.Items.Clear();
                            var items = FinanceTaxonomy.GetLevel2ByLevel1(selL1);
                            foreach (var l2 in items) l2Combo.Items.Add(l2);
                            var pick = prefL2 != null && items.Contains(prefL2) ? prefL2 : items[0];
                            l2Combo.SelectedItem = pick;
                            rowState.Level1 = selL1;
                            rowState.Level2 = pick;
                            RefreshRowMapText();
                        }
                        FillL2(l1Combo.SelectedItem?.ToString() ?? "管理费用", rowState.Level2);
                        initPicker = false;
                        l1Combo.SelectionChanged += (_, _) =>
                        {
                            if (initPicker) return;
                            if (l1Combo.SelectedItem is string s) { rowState.IsManuallySet = true; FillL2(s, null); }
                        };
                        l2Combo.SelectionChanged += (_, _) =>
                        {
                            if (initPicker) return;
                            if (l2Combo.SelectedItem is string s)
                            {
                                rowState.IsManuallySet = true;
                                rowState.Level2 = s;
                                if (FinanceTaxonomy.ResolveLevel1(s) is { } locked) rowState.Level1 = locked;
                                RefreshRowMapText();
                            }
                        };
                        Grid.SetColumn(l2Combo, 1);
                        catPickGrid.Children.Add(l2Combo);
                        cardStack.Children.Add(catPickGrid);
                    }

                    sp.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(10, 9, 10, 9),
                        Background = UiHelpers.Brush(p.Feed),
                        Child = cardStack
                    });
                }
            }
            else
            {
                var payGrid = new Grid { ColumnSpacing = 10 };
                payGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                payGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var amtBox = new TextBox { Header = "付款金额（元）", PlaceholderText = "如 16633.70", Text = amountYuanText, FontFamily = FontCatalog.MonospaceFont };
                amtBox.TextChanged += (_, _) => { amountYuanText = amtBox.Text; UpdateFooterSummary(); };
                payGrid.Children.Add(amtBox);

                var refBox = new TextBox { Header = "采购 / 合同单号（选填）", PlaceholderText = "采购单号或合同号", Text = sourceNumberText };
                refBox.TextChanged += (_, _) => sourceNumberText = refBox.Text;
                Grid.SetColumn(refBox, 1);
                payGrid.Children.Add(refBox);
                sp.Children.Add(payGrid);

                // 财务核算科目映射条（默认按模板/事由自动映射，按需展开精细调整）
                var payMapCard = new StackPanel { Spacing = 8 };
                var payMapBar = new Grid { ColumnSpacing = 8 };
                payMapBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                payMapBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var payMapText = new TextBlock { FontSize = S(12), Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center };
                var payMapTag = new TextBlock { FontSize = S(10.5), Foreground = UiHelpers.Brush(p.AccentFg), VerticalAlignment = VerticalAlignment.Center };
                refreshPayMappingLabel = () =>
                {
                    payMapText.Text = $"费用分类：{paymentLevel1} · {paymentLevel2}";
                    payMapTag.Text = paymentCatManual
                        ? "已修改"
                        : (!string.IsNullOrWhiteSpace(paymentCatCue) ? "自动匹配" : "默认");
                };
                refreshPayMappingLabel();

                var payMapLeft = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
                payMapLeft.Children.Add(payMapText);
                payMapLeft.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(7, 1.5, 7, 1.5),
                    Background = UiHelpers.Brush(p.AccentSoft),
                    Child = payMapTag
                });
                payMapBar.Children.Add(payMapLeft);

                var togglePayCatBtn = UiHelpers.QuietButton(showPaymentCategoryPicker ? "收起" : "更改", p, S(11), showPaymentCategoryPicker, () =>
                {
                    showPaymentCategoryPicker = !showPaymentCategoryPicker;
                    RenderStep();
                });
                Grid.SetColumn(togglePayCatBtn, 1);
                payMapBar.Children.Add(togglePayCatBtn);
                payMapCard.Children.Add(payMapBar);

                if (showPaymentCategoryPicker)
                {
                    var catGrid = new Grid { ColumnSpacing = 10 };
                    catGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    catGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });

                    var payL1Combo = new ComboBox { Header = "费用大类", HorizontalAlignment = HorizontalAlignment.Stretch };
                    foreach (var l1 in FinanceTaxonomy.Level1Names) payL1Combo.Items.Add(l1);
                    payL1Combo.SelectedItem = FinanceTaxonomy.Level1Names.Contains(paymentLevel1) ? paymentLevel1 : FinanceTaxonomy.Level1Names[0];
                    catGrid.Children.Add(payL1Combo);

                    var payL2Combo = new ComboBox { Header = "具体分类", HorizontalAlignment = HorizontalAlignment.Stretch };
                    var initPayPicker = true;
                    void FillPayL2(string selL1, string? prefL2)
                    {
                        payL2Combo.Items.Clear();
                        var items = FinanceTaxonomy.GetLevel2ByLevel1(selL1);
                        foreach (var l2 in items) payL2Combo.Items.Add(l2);
                        var pick = prefL2 != null && items.Contains(prefL2) ? prefL2 : items[0];
                        payL2Combo.SelectedItem = pick;
                        paymentLevel1 = selL1;
                        paymentLevel2 = pick;
                        refreshPayMappingLabel?.Invoke();
                    }
                    FillPayL2(payL1Combo.SelectedItem?.ToString() ?? "采购成本", paymentLevel2);
                    initPayPicker = false;
                    payL1Combo.SelectionChanged += (_, _) =>
                    {
                        if (initPayPicker) return;
                        if (payL1Combo.SelectedItem is string s) { paymentCatManual = true; FillPayL2(s, null); }
                    };
                    payL2Combo.SelectionChanged += (_, _) =>
                    {
                        if (initPayPicker) return;
                        if (payL2Combo.SelectedItem is string s)
                        {
                            paymentCatManual = true;
                            paymentLevel2 = s;
                            if (FinanceTaxonomy.ResolveLevel1(s) is { } locked) paymentLevel1 = locked;
                            refreshPayMappingLabel?.Invoke();
                        }
                    };
                    Grid.SetColumn(payL2Combo, 1);
                    catGrid.Children.Add(payL2Combo);
                    payMapCard.Children.Add(catGrid);
                }

                sp.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 9, 12, 9),
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = payMapCard
                });
            }

            // 模板补充字段（过滤已由独立组件承接的「关联订单号」）
            var fieldDefs = currentTpl.GetEffectiveFieldDefinitions()
                .Where(f => !string.Equals(f.Name, "关联订单号", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (fieldDefs.Count > 0)
            {
                sp.Children.Add(UiHelpers.HairlineHorizontal(p));
                foreach (var fd in fieldDefs)
                {
                    var key = fd.Name;
                    var header = fd.Required ? $"{fd.Name} *" : fd.Name;
                    var curVal = extraValues.TryGetValue(key, out var v) ? v : "";

                    if (string.Equals(fd.Type, "select", StringComparison.OrdinalIgnoreCase) && fd.Options is { Count: > 0 })
                    {
                        var cb = new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch };
                        foreach (var opt in fd.Options) cb.Items.Add(opt);
                        if (!string.IsNullOrWhiteSpace(curVal)) cb.SelectedItem = curVal;
                        cb.SelectionChanged += (_, _) => extraValues[key] = cb.SelectedItem?.ToString() ?? "";
                        sp.Children.Add(cb);
                    }
                    else if (key.Contains("店铺", StringComparison.Ordinal) && store.Shops.Count > 0)
                    {
                        var shopCb = new ComboBox
                        {
                            Header = header,
                            PlaceholderText = "选择店铺或跨店通用",
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            IsEditable = true
                        };
                        shopCb.Items.Add("跨店通用");
                        foreach (var sh in store.Shops)
                            shopCb.Items.Add(string.IsNullOrWhiteSpace(sh.Platform) ? sh.ShopName : $"{sh.ShopName}（{sh.Platform}）");
                        if (!string.IsNullOrWhiteSpace(curVal)) shopCb.Text = curVal;
                        shopCb.SelectionChanged += (_, _) => { if (shopCb.SelectedItem != null) extraValues[key] = shopCb.SelectedItem.ToString() ?? ""; };
                        shopCb.TextSubmitted += (_, e) => extraValues[key] = e.Text?.Trim() ?? "";
                        sp.Children.Add(shopCb);
                    }
                    else
                    {
                        var tb = new TextBox
                        {
                            Header = header,
                            Text = curVal,
                            PlaceholderText = !string.IsNullOrWhiteSpace(fd.Placeholder) ? fd.Placeholder! : $"填写{fd.Name}",
                            AcceptsReturn = fd.Type == "textarea",
                            TextWrapping = fd.Type == "textarea" ? TextWrapping.Wrap : TextWrapping.NoWrap,
                            MinHeight = fd.Type == "textarea" ? 56 : 32
                        };
                        tb.TextChanged += (_, _) => extraValues[key] = tb.Text;
                        sp.Children.Add(tb);
                    }
                }
            }

            return new ScrollViewer { Content = sp, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        // --- 步骤 2：收款账户与附件 ---
        UIElement BuildStepPayAndFiles()
        {
            var sp = new StackPanel { Spacing = 14, Padding = new Thickness(4, 4, 12, 8) };

            // 支付方式
            var allowedChannels = currentTpl.Channels is { Count: > 0 } ? currentTpl.Channels : ["bank", "person", "wallet"];
            if (!allowedChannels.Contains(currentChannel)) currentChannel = allowedChannels[0];
            var chRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var ch in allowedChannels)
            {
                var cap = ch;
                chRow.Children.Add(UiHelpers.QuietButton(OaFinanceDocumentDto.ChannelLabel(cap), p, S(12), currentChannel == cap, () =>
                {
                    currentChannel = cap;
                    RenderStep();
                }));
            }
            var chWrap = new StackPanel { Spacing = 6 };
            chWrap.Children.Add(new TextBlock { Text = "支付方式", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Sub) });
            chWrap.Children.Add(chRow);
            sp.Children.Add(chWrap);

            // 收款账户
            var accHead = new Grid();
            accHead.Children.Add(new TextBlock { Text = "收款账户", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
            var accBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
            accHead.Children.Add(accBtns);
            sp.Children.Add(accHead);

            var accGrid = new Grid { ColumnSpacing = 10, RowSpacing = 8 };
            accGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            accGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            accGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            accGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var holderBox = new TextBox { Header = "户名", PlaceholderText = "个人姓名或公司全称", Text = holderText };
            holderBox.TextChanged += (_, _) => holderText = holderBox.Text;
            accGrid.Children.Add(holderBox);

            var bankBox = new TextBox { Header = "开户行 / 平台", PlaceholderText = "如 招商银行 / 支付宝", Text = bankText };
            bankBox.TextChanged += (_, _) => bankText = bankBox.Text;
            Grid.SetColumn(bankBox, 1);
            accGrid.Children.Add(bankBox);

            var accountBox = new TextBox { Header = "收款账号", PlaceholderText = "卡号 / 对公账号 / 支付宝", Text = accountText };
            accountBox.TextChanged += (_, _) => accountText = accountBox.Text;
            Grid.SetRow(accountBox, 1);
            Grid.SetColumnSpan(accountBox, 2);
            accGrid.Children.Add(accountBox);
            sp.Children.Add(accGrid);

            var savedHost = new StackPanel { Spacing = 6, Visibility = Visibility.Collapsed };
            sp.Children.Add(savedHost);

            async Task PickSavedAsync(string scope)
            {
                savedHost.Children.Clear();
                savedHost.Visibility = Visibility.Visible;
                savedHost.Children.Add(new TextBlock { Text = "加载常用账户...", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
                try
                {
                    var page = await store.Api.Finance.ListAccountsAsync(scope, page: 1);
                    savedHost.Children.Clear();
                    if (page.Items.Count == 0)
                    {
                        savedHost.Children.Add(new TextBlock { Text = "暂无常用账户", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
                        return;
                    }
                    foreach (var acc in page.Items.Where(a => !a.Retired).Take(5))
                    {
                        var cap = acc;
                        var r = new Grid { ColumnSpacing = 8 };
                        r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        r.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        r.Children.Add(new TextBlock
                        {
                            Text = $"{cap.Holder} · {cap.Bank} · {(string.IsNullOrWhiteSpace(cap.MaskedAccount) ? cap.Account : cap.MaskedAccount)}",
                            FontSize = S(12),
                            Foreground = UiHelpers.Brush(p.Fg),
                            VerticalAlignment = VerticalAlignment.Center,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                        var useBtn = UiHelpers.QuietButton("选用", p, S(11), false, async () =>
                        {
                            try
                            {
                                var full = await store.Api.Finance.UseAccountAsync(cap.Id);
                                if (full != null)
                                {
                                    holderBox.Text = full.Holder;
                                    bankBox.Text = full.Bank;
                                    accountBox.Text = full.Account;
                                    savedHost.Visibility = Visibility.Collapsed;
                                }
                            }
                            catch (Exception ex) { ShowError($"读取失败：{ex.Message}"); }
                        });
                        Grid.SetColumn(useBtn, 1);
                        r.Children.Add(useBtn);
                        savedHost.Children.Add(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6), Background = UiHelpers.Brush(p.Feed), Child = r });
                    }
                }
                catch (Exception ex)
                {
                    savedHost.Children.Clear();
                    savedHost.Children.Add(new TextBlock { Text = $"加载失败：{ex.Message}", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Bad) });
                }
            }

            accBtns.Children.Add(UiHelpers.QuietButton("本人账户", p, S(11), false, () => _ = PickSavedAsync("self")));
            accBtns.Children.Add(UiHelpers.QuietButton("供应商账户", p, S(11), false, () => _ = PickSavedAsync("supplier")));
            accBtns.Children.Add(UiHelpers.QuietButton("存为常用", p, S(11), false, async () =>
            {
                if (string.IsNullOrWhiteSpace(holderText) || string.IsNullOrWhiteSpace(bankText) || string.IsNullOrWhiteSpace(accountText))
                { ShowError("请先填全户名、开户行与账号"); return; }
                try
                {
                    await store.Api.Finance.SaveAccountAsync(new OaFinanceSaveAccountRequestDto
                    {
                        Scope = currentChannel == "bank" ? "supplier" : "self",
                        Holder = holderText.Trim(),
                        Bank = bankText.Trim(),
                        Account = accountText.Trim()
                    });
                    store.ShowToast("已保存为常用账户", "checkmark");
                }
                catch (Exception ex) { ShowError($"保存失败：{ex.Message}"); }
            }));

            // 附件与凭证（支持 Ctrl+V 粘贴截图、拖入文件、本地 OCR）
            sp.Children.Add(UiHelpers.HairlineHorizontal(p));
            var fileHead = new Grid();
            var fileTitleStack = new StackPanel { Spacing = 2 };
            fileTitleStack.Children.Add(new TextBlock { Text = "凭证附件", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            var evHint = !string.IsNullOrWhiteSpace(currentTpl.Evidence)
                ? $"{currentTpl.Evidence}（支持 Ctrl+V 粘贴截图或拖入文件）"
                : "支持 Ctrl+V 粘贴截图、拖入图片/发票，自动本地识别";
            fileTitleStack.Children.Add(new TextBlock { Text = evHint, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), TextWrapping = TextWrapping.Wrap });
            fileHead.Children.Add(fileTitleStack);

            var fileBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            fileBtns.Children.Add(UiHelpers.QuietButton("粘贴截图", p, S(11.5), false, () => _ = HandleClipboardPasteAsync(allowTextParse: true)));
            fileBtns.Children.Add(UiHelpers.QuietButton("+ 选择文件/发票", p, S(11.5), false, () => _ = PickAndScanFilesAsync(imagesPreferred: false)));
            fileHead.Children.Add(fileBtns);
            sp.Children.Add(fileHead);

            for (var i = 0; i < uploadedFiles.Count; i++)
            {
                var idx = i;
                var item = uploadedFiles[idx];
                var r = new Grid { ColumnSpacing = 8 };
                r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                r.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                r.Children.Add(new TextBlock
                {
                    Text = item.Size > 0 ? $"{item.Name}（{item.Size / 1024.0:F1} KB）" : item.Name,
                    FontSize = S(12),
                    Foreground = UiHelpers.Brush(p.Fg),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                var actRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                if (item.LocalImageBytes is { Length: > 0 } && LocalOcrHelper.IsAvailable)
                {
                    var capBytes = item.LocalImageBytes;
                    actRow.Children.Add(UiHelpers.QuietButton("识别", p, S(11), false, () => _ = RunLocalOcrOnImageAsync(capBytes)));
                }
                actRow.Children.Add(UiHelpers.QuietButton("移除", p, S(11), false, () => { uploadedFiles.RemoveAt(idx); RenderStep(); }));
                Grid.SetColumn(actRow, 1);
                r.Children.Add(actRow);
                sp.Children.Add(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6), Background = UiHelpers.Brush(p.Feed), Child = r });
            }

            return new ScrollViewer { Content = sp, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        // 支持直接拖入截图 / 发票文件到弹窗内
        outer.DragOver += (_, e) =>
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "松手上传并识别凭证";
            }
        };
        outer.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var ranOcr = false;
                foreach (var it in items)
                {
                    if (it is StorageFile sf)
                    {
                        var bytes = await File.ReadAllBytesAsync(sf.Path);
                        var isImg = LocalOcrHelper.IsImageFileName(sf.Name);
                        await UploadAndOptionallyOcrAsync(
                            sf.Name,
                            bytes,
                            string.IsNullOrWhiteSpace(sf.ContentType) ? LocalOcrHelper.GuessContentType(sf.Name) : sf.ContentType,
                            isImg,
                            runOcr: isImg && !ranOcr);
                        if (isImg) ranOcr = true;
                    }
                }
            }
            catch { }
        };

        // 弹窗全局 Ctrl+V 拦截：仅当剪贴板含截图位图或文件时接管，普通文本粘贴完全不受影响
        outer.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.V &&
                InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down) &&
                LocalOcrHelper.ClipboardHasBitmapOrFiles())
            {
                e.Handled = true;
                _ = HandleClipboardPasteAsync(allowTextParse: false);
            }
        };

        outer.Children.Add(errorBanner);
        outer.Children.Add(topRow);
        outer.Children.Add(ocrBannerHost);
        outer.Children.Add(stepContentHost);
        outer.Children.Add(bottomBar);
        RenderStep();
        UpdateFooterSummary();

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = isResubmit ? $"重新提交 · {currentTpl.Name}" : $"发起申请 · {currentTpl.Name}",
            Content = outer,
            PrimaryButtonText = isResubmit ? "重新提交" : "提交申请",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            PrimaryButtonStyle = UiHelpers.BuildDialogPrimaryButtonStyle(p)
        };
        dialog.Resources["ContentDialogMaxWidth"] = 760.0;
        dialog.Resources["ContentDialogMinWidth"] = 720.0;

        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                ShowError(null);
                if (string.IsNullOrWhiteSpace(reasonText)) { activeStep = 0; RenderStep(); ShowError("请填写申请事由"); args.Cancel = true; return; }
                var totalCents = ComputeTotalCents();
                if (totalCents <= 0) { activeStep = 0; RenderStep(); ShowError("请填写大于 0 的有效金额"); args.Cancel = true; return; }

                if (currentTpl.EffectiveOrderLinkMode == "required" && linkedOrders.Count == 0)
                { activeStep = 0; showOrderSection = true; RenderStep(); ShowError("该模板要求至少关联 1 个订单号"); args.Cancel = true; return; }

                foreach (var fd in currentTpl.GetEffectiveFieldDefinitions()
                    .Where(f => f.Required && !string.Equals(f.Name, "关联订单号", StringComparison.OrdinalIgnoreCase)))
                {
                    if (!extraValues.TryGetValue(fd.Name, out var val) || string.IsNullOrWhiteSpace(val))
                    { activeStep = 0; RenderStep(); ShowError($"请填写「{fd.Name}」"); args.Cancel = true; return; }
                }

                if (string.IsNullOrWhiteSpace(holderText) || string.IsNullOrWhiteSpace(bankText) || string.IsNullOrWhiteSpace(accountText))
                { activeStep = 1; RenderStep(); ShowError("请在「收款与附件」填全户名、开户行及账号"); args.Cancel = true; return; }

                var extraPayload = extraValues
                    .Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && !string.Equals(kv.Key, "关联订单明细", StringComparison.Ordinal))
                    .ToDictionary(kv => kv.Key, kv => kv.Value.Trim());
                if (!currentTpl.IsReimbursement)
                {
                    var lockedL1 = FinanceTaxonomy.ResolveLevel1(paymentLevel2) ?? paymentLevel1;
                    extraPayload["一级科目"] = lockedL1;
                    extraPayload["二级科目"] = paymentLevel2;
                }

                var linkedPayload = linkedOrders.Select(o => o.Data).ToList();
                if (linkedPayload.Count > 0)
                {
                    // 同时写入 extra 兼容当前已上线后端与新后端独立 linked_orders 字段
                    extraPayload["关联订单号"] = string.Join(", ", linkedPayload.Select(o => o.OnlineOrderNo));
                    extraPayload["关联订单明细"] = JsonSerializer.Serialize(linkedPayload);
                }

                // 结构化经营维度（归属店铺 ID / 场地仓库 / 顶层科目，供后端直接索引统计）
                string? resolvedShopId = linkedPayload.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o.ShopId))?.ShopId;
                if (string.IsNullOrWhiteSpace(resolvedShopId))
                {
                    var shopText = extraPayload.FirstOrDefault(kv => kv.Key.Contains("店铺", StringComparison.Ordinal)).Value;
                    if (!string.IsNullOrWhiteSpace(shopText) && !shopText.Contains("跨店", StringComparison.Ordinal))
                    {
                        var matchedShop = store.Shops.FirstOrDefault(sh =>
                            shopText.StartsWith(sh.ShopName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(sh.ShopId, shopText, StringComparison.OrdinalIgnoreCase));
                        resolvedShopId = matchedShop?.ShopId;
                    }
                }
                var siteWarehouse = extraPayload.FirstOrDefault(kv =>
                    kv.Key.Contains("场地", StringComparison.Ordinal) || kv.Key.Contains("仓", StringComparison.Ordinal)).Value;

                var topL2 = currentTpl.IsReimbursement ? expenseRows.FirstOrDefault()?.Level2 : paymentLevel2;
                var topL1 = FinanceTaxonomy.ResolveLevel1(topL2) ?? (currentTpl.IsReimbursement ? expenseRows.FirstOrDefault()?.Level1 : paymentLevel1);

                var req = new OaFinanceSubmitDocumentRequestDto
                {
                    RequestId = Guid.NewGuid().ToString(),
                    TemplateId = currentTpl.Id,
                    Site = "main",
                    Reason = reasonText.Trim(),
                    Channel = currentChannel,
                    Holder = holderText.Trim(),
                    Bank = bankText.Trim(),
                    Account = accountText.Trim(),
                    AmountCents = totalCents,
                    Files = uploadedFiles.Select(f => f.FileId).ToList(),
                    Extra = extraPayload,
                    LinkedOrders = linkedPayload.Count > 0 ? linkedPayload : null,
                    L1Category = string.IsNullOrWhiteSpace(topL1) ? null : topL1,
                    L2Category = string.IsNullOrWhiteSpace(topL2) ? null : topL2,
                    ShopId = resolvedShopId,
                    SiteWarehouse = string.IsNullOrWhiteSpace(siteWarehouse) ? null : siteWarehouse,
                    SourceReference = !string.IsNullOrWhiteSpace(sourceNumberText)
                        ? new OaFinanceSourceReferenceDto { Kind = "manual", Number = sourceNumberText.Trim() }
                        : null
                };

                if (currentTpl.IsReimbursement)
                {
                    req.Items = expenseRows.Select(r =>
                    {
                        var lockedL1 = FinanceTaxonomy.ResolveLevel1(r.Level2) ?? r.Level1;
                        return new OaFinanceExpenseItemDto
                        {
                            Category = FinanceTaxonomy.FormatCategoryPath(lockedL1, r.Level2),
                            L1Category = lockedL1,
                            L2Category = r.Level2,
                            OccurredOn = string.IsNullOrWhiteSpace(r.OccurredOn) ? DateTime.Today.ToString("yyyy-MM-dd") : r.OccurredOn.Trim(),
                            AmountCents = ParseYuanToCents(r.AmountYuan),
                            TaxCents = ParseYuanToCents(r.TaxYuan),
                            InvoiceNo = r.InvoiceNo.Trim(),
                            Description = r.Description.Trim()
                        };
                    }).ToList();
                }

                if (isResubmit && resubmitFrom != null)
                    await store.Api.Finance.ResubmitDocumentAsync(resubmitFrom.Id, req);
                else
                    await store.Api.Finance.SubmitDocumentAsync(req);

                submitSucceeded = true;
                store.ShowToast(isResubmit ? "已重新提交" : "申请已提交", "checkmark");
                _ = store.RefreshLiveFinanceAsync();
            }
            catch (YongboApiException ex) { ShowError(ex.UserFriendlyMessage); args.Cancel = true; }
            catch (Exception ex) { ShowError($"提交失败：{ex.Message}"); args.Cancel = true; }
            finally { deferral.Complete(); }
        };

        await UiHelpers.ShowDialogSafeAsync(dialog);
        return submitSucceeded;
    }

    internal static long ParseYuanToCents(string? yuanText)
    {
        if (string.IsNullOrWhiteSpace(yuanText)) return 0;
        var clean = yuanText.Trim().Replace(",", "").Replace("¥", "").Replace("￥", "");
        if (!decimal.TryParse(clean, NumberStyles.Number, CultureInfo.InvariantCulture, out var yuan) || yuan < 0)
            return 0;
        return (long)Math.Round(yuan * 100m, MidpointRounding.AwayFromZero);
    }

}
