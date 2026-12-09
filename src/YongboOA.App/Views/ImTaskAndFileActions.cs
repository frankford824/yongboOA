using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;

public sealed partial class ImView
{
    private async Task ComposeTask(ImMessage? message = null)
    {
        if (!Own || selected is not { ReadOnly: false } conversation) return;
        var draft = new TaskComposeDraft { Conversation = conversation.Id };
        if (message != null)
        {
            draft.SourceMessage = message.Seq;
            draft.Requirement = message.Body;
            var sourceId = message.ChatFile > 0 ? -message.ChatFile : message.Asset;
            if (sourceId != 0 && !message.Revoked)
                draft.Files.Add(new(conversation.Id, message.Seq, sourceId, message.AssetName ?? "会话附件"));
            if (cache != null)
                draft.CandidateFiles = cache.Messages(conversation.Id)
                    .Where(candidate => !candidate.Revoked && (candidate.Asset > 0 || candidate.ChatFile > 0))
                    .TakeLast(12)
                    .Select(candidate => new TaskSourceFile(conversation.Id, candidate.Seq,
                        candidate.ChatFile > 0 ? -candidate.ChatFile : candidate.Asset, candidate.AssetName ?? "会话附件"))
                    .ToList();
        }
        await TaskComposer.Show(store, XamlRoot, draft);
        await Sync();
    }

