using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YongboOA.App.Controls;
using YongboOA.App.State;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;

internal static class TaskComposer
{
    public static async Task ShowDrafts(WorkspaceStore store, XamlRoot root)
    {
        try
        {
            var p = store.Settings.CurrentPalette;
            var rows = await store.Api.Tasks.Drafts(CancellationToken.None);
            var drafts = new List<(TaskComposeDraft Draft, DateTimeOffset Updated)>();
            foreach (var entry in rows)
            {
                if (entry.Payload.ValueKind != JsonValueKind.Object ||
                    !entry.Payload.TryGetProperty("draft_client", out var type) || type.GetString() != "yongbo-win") continue;
                var form = entry.Payload.Deserialize<TaskComposeDraft>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
                if (form == null) continue;
                form.DraftId = entry.Id;
                drafts.Add((form, entry.Updated));
            }

            TaskComposeDraft? picked = null;
            var listHost = new StackPanel { Spacing = 8, Padding = new Thickness(0, 0, 12, 0) };
            ContentDialog? dialog = null;

            void RenderDrafts()
            {
                listHost.Children.Clear();
                if (drafts.Count == 0)
                {
                    listHost.Children.Add(new TextBlock
                    {
                        Text = "没有待办的桌面任务草稿。",
                        Foreground = UiHelpers.Brush(p.Muted),
                        Margin = new Thickness(0, 12, 0, 12)
                    });
                    return;
                }

                foreach (var entry in drafts.ToList())
                {
                    var d = entry.Draft;
                    var isExisting = d.TaskType == "original_product_development";
                    var title = string.IsNullOrWhiteSpace(d.Product)
                        ? (d.Erp?.Display ?? "未命名草稿")
                        : d.Product;
                    var subtitleParts = new List<string> { isExisting ? "改现有款" : "做新款" };
                    if (d.CreatedTaskId > 0) subtitleParts.Add($"待补发卡片 · {d.CreatedTaskNo}");
                    else if (!string.IsNullOrWhiteSpace(d.Style)) subtitleParts.Add($"款号 {d.Style}");
                    if (d.Files.Count > 0) subtitleParts.Add($"{d.Files.Count} 个附件");
                    subtitleParts.Add($"更新于 {entry.Updated.ToLocalTime():MM-dd HH:mm}");

                    var cardGrid = new Grid { ColumnSpacing = 8 };
                    cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var textCol = new StackPanel { Spacing = 3 };
                    textCol.Children.Add(new TextBlock
                    {
                        Text = title,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = UiHelpers.Brush(p.Fg),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    textCol.Children.Add(new TextBlock
                    {
                        Text = string.Join(" · ", subtitleParts),
                        FontSize = 11.5,
                        Foreground = UiHelpers.Brush(p.Muted),
                        TextWrapping = TextWrapping.Wrap
                    });
                    if (!string.IsNullOrWhiteSpace(d.Requirement))
                    {
                        textCol.Children.Add(new TextBlock
                        {
                            Text = d.Requirement.Replace('\r', ' ').Replace('\n', ' '),
                            FontSize = 12,
                            Foreground = UiHelpers.Brush(p.Sub),
                            MaxLines = 2,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                    }
                    cardGrid.Children.Add(textCol);

                    var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                    btns.Children.Add(UiHelpers.QuietButton(d.CreatedTaskId > 0 ? "补发" : "继续", p, 12, true, () =>
                    {
                        picked = d;
                        dialog?.Hide();
                    }));
                    btns.Children.Add(UiHelpers.DangerButton("删除", p, 12, async () =>
                    {
                        try
                        {
                            await store.Api.Tasks.RemoveDraft(d.DraftId, CancellationToken.None);
                            drafts.Remove(entry);
                            RenderDrafts();
                        }
                        catch (Exception ex) { store.ShowToast(ex.Message, "warn"); }
                    }));
                    Grid.SetColumn(btns, 1);
                    cardGrid.Children.Add(btns);

                    listHost.Children.Add(UiHelpers.Card(cardGrid, p, new Thickness(12, 10, 10, 10), 10));
                }
            }

            RenderDrafts();
            dialog = Dialog(store, root, "我的任务草稿",
                new ScrollViewer { Content = listHost, MinWidth = 420, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                "", "关闭");
            await UiHelpers.ShowDialogSafeAsync(dialog);
            if (picked != null)
                await Show(store, root, picked);
        }
        catch (Exception error) { store.ShowToast(error.Message, "warn"); }
    }

    public static async Task Show(WorkspaceStore store, XamlRoot root, TaskComposeDraft? draft = null)
    {
        draft ??= new();
        var actor = store.LiveSession;
        if (actor == null) return;
        var model = draft;
        using var lifetime = new CancellationTokenSource();
        var ct = lifetime.Token;
        var p = store.Settings.CurrentPalette;
        var tasks = store.Api.Tasks;
        var im = new ImClient(store.Api.Transport);

        var scope = new ComboBox { Header = "任务类型", HorizontalAlignment = HorizontalAlignment.Stretch };
        scope.Items.Add("做新款");
        scope.Items.Add("改现有款");
        scope.SelectedIndex = model.TaskType == "original_product_development" ? 1 : 0;
        var styleSearch = new TextBox { PlaceholderText = "输入款式编码或商品名称，回车搜索 ERP" };
        var lookup = UiHelpers.QuietButton("搜索 ERP", p, 12.5, false, () => { });
        lookup.VerticalAlignment = VerticalAlignment.Bottom;
        var erpSearchRow = new Grid { ColumnSpacing = 8 };
        erpSearchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        erpSearchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        erpSearchRow.Children.Add(styleSearch);
        Grid.SetColumn(lookup, 1);
        erpSearchRow.Children.Add(lookup);
        var erpSection = new StackPanel { Spacing = 6 };
        erpSection.Children.Add(new TextBlock { Text = "ERP 款式或商品", FontSize = 13, Foreground = UiHelpers.Brush(p.Fg) });
        erpSection.Children.Add(erpSearchRow);
        var results = new ComboBox { PlaceholderText = "选择搜索结果", HorizontalAlignment = HorizontalAlignment.Stretch };
        var chosen = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var name = new TextBox { Header = "产品名称", Text = model.Product, MaxLength = 100 };
        var brief = new TextBox { Header = "出图要求", Text = model.Requirement, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80, MaxHeight = 150 };
        var day = new CalendarDatePicker { Header = "截止日期", Date = model.Due?.ToOffset(TimeSpan.FromHours(8)) };
        var time = new TimePicker { Header = "北京时间", ClockIdentifier = "24HourClock", Time = model.Due?.ToOffset(TimeSpan.FromHours(8)).TimeOfDay ?? TimeSpan.FromHours(18) };
        var due = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        due.Children.Add(day);
        due.Children.Add(time);
        var urgency = new ComboBox { Header = "优先级", HorizontalAlignment = HorizontalAlignment.Stretch };
        urgency.Items.Add("普通");
        urgency.Items.Add("紧急");
        urgency.Items.Add("出图");
        urgency.SelectedIndex = model.Priority == "high" ? 1 : model.Priority == "drawing" ? 2 : 0;
        var extraSkus = new StackPanel { Spacing = 5 };
        var rows = new List<(StackPanel Row, TextBox Name)>();
        void AddSku(string value)
        {
            var nameBox = new TextBox { Header = "补充 SKU 名称或规格", Text = value, MaxLength = 100 };
            var row = new StackPanel { Spacing = 2 };
            row.Children.Add(nameBox);
            row.Children.Add(UiHelpers.GhostButton("移除该 SKU", p, 11, () =>
            {
                extraSkus.Children.Remove(row);
                rows.RemoveAll(item => item.Row == row);
            }));
            rows.Add((row, nameBox));
            extraSkus.Children.Add(row);
        }
        foreach (var value in model.ExtraSkuNames) AddSku(value);
        var addSku = UiHelpers.GhostButton("+ 添加 SKU", p, 12, () => { if (rows.Count < 99) AddSku(""); });
        var selfDesign = new CheckBox { Content = "由我设计", IsChecked = model.DesignerId == actor.User.Id };
        var syncErp = new CheckBox { Content = "提交后触发 ERP 建档", IsChecked = model.SyncErpOnCreate };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiHelpers.Brush(p.Sub) };
        var layout = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var item in new UIElement[] { scope, erpSection, results, chosen, name, addSku, extraSkus, brief, due, urgency, selfDesign, syncErp })
            layout.Children.Add(item);
        var files = new Dictionary<TaskSourceFile, CheckBox>();
        var candidates = model.Files.Concat(model.CandidateFiles).Distinct().ToList();
        if (candidates.Count > 0)
        {
            layout.Children.Add(new TextBlock { Text = "参考附件 · 任务成员按任务权限查看", TextWrapping = TextWrapping.Wrap });
            foreach (var item in candidates)
            {
                var checkbox = new CheckBox { Content = item.Name, IsChecked = model.Files.Contains(item) };
                files[item] = checkbox;
                layout.Children.Add(checkbox);
            }
        }
        layout.Children.Add(info);
        var dialog = Dialog(store, root, model.CreatedTaskId > 0 ? "补发任务到会话" : "发起设计任务",
            layout,
            model.CreatedTaskId > 0 ? "补发卡片" : "正式建单", "关闭",
            subtitle: "支持新品研发与老品改版，表单宽度随窗口尺寸自动适配",
            icon: "spark");
        if (model.CreatedTaskId == 0) dialog.SecondaryButtonText = "保存草稿";

        void RenderChosen()
        {
            chosen.Text = scope.SelectedIndex == 0
                ? (model.Style.Length > 0 ? "已选款式 · " + model.Style : "款式未定时，可以先保存草稿。")
                : (model.Erp == null ? "从 ERP 选中商品后自动带入 SKU。" : "已选商品 · " + model.Erp.Display);
            name.IsReadOnly = scope.SelectedIndex == 1;
            addSku.Visibility = extraSkus.Visibility = scope.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        scope.SelectionChanged += (_, _) => { results.ItemsSource = null; RenderChosen(); };
        async Task RunErpSearch()
        {
            lookup.IsEnabled = false;
            try
            {
                if (scope.SelectedIndex == 0)
                {
                    results.DisplayMemberPath = nameof(ComposeStyle.Display);
                    results.ItemsSource = await tasks.FindStyles(styleSearch.Text.Trim(), ct);
                }
                else
                {
                    if (styleSearch.Text.Trim().Length == 0) { info.Text = "先输入商品名称或 SKU。"; return; }
                    results.DisplayMemberPath = nameof(ComposeErpProduct.Display);
                    results.ItemsSource = await tasks.FindErpProducts(styleSearch.Text.Trim(), ct);
                }
                info.Text = results.Items.Count == 0 ? "没有找到匹配的 ERP 记录。" : "";
                if (results.Items.Count == 1) results.SelectedIndex = 0;
                else if (results.Items.Count > 1) results.IsDropDownOpen = true;
            }
            catch (Exception e) { info.Text = e.Message; }
            finally { lookup.IsEnabled = true; }
        }
        lookup.Click += async (_, _) => await RunErpSearch();
        styleSearch.KeyDown += async (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await RunErpSearch(); }
        };
        results.SelectionChanged += (_, _) =>
        {
            if (results.SelectedItem is ComposeStyle style) model.Style = style.Id;
            if (results.SelectedItem is ComposeErpProduct erp)
            {
                model.Erp = erp;
                name.Text = erp.ProductName ?? erp.Name ?? "";
            }
            RenderChosen();
        };
        RenderChosen();

        void Capture()
        {
            model.TaskType = scope.SelectedIndex == 1 ? "original_product_development" : "new_product_development";
            model.Product = name.Text.Trim();
            model.Requirement = brief.Text.Trim();
            model.ExtraSkuNames = scope.SelectedIndex == 0 ? rows.Select(item => item.Name.Text.Trim()).ToList() : [];
            model.DesignerId = selfDesign.IsChecked == true ? actor.User.Id : null;
            model.SyncErpOnCreate = syncErp.IsChecked == true;
            model.Priority = urgency.SelectedIndex == 1 ? "high" : urgency.SelectedIndex == 2 ? "drawing" : "normal";
            model.Due = day.Date is { } date ? new DateTimeOffset(date.Date.Add(time.Time), TimeSpan.FromHours(8)) : null;
            model.Files = files.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToList();
        }

        string? Validate()
        {
            if (model.Product.Length == 0 || model.Requirement.Length == 0) return "请填写产品名称和出图要求。";
            if (model.ExtraSkuNames.Any(string.IsNullOrWhiteSpace))
                return "请填写每个 SKU 的名称或规格。";
            if (model.ExtraSkuNames.Append(model.Product).Distinct(StringComparer.OrdinalIgnoreCase).Count() != model.ExtraSkuNames.Count + 1)
                return "同一任务内的 SKU 名称或规格需要区分。";
            if (model.Due is not { } deadline || deadline <= DateTimeOffset.Now) return "请选择将来的交稿截止时间。";
            if (scope.SelectedIndex == 0 && model.Style.Length == 0) return "请选择款式编码，或者先保存草稿。";
            if (scope.SelectedIndex == 1 && model.Erp == null) return "请从 ERP 搜索结果中选择商品。";
            return null;
        }

        async Task Save()
        {
            var saved = await tasks.SaveDraft(model, ct);
            model.DraftId = saved.Id;
        }

        async Task Share()
        {
            if (model.Conversation <= 0) return;
            var key = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"task-card:{model.Conversation}:{model.Key}"))[..16]).ToString();
            await im.SendCard(model.Conversation, key, "task", model.CreatedTaskId.ToString(), model.CreatedTaskNo ?? model.Product, ct);
        }

        dialog.SecondaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                Capture();
                await Save();
                store.ShowToast("草稿已保存，可从任务中心继续填写。");
            }
            catch (Exception e) { args.Cancel = true; info.Text = e.Message; }
            finally { deferral.Complete(); }
        };
        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                if (!ReferenceEquals(store.LiveSession, actor)) throw new InvalidOperationException("登录状态已切换。");
                if (model.CreatedTaskId == 0)
                {
                    Capture();
                    if (Validate() is { } error) { args.Cancel = true; info.Text = error; return; }
                    info.Text = "正在校验参考文件并创建任务…";
                    if (!model.PreparedFiles.SequenceEqual(model.Files))
                        model.References.Clear();
                    if (model.References.Count == 0 && model.Files.Count > 0)
                    {
                        var staged = new List<JsonElement>();
                        foreach (var source in model.Files)
                        {
                            try
                            {
                                var message = await im.Message(source.Conversation, source.Message, ct);
                                if (message.Revoked || (message.Asset != source.Asset && -message.ChatFile != source.Asset))
                                    throw new InvalidOperationException("原消息或文件版本已失效。");
                                var url = await im.AttachmentDownloadUrl(source.Conversation, message, store.Api.Resources, ct);
                                var bytes = await store.Api.Transfer.DownloadPreviewImageBytesAsync(url, 20 * 1024 * 1024, ct);
                                staged.Add(await tasks.UploadReference(bytes, source.Name, ct));
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                throw new InvalidOperationException($"{source.Name} 无法引用：{ex.Message}，可以取消勾选后继续。", ex);
                            }
                        }
                        model.References = staged;
                        model.PreparedFiles = [..model.Files];
                    }

                    await Save();
                    foreach (var file in model.Files)
                    {
                        var latest = await im.Message(file.Conversation, file.Message, ct);
                        if (latest.Revoked || (latest.Asset != file.Asset && -latest.ChatFile != file.Asset))
                            throw new InvalidOperationException($"{file.Name} 的原消息权限已失效。");
                        if (latest.Asset > 0)
                            _ = await im.AttachmentDownloadUrl(file.Conversation, latest, store.Api.Resources, ct);
                    }
                    var result = await tasks.CreateProductTask(model, ct);
                    model.CreatedTaskId = result.Id;
                    model.CreatedTaskNo = result.TaskNo;
                    dialog.PrimaryButtonText = "补发卡片";
                    dialog.SecondaryButtonText = "";
                    await Save();
                }

                await Share();
                try { await tasks.RemoveDraft(model.DraftId, ct); }
                catch (YongboApiException) { store.ShowToast("任务已建，已提交草稿仍可用于补发卡片。", "warn"); }
                store.ShowToast($"任务已创建 · {model.CreatedTaskNo}");
                _ = store.RefreshLiveTasksAsync();
            }
            catch (Exception e)
            {
                args.Cancel = true;
                info.Text = model.CreatedTaskId == 0 ? e.Message : $"任务 {model.CreatedTaskNo} 已创建。{e.Message}，可只补发卡片。";
            }
            finally { deferral.Complete(); }
        };
        await UiHelpers.ShowDialogSafeAsync(dialog);
    }

    private static ContentDialog Dialog(
        WorkspaceStore store,
        XamlRoot root,
        string title,
        UIElement data,
        string primary,
        string close,
        string? subtitle = null,
        string? icon = null,
        DialogSize size = DialogSize.Wide)
    {
        return YongboDialog.Create(
            store.Settings.CurrentPalette,
            root,
            title,
            data,
            size: size,
            primaryText: string.IsNullOrEmpty(primary) ? null : primary,
            closeText: close,
            subtitle: subtitle,
            icon: icon);
    }
}
