using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using YongboOA.App.Controls;
using YongboOA.Core.Api;

namespace YongboOA.App.Views;

public sealed partial class ImView
{
    private readonly TextBlock pinnedText = new();
    private readonly Border pinnedStrip = new() { Visibility = Visibility.Collapsed };
    private readonly Border attachmentStrip = new() { Visibility = Visibility.Collapsed };
    private readonly Border attachmentThumbHost = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock attachmentText = new();
    private readonly TextBlock attachmentSubText = new();
    private readonly Dictionary<long, (string Text, long Reply, string Quote, ImAttachment? Asset, string? PreviewPath)> drafts = [];
    private readonly Dictionary<long, long> reportedReads = [];
    private Button chatSettings = null!;
    private long replyTo;
    private ImAttachment? attachment;
    private string? attachmentPreviewPath;

    private static void AddMenuItem(MenuFlyout menu, string label, Action action)
    {
        var item = new MenuFlyoutItem { Text = label };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private async Task RunChatAction(Func<Task> action)
    {
        try
        {
            await action();
            await Sync();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowNotice(e.Message, true); }
    }

    private MenuFlyout ChatSettingsMenu(ImConversation conversation)
    {
        var menu = new MenuFlyout();
        var ct = lifetime?.Token ?? new CancellationToken(true);
        AddMenuItem(menu, conversation.Pinned ? "取消会话置顶" : "置顶会话",
            () => _ = RunChatAction(() => api.UpdateState(conversation.Id, ct, pinned: !conversation.Pinned)));
        AddMenuItem(menu, conversation.Muted ? "取消静音" : "静音会话",
            () => _ = RunChatAction(() => api.UpdateState(conversation.Id, ct, muted: !conversation.Muted)));
        AddMenuItem(menu, "共享文件", () => _ = ShowSharedFiles(conversation));
        if (!conversation.ReadOnly)
            AddMenuItem(menu, "分享业务卡片", () => _ = ShareBusinessCard(conversation));
        if (conversation.Kind == "group")
            AddMenuItem(menu, "群聊资料", () => _ = ShowGroup(conversation));
        return menu;
    }

    private async Task ShowSharedFiles(ImConversation conversation)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        var files = new StackPanel { MinWidth = 340, Spacing = 8 };
        var feedback = new TextBlock { Foreground = UiHelpers.Brush(P.Muted), TextWrapping = TextWrapping.Wrap };
        var more = new Button { Content = "加载更早的文件", FontSize = S(12) };
        var layout = new StackPanel { Spacing = 8 };
        layout.Children.Add(new ScrollViewer { MaxHeight = 390, Content = files, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        layout.Children.Add(feedback);
        layout.Children.Add(more);
        long before = 0;
        more.Click += (_, _) => _ = Load();
        await Load();
        if (Own && !ct.IsCancellationRequested)
            await UiHelpers.ShowDialogSafeAsync(CreateStyledDialog($"{conversation.Name} · 共享文件", layout, null, null, "关闭", DialogSize.Wide, icon: "image"));

        async Task Load()
        {
            more.IsEnabled = false;
            try
            {
                var result = await api.Assets(conversation.Id, before, ct);
                if (!Own || ct.IsCancellationRequested) return;
                foreach (var item in result)
                    files.Children.Add(UiHelpers.Card(AssetCard(item, offerPreview: false), P, new Thickness(9), 8));
                if (result.Count > 0) before = result[^1].Seq;
                feedback.Text = files.Children.Count == 0 ? "当前会话没有共享文件。" : "";
                more.Visibility = result.Count == 50 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { feedback.Text = e.Message; }
            finally { more.IsEnabled = true; }
        }
    }

    private void BuildPinnedStrip()
    {
        var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(20, 6, 16, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var open = UiHelpers.GhostButton("", P, S(12), () =>
        {
            if (selected is { PinSeq: > 0 } c) _ = JumpToMessage(c.Id, c.PinSeq);
        });
        pinnedText.TextTrimming = TextTrimming.CharacterEllipsis;
        pinnedText.Foreground = UiHelpers.Brush(P.Fg);
        open.Content = pinnedText;
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.HorizontalContentAlignment = HorizontalAlignment.Left;
        row.Children.Add(open);
        var clear = UiHelpers.GhostButton("取消置顶", P, S(11), () =>
        {
            if (selected is { PinSeq: > 0 } c && lifetime != null)
                _ = RunChatAction(() => api.PinMessage(c.Id, 0, lifetime.Token));
        });
        Grid.SetColumn(clear, 1);
        row.Children.Add(clear);
        pinnedStrip.Child = row;
        pinnedStrip.Background = UiHelpers.Brush(P.AccentSoft);
    }

    private void RefreshPinned(ImConversation? c)
    {
        if (c is not { PinSeq: > 0 })
        {
            pinnedStrip.Visibility = Visibility.Collapsed;
            return;
        }
        pinnedStrip.Visibility = Visibility.Visible;
        if (pinnedStrip.Child is Grid row)
            row.Children[1].Visibility = CanPin(c) ? Visibility.Visible : Visibility.Collapsed;
        var message = cache?.Message(c.Id, c.PinSeq);
        pinnedText.Text = message == null ? "查看置顶消息" : "置顶 · " + MessagePreview(message);
    }

    private static bool CanPin(ImConversation c) => !c.ReadOnly && (c.Kind == "direct" || c.CanInvite);

    private static string MessagePreview(ImMessage m)
    {
        if (m.Revoked) return "此消息已撤回";
        if (m.Body.Length == 0) return m.CardTitle ?? m.AssetName ?? "附件";
        return m.Body.Replace('\r', ' ').Replace('\n', ' ');
    }

    private async Task JumpToMessage(long conversation, long seq)
    {
        if (!Own || selected?.Id != conversation || cache == null) return;
        if (cache.Message(conversation, seq) is not { } record)
        {
            if (lifetime == null) return;
            try
            {
                record = await api.Message(conversation, seq, lifetime.Token);
                if (!Own || selected?.Id != conversation) return;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { ShowNotice(e.Message, true); return; }
            var dialog = CreateStyledDialog(record.Name, new TextBlock
            {
                Text = MessagePreview(record), TextWrapping = TextWrapping.Wrap, MaxWidth = 400
            }, null, null, "关闭");
            await UiHelpers.ShowDialogSafeAsync(dialog);
            return;
        }
        var bubble = timeline.Children.OfType<FrameworkElement>().FirstOrDefault(x => x.Tag is long key && key == seq);
        if (bubble != null)
        {
            bubble.StartBringIntoView();
            return;
        }

        before = seq <= long.MaxValue - 30 ? seq + 30 : long.MaxValue;
        older = true;
        RenderConversation();
        timeline.Children.OfType<FrameworkElement>().FirstOrDefault(x => x.Tag is long key && key == seq)?.StartBringIntoView();
    }

    private async Task EditMessage(ImConversation c, ImMessage m)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        var text = new TextBox { Text = m.Body, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinWidth = 330, MaxHeight = 240 };
        var dialog = CreateStyledDialog("编辑消息", text, "保存修改", null, "取消");
        if (await UiHelpers.ShowDialogSafeAsync(dialog) == ContentDialogResult.Primary && Own)
            await RunChatAction(() => api.Edit(c.Id, m.Seq, text.Text, ct));
    }

    private async Task RemoveMessage(ImConversation c, ImMessage m)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        var dialog = CreateStyledDialog("撤回消息", new TextBlock { Text = "撤回后，会话内其他成员将看到「此消息已撤回」提示。", TextWrapping = TextWrapping.Wrap }, "撤回", null, "取消", DialogSize.Compact, primaryDanger: true);
        if (await UiHelpers.ShowDialogSafeAsync(dialog) == ContentDialogResult.Primary && Own)
            await RunChatAction(() => api.RevokeMessage(c.Id, m.Seq, ct));
    }

    private async Task ForwardMessage(ImConversation c, ImMessage m)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        var target = new ComboBox { Header = "转发到", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = channels.Where(x => !x.ReadOnly).ToList(), DisplayMemberPath = nameof(ImConversation.Name) };
        var layout = new StackPanel { Spacing = 10, MinWidth = 300 };
        layout.Children.Add(new TextBlock { Text = MessagePreview(m), MaxWidth = 370, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap });
        layout.Children.Add(target);
        var dialog = CreateStyledDialog("转发消息", layout, "转发", null, "取消");
        dialog.IsPrimaryButtonEnabled = false;
        target.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = target.SelectedItem != null;
        if (await UiHelpers.ShowDialogSafeAsync(dialog) == ContentDialogResult.Primary && target.SelectedItem is ImConversation to && Own)
        {
            var key = Guid.NewGuid().ToString();
            await RunChatAction(async () =>
            {
                await api.Forward(to.Id, c.Id, m.Seq, key, ct);
                ShowNotice($"已转发到 {to.Name}");
            });
        }
    }

    private void SwitchDraft(long? previous, long? current)
    {
        if (previous is { } id && channels.Any(x => x.Id == id))
            drafts[id] = (composeBox.Text, replyTo, quoteText.Text, attachment, attachmentPreviewPath);
        ClearQuote();
        SetAttachment(null);
        composeBox.Text = "";
        if (current is { } next && drafts.TryGetValue(next, out var draft))
        {
            composeBox.Text = draft.Text;
            replyTo = draft.Reply;
            quoteText.Text = draft.Quote;
            quoteBanner.Visibility = replyTo != 0 ? Visibility.Visible : Visibility.Collapsed;
            SetAttachment(draft.Asset, draft.PreviewPath);
        }
    }

    private void SetAttachment(ImAttachment? value, string? localPreviewPath = null)
    {
        attachment = value;
        attachmentPreviewPath = value == null ? null : localPreviewPath;
        attachmentText.Text = value?.Name ?? "";
        attachmentSubText.Text = value == null ? "" : "已就绪 · 按 Enter 即可发送（可补充文字说明）";

        attachmentThumbHost.Child = null;
        attachmentThumbHost.Visibility = Visibility.Collapsed;
        if (value != null && !string.IsNullOrWhiteSpace(localPreviewPath) && File.Exists(localPreviewPath) && IsImageFileName(localPreviewPath))
        {
            try
            {
                var bmp = new BitmapImage(new Uri(localPreviewPath)) { DecodePixelWidth = 96 };
                attachmentThumbHost.Child = new Image
                {
                    Source = bmp,
                    Width = 44,
                    Height = 44,
                    Stretch = Stretch.UniformToFill
                };
                attachmentThumbHost.Visibility = Visibility.Visible;
            }
            catch
            {
                attachmentThumbHost.Visibility = Visibility.Collapsed;
            }
        }
        attachmentStrip.Visibility = value == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BuildAttachmentStrip()
    {
        var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(10, 7, 10, 7) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        attachmentThumbHost.CornerRadius = new CornerRadius(6);
        attachmentThumbHost.BorderBrush = UiHelpers.Brush(P.LineStrong);
        attachmentThumbHost.BorderThickness = new Thickness(1);
        attachmentThumbHost.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(attachmentThumbHost);

        var textCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        attachmentText.FontSize = S(12.5);
        attachmentText.FontWeight = FontWeights.SemiBold;
        attachmentText.TextTrimming = TextTrimming.CharacterEllipsis;
        attachmentText.Foreground = UiHelpers.Brush(P.Fg);
        attachmentSubText.FontSize = S(11);
        attachmentSubText.Foreground = UiHelpers.Brush(P.Muted);
        attachmentSubText.TextTrimming = TextTrimming.CharacterEllipsis;
        textCol.Children.Add(attachmentText);
        textCol.Children.Add(attachmentSubText);
        Grid.SetColumn(textCol, 1);
        row.Children.Add(textCol);

        var remove = UiHelpers.GhostButton("移除", P, S(11.5), () => SetAttachment(null));
        remove.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(remove, 2);
        row.Children.Add(remove);

        attachmentStrip.Background = ElevatedSurfaceBrush();
        attachmentStrip.BorderBrush = UiHelpers.Brush(P.AccentLine);
        attachmentStrip.BorderThickness = new Thickness(1);
        attachmentStrip.CornerRadius = new CornerRadius(10);
        attachmentStrip.Child = row;
    }

    private static bool IsImageFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp";
    }

    private FrameworkElement AssetCard(ImMessage m, bool offerPreview = true)
    {
        var content = new StackPanel { Spacing = 6 };
        var name = m.AssetName ?? "资产附件";
        var status = new TextBlock { FontSize = S(11), Foreground = UiHelpers.Brush(P.Muted), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (sender, _) =>
        {
            if (sender is TextBlock tb)
                tb.Visibility = string.IsNullOrWhiteSpace(tb.Text) ? Visibility.Collapsed : Visibility.Visible;
        });

        // Telegram / 飞书风格：图片与表情包在聊天气泡内直接渲染高清缩略图，点击放大预览
        if (offerPreview && IsImageFileName(name))
        {
            var thumbHost = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = UiHelpers.Brush(P.Bg),
                BorderBrush = UiHelpers.Brush(P.Line),
                BorderThickness = new Thickness(1),
                MaxWidth = 248,
                MaxHeight = 208,
                MinWidth = 120,
                MinHeight = 76,
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock
                {
                    Text = "加载图片中…",
                    FontSize = S(11),
                    Foreground = UiHelpers.Brush(P.Muted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(14, 20, 14, 20)
                }
            };
            var roomId = m.ChatFile > 0 && selected is { } r ? r.Id : 0;
            var msgSeq = m.Seq;
            var assetId = m.Asset;
            var thumbBtn = new Button
            {
                Padding = new Thickness(0),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(10),
                Content = thumbHost
            };
            thumbBtn.Click += (_, _) => _ = PreviewAsset(roomId > 0 ? 0 : assetId, status, roomId, msgSeq);
            content.Children.Add(thumbBtn);
            _ = LoadInlineThumbnailAsync(thumbHost, assetId, roomId, msgSeq);
        }

        content.Children.Add(new TextBlock { Text = name, FontSize = S(12), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        if (m.ChatFile > 0 && selected is { } room)
        {
            if (offerPreview) buttons.Children.Add(BuildTinyLink("查看大图", () => _ = PreviewAsset(0, status, room.Id, m.Seq)));
            buttons.Children.Add(BuildTinyLink("下载文件", () => _ = SaveChatFile(room.Id, m.Seq, name, status)));
        }
        else
        {
            if (offerPreview) buttons.Children.Add(BuildTinyLink("预览", () => _ = PreviewAsset(m.Asset, status)));
            buttons.Children.Add(BuildTinyLink("下载原图", () => _ = DownloadDeliverableAsync(m.Asset, name, status)));
        }
        content.Children.Add(buttons);
        content.Children.Add(status);
        return content;
    }

    private async Task LoadInlineThumbnailAsync(Border host, long assetId, long conversationId, long seq)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        try
        {
            var url = conversationId > 0
                ? $"/v1/im/conversations/{conversationId}/messages/{seq}/file?preview=1"
                : (await store.Api.Resources.GetTaskAssetPreviewAsync(assetId, ct: ct))?.DownloadUrl;
            if (!Own || ct.IsCancellationRequested || string.IsNullOrWhiteSpace(url)) return;
            var bytes = await store.Api.Transfer.DownloadPreviewImageBytesAsync(url, 8 * 1024 * 1024, ct);
            if (!Own || ct.IsCancellationRequested) return;
            var img = UiHelpers.BuildRemoteImageOrFallback(bytes, () => new TextBlock
            {
                Text = "图片预览不可用",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(P.Muted),
                Margin = new Thickness(12, 16, 12, 16)
            });
            if (img is Image bmp)
            {
                bmp.MaxWidth = 246;
                bmp.MaxHeight = 206;
                bmp.Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform;
            }
            host.MinHeight = 0;
            host.MinWidth = 0;
            host.Child = img;
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (Own) host.Visibility = Visibility.Collapsed;
        }
    }

    private async Task PreviewAsset(long id, TextBlock status, long conversation = 0, long seq = 0)
    {
        if (!Own || lifetime == null) return;
        var ct = lifetime.Token;
        try
        {
            var url = conversation > 0
                ? $"/v1/im/conversations/{conversation}/messages/{seq}/file?preview=1"
                : (await store.Api.Resources.GetTaskAssetPreviewAsync(id, ct: ct))?.DownloadUrl;
            if (!Own || ct.IsCancellationRequested) return;
            if (string.IsNullOrWhiteSpace(url))
            {
                status.Text = "暂无可预览文件";
                return;
            }
            var bytes = await store.Api.Transfer.DownloadPreviewImageBytesAsync(url, ct: ct);
            if (!Own || ct.IsCancellationRequested) return;
            var image = UiHelpers.BuildRemoteImageOrFallback(bytes, () => new TextBlock { Text = "此文件无法在此预览，可下载原图。" });
            var dialog = CreateStyledDialog("附件预览", image, null, null, "关闭", DialogSize.Wide, icon: "eye");
            await UiHelpers.ShowDialogSafeAsync(dialog);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { status.Text = e.Message; }
    }
}
