using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

public sealed partial class TaskCenterView
{
    private sealed class DesignFile(long id, string name, string? path = null)
    {
        public long Id { get; set; } = id;
        public string Name { get; } = name;
        public string? Path { get; } = path;
    }

    private sealed class DesignGroup(TaskAssetGroupDto group)
    {
        public TaskAssetGroupDto Group { get; } = group;
        public DesignFile? Source { get; set; } = group.WorkingRevision?.SourceTaskAssetId is > 0 and var id
            ? new DesignFile(id, group.WorkingRevision.SourceFile?.FileName ?? $"源文件 #{id}") : null;
        public List<DesignFile> Finals { get; } = (group.WorkingRevision?.Items ?? []).OrderBy(item => item.SortOrder)
            .Select(item => new DesignFile(item.TaskAssetId, item.File?.FileName ?? item.ItemName ?? $"文件 #{item.TaskAssetId}")).ToList();
    }

    private FrameworkElement BuildCandidateEntry(DesignTask task, ThemePalette p)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (task.BackendId <= 0 || task.RawStatus is not ("InProgress" or "PendingAudit")) return panel;
        var design = task.RawStatus == "InProgress";
        panel.Children.Add(UiHelpers.PrimaryButton(design ? "按 SKU 交稿" : "核对候选成品", p, S(12),
            () => _ = OpenCandidates(task, design)));
        return panel;
    }

    private async Task OpenCandidates(DesignTask task, bool design)
    {
        var session = _store.LiveSession;
        if (session == null) return;
        using var tokenSource = new CancellationTokenSource();
        var ct = tokenSource.Token;
        try
        {
            var tasks = _store.Api.Tasks;
            var resource = tasks.GetResourceBundleAsync(task.BackendId, ct);
            var basic = tasks.GetTaskDetailAsync(task.BackendId, ct);
            await Task.WhenAll(resource, basic);
            if (!ReferenceEquals(_store.LiveSession, session) || !IsLoaded) return;
            var taskInfo = basic.Result?.Task;
            if (taskInfo?.TaskType is not ("original_product_development" or "new_product_development") ||
                taskInfo.BusinessLane == "customization")
            {
                _store.ShowToast("此入口适用于普通商品设计。", "warn");
                return;
            }
            var bundle = resource.Result;
            if (bundle == null || bundle.Groups.Count == 0)
            {
                _store.ShowToast("此任务尚无可操作的 SKU 资源组。", "warn");
                return;
            }
            if (design) await DesignUploadDialog(task, bundle, ct);
            else await CandidateAuditDialog(task, bundle, ct);
        }
        catch (Exception e) { _store.ShowToast(e.Message, "warn"); }
    }

    private async Task DesignUploadDialog(DesignTask task, ResourceBundleDto bundle, CancellationToken ct)
    {
        var p = _store.Settings.CurrentPalette;
        var groups = bundle.Groups.Select(x => new DesignGroup(x)).ToList();
        var layout = new StackPanel { Spacing = 9, Width = 496, Padding = new Thickness(0, 0, 14, 4) };
        var files = new StackPanel { Spacing = 9 };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiHelpers.Brush(p.Sub) };
        layout.Children.Add(feedback);
        layout.Children.Add(files);
        if (bundle.Groups.Any(g => g.WorkingRevision?.SourceStage == "reopen"))
        {
            var events = await _store.Api.Tasks.ListTaskEventsAsync(task.BackendId, ct);
            var payload = events.OrderByDescending(e => e.Sequence)
                .FirstOrDefault(e => e.EventType == "task.audit.returned_to_design")?.Payload;
            if (payload != null && payload.TryGetValue("file_feedback", out var raw) && raw.ValueKind == JsonValueKind.Array)
            {
                foreach (var note in raw.Deserialize<List<AuditAssetFeedback>>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [])
                {
                    var group = groups.FirstOrDefault(g => g.Group.Id == note.GroupId);
                    if (group != null)
                        layout.Children.Insert(0, TileText($"退回意见 · {group.Group.SkuCode} · 文件 #{note.AssetId}\n{note.Note}"));
                }
            }
        }

        async Task PickFiles(DesignGroup work, bool source, int? replaceIndex = null)
        {
            try
            {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentApp.MainWindow));
                if (source || replaceIndex.HasValue)
                {
                    var picked = await picker.PickSingleFileAsync();
                    if (picked == null) return;
                    var pickedFile = new DesignFile(0, picked.Name, picked.Path);
                    if (source) work.Source = pickedFile;
                    else work.Finals[replaceIndex!.Value] = pickedFile;
                }
                else
                {
                    var picked = await picker.PickMultipleFilesAsync();
                    work.Finals.AddRange(picked.Select(item => new DesignFile(0, item.Name, item.Path)));
                }
                Paint();
            }
            catch (Exception e) { feedback.Text = e.Message; }
        }

        void Paint()
        {
            files.Children.Clear();
            foreach (var work in groups)
            {
                var card = new StackPanel { Spacing = 5 };
                card.Children.Add(TileText($"{work.Group.SkuCode ?? "任务资源"} · {work.Group.ProductName}"));
                var sourceRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                sourceRow.Children.Add(TileText(work.Source?.Name ?? "请选择源文件"));
                sourceRow.Children.Add(UiHelpers.GhostButton("选择源文件", p, S(11.5), () => _ = PickFiles(work, true)));
                card.Children.Add(sourceRow);
                for (var index = 0; index < work.Finals.Count; index++)
                {
                    var i = index;
                    var item = work.Finals[i];
                    var row = new Grid { ColumnSpacing = 6 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(TileText($"{i + 1}. {item.Name}{(item.Id > 0 ? " · 沿用" : " · 待上传")}"));
                    var actions = new StackPanel { Orientation = Orientation.Horizontal };
                    if (i > 0) actions.Children.Add(UiHelpers.GhostButton("上移", p, S(11), () =>
                    {
                        (work.Finals[i - 1], work.Finals[i]) = (work.Finals[i], work.Finals[i - 1]);
                        Paint();
                    }));
                    actions.Children.Add(UiHelpers.GhostButton("替换", p, S(11), () => _ = PickFiles(work, false, i)));
                    actions.Children.Add(UiHelpers.GhostButton("移除", p, S(11), () => { work.Finals.RemoveAt(i); Paint(); }));
                    Grid.SetColumn(actions, 1);
                    row.Children.Add(actions);
                    card.Children.Add(row);
                }
                card.Children.Add(UiHelpers.GhostButton("添加候选成品", p, S(11), () => _ = PickFiles(work, false)));
                files.Children.Add(UiHelpers.Card(card, p, new Thickness(9), 8));
            }
        }
        Paint();
        var dialog = CandidateDialog("按 SKU 整单交稿", layout, "提交审核", "关闭");
        var key = Guid.NewGuid().ToString();
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                if (groups.Any(g => g.Source == null || g.Finals.Count == 0))
                    throw new InvalidOperationException("每个 SKU 至少需要一个源文件和一个候选成品。");
                var request = new SubmitDesignV2RequestDto
                {
                    SubmitCandidates = true, ExpectedWorkflowRevision = bundle.WorkflowRevision, IdempotencyKey = key
                };
                foreach (var work in groups)
                {
                    var filesToStage = work.Finals.Prepend(work.Source!).Where(x => x.Id == 0);
                    foreach (var file in filesToStage)
                    {
                        feedback.Text = $"上传 {work.Group.SkuCode} · {file.Name}";
                        file.Id = await _store.Api.Tasks.StageDesignFile(task.BackendId, work.Group.SkuCode,
                            ReferenceEquals(file, work.Source), file.Path!, _store.Api.Transfer, ct);
                    }
                    request.Groups.Add(new SubmitResourceGroupInputDto
                    {
                        GroupId = work.Group.Id, ExpectedGroupLockVersion = work.Group.LockVersion,
                        SourceTaskAssetId = work.Source!.Id, Mode = work.Finals.Count == 1 ? "single" : "set",
                        FinalTaskAssetIds = work.Finals.Select(f => f.Id).ToList(),
                        References = work.Group.WorkingRevision?.References?.Select(value => value.ReferenceFileRefId).ToList() ?? []
                    });
                }
                await _store.Api.Tasks.SubmitDesignAsync(task.BackendId, request, ct);
                _store.ShowToast("已整单提交候选成品。");
            }
            catch (Exception e) { args.Cancel = true; feedback.Text = e.Message; Paint(); }
            finally { deferral.Complete(); }
        };
        if (await UiHelpers.ShowDialogSafeAsync(dialog) == ContentDialogResult.Primary) await _store.LoadLiveTaskDetailAsync(task);
    }

    private async Task CandidateAuditDialog(DesignTask task, ResourceBundleDto bundle, CancellationToken ct)
    {
        if (bundle.Groups.Any(g => g.WorkingRevision is not { SourceStage: "design", Items.Count: > 0 }))
        {
            _store.ShowToast("当前提交没有可确认的设计候选成品。", "warn");
            return;
        }

        var p = _store.Settings.CurrentPalette;
        var layout = new StackPanel { Spacing = 8, Width = 496, Padding = new Thickness(0, 0, 14, 4) };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var reason = new TextBox { Header = "退回说明", PlaceholderText = "仅退回时填写" };
        var preview = new Border { MinHeight = 38, MaxHeight = 230, Child = TileText("选择某个文件可预览其提交版本。") };
        layout.Children.Add(preview);
        int previewGeneration = 0;
        async Task PreviewFile(long id)
        {
            int generation = ++previewGeneration;
            preview.Child = TileText("正在读取文件预览…");
            try
            {
                var info = await _store.Api.Resources.GetTaskAssetPreviewAsync(id, ct: ct);
                if (info?.DownloadUrl is not { Length: > 0 } url)
                    throw new InvalidOperationException("这个文件没有可用预览。");
                var bytes = await _store.Api.Transfer.DownloadPreviewImageBytesAsync(url, ct: ct);
                if (generation == previewGeneration && !ct.IsCancellationRequested)
                    preview.Child = UiHelpers.BuildRemoteImageOrFallback(bytes, () => TileText("该文件格式暂无图片预览。"));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (generation == previewGeneration) preview.Child = TileText(ex.Message); }
        }
        var inputs = new List<(long GroupId, long AssetId, TextBox Note)>();
        var previous = await Task.WhenAll(bundle.Groups.Select(async g => await _store.Api.Resources.ListGroupRevisionsAsync(g.Id, pageSize: 6, ct: ct)));
        for (var i = 0; i < bundle.Groups.Count; i++)
        {
            var group = bundle.Groups[i];
            var latest = group.WorkingRevision!;
            var old = previous[i]?.Items.FirstOrDefault(x => x.Id != latest.Id && x.Status == "rejected");
            var oldByIndex = old?.Items?.OrderBy(x => x.SortOrder).Select(x => x.TaskAssetId).ToList();
            layout.Children.Add(TileText($"{group.SkuCode} · v{latest.RevisionNo} · {latest.Items!.Count} 个有序成品"));
            var files = latest.Items.OrderBy(x => x.SortOrder).Select(x =>
                (Id: x.TaskAssetId, Name: x.File?.FileName ?? x.ItemName ?? $"文件 #{x.TaskAssetId}", Changed: oldByIndex is { } before && (x.SortOrder >= before.Count || before[x.SortOrder] != x.TaskAssetId))).ToList();
            if (latest.SourceTaskAssetId is > 0 and var source)
                files.Insert(0, (source, "源文件 · " + latest.SourceFile?.FileName, old != null && old.SourceTaskAssetId != source));
            foreach (var file in files)
            {
                var itemWrap = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 10, 8),
                    Background = file.Changed ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Bg),
                    BorderBrush = file.Changed ? UiHelpers.Brush(p.AccentLine) : UiHelpers.Brush(p.Line),
                    BorderThickness = file.Changed ? new Thickness(3, 1, 1, 1) : new Thickness(1)
                };
                var itemStack = new StackPanel { Spacing = 6 };
                var headRow = new Grid { ColumnSpacing = 8 };
                headRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                headRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(new TextBlock
                {
                    Text = file.Name,
                    FontSize = S(12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg),
                    TextWrapping = TextWrapping.Wrap
                });
                if (file.Changed)
                    titleRow.Children.Add(UiHelpers.AnchorPill("本次变更", p, S(10.5)));
                headRow.Children.Add(titleRow);

                var button = UiHelpers.GhostButton("预览", p, S(11), () => _ = PreviewFile(file.Id));
                Grid.SetColumn(button, 1);
                headRow.Children.Add(button);
                itemStack.Children.Add(headRow);

                var text = new TextBox { PlaceholderText = "如需退回修改，请填写该文件的具体定位意见" };
                inputs.Add((group.Id, file.Id, text));
                itemStack.Children.Add(text);
                itemWrap.Child = itemStack;
                layout.Children.Add(itemWrap);
            }
        }
        layout.Children.Add(reason);
        layout.Children.Add(feedback);
        var dialog = CandidateDialog("整单核对候选成品", layout, "确认整单定稿", "关闭");
        dialog.SecondaryButtonText = "退回修改";
        var approveKey = Guid.NewGuid().ToString();
        var returnKey = Guid.NewGuid().ToString();
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var done = args.GetDeferral();
            try { await _store.Api.Tasks.ConfirmCandidateDesign(task.BackendId, bundle, approveKey, ct); _store.ShowToast("已整单定稿。"); }
            catch (Exception e) { args.Cancel = true; feedback.Text = e.Message; }
            finally { done.Complete(); }
        };
        dialog.SecondaryButtonClick += async (_, args) =>
        {
            var done = args.GetDeferral();
            try
            {
                if (string.IsNullOrWhiteSpace(reason.Text)) throw new InvalidOperationException("请填写退回说明。");
                await _store.Api.Tasks.ReturnCandidateDesign(task.BackendId, bundle, returnKey, reason.Text.Trim(),
                    inputs.Where(x => !string.IsNullOrWhiteSpace(x.Note.Text)).Select(x => new AuditAssetFeedback(x.GroupId, x.AssetId, x.Note.Text.Trim())), ct);
                _store.ShowToast("已退回，保留本次文件选择。");
            }
            catch (Exception e) { args.Cancel = true; feedback.Text = e.Message; }
            finally { done.Complete(); }
        };
        if (await UiHelpers.ShowDialogSafeAsync(dialog) != ContentDialogResult.None) await _store.LoadLiveTaskDetailAsync(task);
    }

    private ContentDialog CandidateDialog(string title, StackPanel body, string primary, string close)
    {
        return YongboDialog.Create(
            _store.Settings.CurrentPalette,
            XamlRoot,
            title,
            body,
            size: DialogSize.Wide,
            primaryText: primary,
            closeText: close,
            subtitle: "按 SKU 顺序管理候选定稿与审稿意见",
            icon: "tasks");
    }

    private static TextBlock TileText(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap };
}