    private async Task UploadChatFile()
    {
        if (!Own || selected is not { ReadOnly: false } room || lifetime == null) return;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentApp.MainWindow));
            var files = await picker.PickMultipleFilesAsync();
            if (files == null || files.Count == 0 || !Own || selected?.Id != room.Id) return;
            var paths = files.Select(f => f.Path).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            await UploadAndAttachFilesAsync(room, paths);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowNotice(e.Message, true); }
    }

    /// <summary>拦截剪贴板粘贴（支持资源管理器复制的文件/图片，以及 Win+Shift+S / 微信截图等位图）。</summary>
    private async Task<bool> HandleClipboardPasteAsync()
    {
        if (!Own || selected is not { ReadOnly: false } room || lifetime == null) return false;
        try
        {
            var data = Clipboard.GetContent();
            if (data == null) return false;

            // 1. 复制的文件 / 图片（资源管理器 Ctrl+C）
            if (data.Contains(StandardDataFormats.StorageItems))
            {
                var items = await data.GetStorageItemsAsync();
                var paths = items.OfType<IStorageFile>()
                    .Select(f => f.Path)
                    .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
                    .ToList();
                if (paths.Count > 0)
                {
                    await UploadAndAttachFilesAsync(room, paths);
                    return true;
                }
            }

            // 2. 剪贴板位图 / 截图（Win+Shift+S / PrtSc / 浏览器复制图像 / PS 复制）
            if (data.Contains(StandardDataFormats.Bitmap))
            {
                var bmpRef = await data.GetBitmapAsync();
                if (bmpRef == null) return false;
                var pasteDir = Path.Combine(Path.GetTempPath(), "YongboOA", "im-paste");
                Directory.CreateDirectory(pasteDir);
                var filePath = Path.Combine(pasteDir, $"截图_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");

                using (var srcStream = await bmpRef.OpenReadAsync())
                {
                    var decoder = await BitmapDecoder.CreateAsync(srcStream);
                    using var softwareBitmap = await decoder.GetSoftwareBitmapAsync();
                    var folder = await StorageFolder.GetFolderFromPathAsync(pasteDir);
                    var outFile = await folder.CreateFileAsync(Path.GetFileName(filePath), CreationCollisionOption.ReplaceExisting);
                    using var outStream = await outFile.OpenAsync(FileAccessMode.ReadWrite);
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream);
                    encoder.SetSoftwareBitmap(softwareBitmap);
                    await encoder.FlushAsync();
                }

                await UploadSingleChatFileAsync(room, filePath, previewPath: filePath);
                return true;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            ShowNotice($"粘贴图片或文件失败：{e.Message}", true);
            return true;
        }
        return false;
    }

    private async Task UploadSingleChatFileAsync(ImConversation room, string filePath, string? previewPath = null)
    {
        if (!Own || selected?.Id != room.Id || lifetime == null) return;
        var ct = lifetime.Token;
        var fileName = Path.GetFileName(filePath);
        try
        {
            ShowNotice($"正在上传「{fileName}」…");
            var result = await api.Upload(room.Id, filePath, ct);
            if (Own && selected?.Id == room.Id)
            {
                SetAttachment(result, previewPath ?? (IsImageFileName(filePath) ? filePath : null));
                composeBox.Focus(FocusState.Programmatic);
                ShowNotice($"已添加「{result.Name}」，按 Enter 即可发送。");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowNotice($"上传失败：{e.Message}", true); }
    }

    private async Task UploadAndAttachFilesAsync(ImConversation room, IReadOnlyList<string> filePaths)
    {
        if (filePaths.Count == 0 || !Own || selected?.Id != room.Id || lifetime == null) return;
        if (filePaths.Count == 1)
        {
            await UploadSingleChatFileAsync(room, filePaths[0]);
            return;
        }

        // 多文件粘贴/拖拽：列出文件名确认后依次上传并发送，避免误发
        var listPanel = new StackPanel { Spacing = 6, MaxWidth = 420 };
        listPanel.Children.Add(new TextBlock
        {
            Text = $"即将向「{room.Name}」发送以下 {filePaths.Count} 个文件：",
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(P.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        var itemsHost = new StackPanel { Spacing = 4 };
        foreach (var path in filePaths.Take(12))
        {
            var info = new FileInfo(path);
            var sizeStr = info.Exists ? FormatFileSize(info.Length) : "";
            itemsHost.Children.Add(new TextBlock
            {
                Text = $"• {Path.GetFileName(path)}" + (string.IsNullOrEmpty(sizeStr) ? "" : $"（{sizeStr}）"),
                FontSize = S(12),
                Foreground = UiHelpers.Brush(P.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        if (filePaths.Count > 12)
        {
            itemsHost.Children.Add(new TextBlock
            {
                Text = $"… 以及其余 {filePaths.Count - 12} 个文件",
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(P.Muted)
            });
        }
        listPanel.Children.Add(new ScrollViewer { Content = itemsHost, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var dialog = CreateStyledDialog($"发送 {filePaths.Count} 个文件", listPanel, "立即发送", null, "取消");
        if (await UiHelpers.ShowDialogSafeAsync(dialog) != ContentDialogResult.Primary) return;
        if (!Own || selected?.Id != room.Id || lifetime == null || cache == null) return;

        var ct = lifetime.Token;
        var sent = 0;
        for (var i = 0; i < filePaths.Count; i++)
        {
            var path = filePaths[i];
            try
            {
                ShowNotice($"正在上传并发送 ({i + 1}/{filePaths.Count})：{Path.GetFileName(path)}…");
                var uploaded = await api.Upload(room.Id, path, ct);
                cache.Queue(room.Id, Guid.NewGuid().ToString(), "", 0, uploaded);
                sent++;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                ShowNotice($"第 {i + 1} 个文件上传失败：{e.Message}", true);
            }
        }
        if (sent > 0 && Own)
        {
            before = long.MaxValue;
            older = false;
            RenderConversation();
            DispatcherQueue.TryEnqueue(() => historyScroll.ChangeView(null, historyScroll.ScrollableHeight, null, true));
            ShowNotice($"已加入发送队列：{sent} 个文件。");
            _ = Sync();
        }
    }

    private static string FormatFileSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024.0):0.##} MB"
    };

    private async Task SaveChatFile(long conversation, long seq, string name, TextBlock feedback)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        try
        {
            var picker = new FileSavePicker();
            var ext = Path.GetExtension(name);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".bin";
            picker.SuggestedFileName = Path.GetFileNameWithoutExtension(name);
            picker.FileTypeChoices.Add("原始文件", new[] { ext });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentApp.MainWindow));
            var destination = await picker.PickSaveFileAsync();
            if (destination == null || !Own) return;
            var temporary = destination.Path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                feedback.Text = "正在下载…";
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                    await api.DownloadChatFile(conversation, seq, stream, ct);
                File.Move(temporary, destination.Path, overwrite: true);
                feedback.Text = "已保存 " + destination.Name;
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { feedback.Text = e.Message; }
    }

    private FrameworkElement BuildBusinessCardWidget(ImMessage card)
    {
        var (icon, tag) = card.CardKind switch
        {
            "task" => ("todo", "设计任务"),
            "sku" => ("box", "SKU 资产"),
            _ => ("doc", "费用审批")
        };

        var grid = new Grid { ColumnSpacing = 10, MinWidth = 220 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(8),
            Background = UiHelpers.Brush(P.AccentSoft),
            BorderBrush = UiHelpers.Brush(P.AccentLine),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = UiHelpers.Icon(icon, 15, UiHelpers.Brush(P.AccentFg))
        };
        grid.Children.Add(badge);

        var textCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        textCol.Children.Add(new TextBlock
        {
            Text = tag,
            FontSize = S(10.5),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(P.AccentFg)
        });
        textCol.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(card.CardTitle) ? (card.CardId ?? "点击查看") : card.CardTitle,
            FontSize = S(12.5),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(P.Fg),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(textCol, 1);
        grid.Children.Add(textCol);

        var chev = UiHelpers.Icon("chevron.right", 11, UiHelpers.Brush(P.Muted));
        Grid.SetColumn(chev, 2);
        grid.Children.Add(chev);

        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(9),
            Background = UiHelpers.Brush(P.Bg),
            BorderBrush = UiHelpers.Brush(P.LineStrong),
            BorderThickness = new Thickness(1),
            Content = grid
        };
        btn.Click += (_, _) => _ = OpenBusinessCard(card);
        return btn;
    }

    private async Task OpenBusinessCard(ImMessage card)
    {
        if (!Own || lifetime == null || card.CardId is not { Length: > 0 } key) return;
        try
        {
            var ct = lifetime.Token;
            if (card.CardKind == "sku")
            {
                OpenQuickLookup("sku");
                quickInput.Text = key;
                await RunQuickLookupAsync();
                return;
            }

            string title, info;
            if (card.CardKind == "task" && long.TryParse(key, out var id))
            {
                var detail = await store.Api.Tasks.GetTaskDetailAsync(id, ct);
                var task = detail?.Task ?? throw new InvalidOperationException("没有可见的任务详情。");
                title = task.TaskNo + " · " + (task.ProductNameSnapshot ?? card.CardTitle);
                info = $"状态：{task.TaskStatus}   SKU：{task.PrimarySkuCode ?? task.SkuCode ?? "—"}";
                var index = store.Tasks.FindIndex(item => item.BackendId == id);
                if (index >= 0)
                {
                    store.OpenTaskTab(index);
                    return;
                }
            }
            else if (card.CardKind == "expense")
            {
                var document = await store.Api.Finance.GetDocumentAsync(key, ct: ct)
                    ?? throw new InvalidOperationException("没有可见的费用单。");
                title = document.DisplayTitle;
                info = $"申请人：{document.ApplicantName ?? "—"}\n状态：{document.State}\n金额：¥{document.EffectiveAmountCents / 100m:N2}";
            }
            else return;

            if (!Own) return;
            var dialog = CreateStyledDialog(title, new TextBlock
            {
                Text = info, TextWrapping = TextWrapping.Wrap, MaxWidth = 460
            }, null, null, "关闭");
            await UiHelpers.ShowDialogSafeAsync(dialog);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowNotice(e.Message, true); }
    }

    private async Task ShareBusinessCard(ImConversation conversation)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        var kind = new ComboBox { Header = "类型", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "任务", "SKU", "费用单" }, SelectedIndex = 0 };
        var id = new TextBox { Header = "对象编号", PlaceholderText = "任务 ID、SKU 编码或费用单编号" };
        var layout = new StackPanel { Spacing = 8, MinWidth = 340 };
        layout.Children.Add(kind);
        layout.Children.Add(id);
        var dlg = CreateStyledDialog("分享业务卡片", layout, "分享", null, "取消");
        if (await UiHelpers.ShowDialogSafeAsync(dlg) != ContentDialogResult.Primary || id.Text.Trim().Length == 0 || !Own) return;
        string code = id.Text.Trim();
        string tag = kind.SelectedIndex == 0 ? "task" : kind.SelectedIndex == 1 ? "sku" : "expense";
        await RunChatAction(() => api.SendCard(conversation.Id, Guid.NewGuid().ToString(), tag, code, code, ct));
    }
}
