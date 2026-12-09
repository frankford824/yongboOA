using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.Core.Services;

namespace YongboOA.App.Views;

/// <summary>
/// 飞书 / Telegram 风格表情与自定义表情包面板：
/// 1. 8 列网格分类表情（常用 / 表情 / 办公 / 手势），自动记录最近使用。
/// 2. 本地自定义表情包（新建/重命名/删除分包、批量导入 PNG/JPG/WEBP/GIF、一键发送至当前会话）。
/// </summary>
public sealed partial class ImView
{
    private readonly StickerPackStore stickerStore = new();
    private Flyout? emojiFlyout;
    private string emojiTab = "recent"; // "recent" | "faces" | "work" | "gestures" | "stickers"
    private string? activeStickerPackId;

    private static readonly (string Key, string Label, string[] Items)[] EmojiCategories =
    [
        ("faces", "表情", [
            "😀", "😃", "😄", "😁", "😆", "😅", "🤣", "😂",
            "🙂", "😉", "😊", "😇", "🥰", "😍", "🤩", "😘",
            "😋", "😜", "🤪", "🤨", "🧐", "🤓", "😎", "🥳",
            "😏", "😒", "😞", "😔", "😟", "😕", "🙁", "😣",
            "😖", "😫", "😩", "🥺", "😢", "😭", "😤", "😠",
            "🤯", "😳", "🥵", "🥶", "😱", "😨", "🤔", "🫡"
        ]),
        ("work", "办公", [
            "✅", "☑️", "✔️", "❌", "⚠️", "🔥", "⭐", "🌟",
            "💡", "📌", "📍", "📎", "📝", "📋", "📊", "📈",
            "📉", "🗂️", "📁", "📦", "🚚", "🏷️", "💰", "🧾",
            "🎨", "🖼️", "✏️", "📐", "🖨️", "💻", "📱", "⏰",
            "⏳", "🔔", "📣", "🎯", "🚀", "🏆", "🎉", "🎊"
        ]),
        ("gestures", "手势", [
            "👍", "👎", "👌", "🤌", "✌️", "🤞", "🤟", "🤘",
            "👏", "🙌", "🫶", "🤝", "🙏", "💪", "✍️", "👀",
            "❤️", "🧡", "💛", "💚", "💙", "💜", "🖤", "🤍",
            "💯", "💢", "💥", "💫", "💦", "💬", "💭", "🆗"
        ])
    ];

    private Flyout BuildEmojiFlyout()
    {
        var flyout = new Flyout
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft
        };
        flyout.Opening += (_, _) =>
        {
            flyout.FlyoutPresenterStyle = UiHelpers.BuildFlyoutPresenterStyle(P, padding: 0);
            flyout.Content = BuildEmojiPickerContent(flyout);
        };
        flyout.Closed += (_, _) => flyout.Content = null;
        emojiFlyout = flyout;
        return flyout;
    }

    private FrameworkElement BuildEmojiPickerContent(Flyout hostFlyout)
    {
        var viewportW = XamlRoot?.Size.Width > 0 ? XamlRoot.Size.Width : 1280;
        var panelW = Math.Clamp(viewportW - 48, 300, 396);
        var panelH = 368.0;

        var root = new Grid
        {
            Width = panelW,
            Height = panelH,
            Background = UiHelpers.Brush(P.Card)
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Tabs
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

        var bodyHost = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10, 8, 10, 8)
        };
        var footerBar = new Grid { Padding = new Thickness(12, 7, 10, 8), ColumnSpacing = 8 };
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var footerHint = new TextBlock
        {
            FontSize = S(11),
            Foreground = UiHelpers.Brush(P.Muted),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        footerBar.Children.Add(footerHint);

        var manageBtn = UiHelpers.GhostButton("管理表情包", P, S(11.5), () =>
        {
            hostFlyout.Hide();
            _ = OpenStickerManagerAsync();
        });
        manageBtn.Padding = new Thickness(8, 3, 8, 3);
        manageBtn.MinHeight = 24;
        Grid.SetColumn(manageBtn, 1);
        footerBar.Children.Add(manageBtn);

        var tabButtons = new List<(string Key, Button Btn)>();
        var tabRow = new Grid { Padding = new Thickness(8, 8, 8, 6), ColumnSpacing = 4 };
        var tabs = new[]
        {
            ("recent", "常用"),
            ("faces", "表情"),
            ("work", "办公"),
            ("gestures", "手势"),
            ("stickers", "表情包")
        };

        void PaintTabState()
        {
            foreach (var (k, b) in tabButtons)
            {
                var active = emojiTab == k;
                b.Background = active ? UiHelpers.Brush(P.AccentSoft) : new SolidColorBrush(Colors.Transparent);
                b.BorderBrush = active ? UiHelpers.Brush(P.AccentLine) : new SolidColorBrush(Colors.Transparent);
                if (b.Content is TextBlock tb)
                {
                    tb.Foreground = UiHelpers.Brush(active ? P.AccentFg : P.Sub);
                    tb.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
        }

        void RenderBody()
        {
            PaintTabState();
            if (emojiTab == "stickers")
            {
                footerHint.Text = "点击表情包直接发送 · 支持 PNG / JPG / WEBP / GIF";
                bodyHost.Content = BuildStickersTabBody(hostFlyout, RenderBody);
                return;
            }

            footerHint.Text = "点击插入到输入框 · 自动记忆常用表情";
            var stack = new StackPanel { Spacing = 10 };
            if (emojiTab == "recent")
            {
                var recents = stickerStore.RecentEmojis;
                if (recents.Count > 0)
                {
                    stack.Children.Add(BuildEmojiGroupTitle("最近使用"));
                    stack.Children.Add(BuildEmojiGrid(recents, hostFlyout));
                }
                stack.Children.Add(BuildEmojiGroupTitle("高频协作"));
                stack.Children.Add(BuildEmojiGrid(["👍", "👏", "😊", "😄", "🙏", "🎉", "✅", "👀", "❤️", "🔥", "👌", "💪", "📌", "📦", "🎨", "🚀"], hostFlyout));
            }
            else
            {
                var cat = EmojiCategories.FirstOrDefault(c => c.Key == emojiTab);
                if (cat.Items != null)
                {
                    stack.Children.Add(BuildEmojiGroupTitle(cat.Label));
                    stack.Children.Add(BuildEmojiGrid(cat.Items, hostFlyout));
                }
            }
            bodyHost.Content = stack;
        }

        for (var i = 0; i < tabs.Length; i++)
        {
            tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (key, label) = tabs[i];
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(4, 5, 4, 5),
                MinHeight = 28,
                MinWidth = 0,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Content = new TextBlock { Text = label, FontSize = S(11.5), HorizontalAlignment = HorizontalAlignment.Center }
            };
            btn.Click += (_, _) => { emojiTab = key; RenderBody(); };
            Grid.SetColumn(btn, i);
            tabRow.Children.Add(btn);
            tabButtons.Add((key, btn));
        }

        var tabBorder = new Border
        {
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = tabRow
        };
        root.Children.Add(tabBorder);

        Grid.SetRow(bodyHost, 1);
        root.Children.Add(bodyHost);

        var footerBorder = new Border
        {
            BorderBrush = UiHelpers.Brush(P.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = UiHelpers.Brush(P.Feed),
            Child = footerBar
        };
        Grid.SetRow(footerBorder, 2);
        root.Children.Add(footerBorder);

        RenderBody();
        return root;
    }

    private TextBlock BuildEmojiGroupTitle(string title) => new()
    {
        Text = title,
        FontSize = S(11),
        FontWeight = FontWeights.SemiBold,
        Foreground = UiHelpers.Brush(P.Muted),
        Margin = new Thickness(2, 0, 0, 2)
    };

    private Grid BuildEmojiGrid(IReadOnlyList<string> emojis, Flyout hostFlyout)
    {
        const int cols = 8;
        var grid = new Grid { ColumnSpacing = 2, RowSpacing = 2 };
        for (var c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rows = (int)Math.Ceiling(emojis.Count / (double)cols);
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });

        for (var i = 0; i < emojis.Count; i++)
        {
            var glyph = emojis[i];
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Padding = new Thickness(0),
                MinWidth = 0,
                MinHeight = 0,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Content = new TextBlock
                {
                    Text = glyph,
                    FontSize = 20,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.Click += (_, _) =>
            {
                InsertEmojiAtCursor(glyph);
                stickerStore.RecordEmoji(glyph);
                hostFlyout.Hide();
            };
            Grid.SetRow(btn, i / cols);
            Grid.SetColumn(btn, i % cols);
            grid.Children.Add(btn);
        }
        return grid;
    }

    private void InsertEmojiAtCursor(string glyph)
    {
        if (!composeBox.IsEnabled) return;
        var start = composeBox.SelectionStart;
        var end = start + composeBox.SelectionLength;
        var current = composeBox.Text ?? "";
        start = Math.Clamp(start, 0, current.Length);
        end = Math.Clamp(end, start, current.Length);
        composeBox.Text = current[..start] + glyph + current[end..];
        composeBox.SelectionStart = start + glyph.Length;
        composeBox.Focus(FocusState.Programmatic);
    }

    private FrameworkElement BuildStickersTabBody(Flyout hostFlyout, Action refresh)
    {
        var packs = stickerStore.Packs;
        var currentPack = packs.FirstOrDefault(p => p.Id == activeStickerPackId) ?? packs.First();
        activeStickerPackId = currentPack.Id;

        var stack = new StackPanel { Spacing = 8 };

        // 分包切换条 + 快速导入按钮
        var packRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        foreach (var pack in packs)
        {
            var active = pack.Id == currentPack.Id;
            var chip = UiHelpers.QuietButton($"{pack.Name} ({pack.Stickers.Count})", P, S(11), active, () =>
            {
                activeStickerPackId = pack.Id;
                refresh();
            });
            chip.Padding = new Thickness(8, 3, 8, 3);
            chip.MinHeight = 24;
            packRow.Children.Add(chip);
        }
        var importQuick = UiHelpers.GhostButton("+ 导入", P, S(11), async () =>
        {
            hostFlyout.Hide();
            await ImportStickersIntoPackAsync(currentPack.Id);
        });
        importQuick.Padding = new Thickness(7, 3, 7, 3);
        importQuick.MinHeight = 24;
        packRow.Children.Add(importQuick);

        stack.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = packRow
        });

        if (currentPack.Stickers.Count == 0)
        {
            stack.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 26, 16, 26),
                Background = UiHelpers.Brush(P.Bg),
                BorderBrush = UiHelpers.Brush(P.Line),
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = $"「{currentPack.Name}」还没有自定义表情",
                            FontSize = S(12.5),
                            FontWeight = FontWeights.SemiBold,
                            Foreground = UiHelpers.Brush(P.Fg),
                            HorizontalAlignment = HorizontalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = "支持批量导入本地 PNG / JPG / WEBP / GIF 表情图，点击即发。",
                            FontSize = S(11),
                            Foreground = UiHelpers.Brush(P.Muted),
                            TextWrapping = TextWrapping.Wrap,
                            TextAlignment = TextAlignment.Center
                        },
                        UiHelpers.PrimaryButton("导入本地表情图", P, S(11.5), async () =>
                        {
                            hostFlyout.Hide();
                            await ImportStickersIntoPackAsync(currentPack.Id);
                        })
                    }
                }
            });
            return stack;
        }

        const int cols = 4;
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        for (var c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = (int)Math.Ceiling(currentPack.Stickers.Count / (double)cols);
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(78) });

        for (var i = 0; i < currentPack.Stickers.Count; i++)
        {
            var sticker = currentPack.Stickers[i];
            var path = stickerStore.GetStickerFilePath(sticker);
            FrameworkElement thumb = File.Exists(path)
                ? new Image
                {
                    Source = new BitmapImage(new Uri(path)),
                    Stretch = Stretch.Uniform,
                    MaxWidth = 64,
                    MaxHeight = 64
                }
                : UiHelpers.Icon("img", 20, UiHelpers.Brush(P.Muted));

            var tile = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Padding = new Thickness(4),
                MinWidth = 0,
                MinHeight = 0,
                CornerRadius = new CornerRadius(9),
                Background = UiHelpers.Brush(P.Bg),
                BorderBrush = UiHelpers.Brush(P.Line),
                BorderThickness = new Thickness(1),
                Content = thumb
            };
            ToolTipService.SetToolTip(tile, $"{sticker.Name}（点击直接发送）");
            tile.Click += (_, _) =>
            {
                hostFlyout.Hide();
                _ = SendStickerAsync(sticker);
            };
            Grid.SetRow(tile, i / cols);
            Grid.SetColumn(tile, i % cols);
            grid.Children.Add(tile);
        }

        stack.Children.Add(grid);
        return stack;
    }

    private async Task SendStickerAsync(StickerItem sticker)
    {
        if (!Own || selected is not { ReadOnly: false } room || lifetime == null || cache == null) return;
        var filePath = stickerStore.GetStickerFilePath(sticker);
        if (!File.Exists(filePath))
        {
            ShowNotice("该表情本地文件已丢失，请重新导入。", true);
            return;
        }

        var ct = lifetime.Token;
        try
        {
            ShowNotice($"正在发送表情「{sticker.Name}」…");
            var uploaded = await api.Upload(room.Id, filePath, ct);
            if (!Own || selected?.Id != room.Id) return;
            cache.Queue(room.Id, Guid.NewGuid().ToString(), "", replyTo, uploaded);
            ClearQuote();
            before = long.MaxValue;
            older = false;
            RenderChannels();
            RenderConversation();
            await Sync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (Own) ShowNotice("发送表情失败：" + ex.Message, true); }
    }

    private async Task ImportStickersIntoPackAsync(string packId)
    {
        try
        {
            var picker = new FileOpenPicker();
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif" })
                picker.FileTypeFilter.Add(ext);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentApp.MainWindow));
            var picked = await picker.PickMultipleFilesAsync();
            if (picked == null || picked.Count == 0) return;

            var added = stickerStore.ImportStickers(packId, picked.Select(f => f.Path));
            if (added.Count > 0)
            {
                emojiTab = "stickers";
                activeStickerPackId = packId;
                ShowNotice($"已导入 {added.Count} 张自定义表情，打开表情面板即可点击发送");
            }
            else
            {
                ShowNotice("未找到可导入的有效图片文件（单张不超过 20 MB）", true);
            }
        }
        catch (Exception ex) { ShowNotice("导入表情失败：" + ex.Message, true); }
    }

    private async Task OpenStickerManagerAsync()
    {
        if (!Own) return;
        var body = new StackPanel { Spacing = 12 };
        var packsBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var packActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var stickersGridHost = new StackPanel { Spacing = 8 };
        var newPackInput = new TextBox { PlaceholderText = "新建表情包名称（如：设计梗图 / 客户常用）", FontSize = S(12.5) };
        var feedback = new TextBlock { FontSize = S(11.5), Foreground = UiHelpers.Brush(P.Sub), TextWrapping = TextWrapping.Wrap };

        var createRow = new Grid { ColumnSpacing = 8 };
        createRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        createRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        createRow.Children.Add(newPackInput);

        void PaintManager()
        {
            var packs = stickerStore.Packs;
            var current = packs.FirstOrDefault(x => x.Id == activeStickerPackId) ?? packs.First();
            activeStickerPackId = current.Id;

            packsBar.Children.Clear();
            foreach (var pack in packs)
            {
                var active = pack.Id == current.Id;
                var chip = UiHelpers.QuietButton($"{pack.Name} ({pack.Stickers.Count})", P, S(12), active, () =>
                {
                    activeStickerPackId = pack.Id;
                    PaintManager();
                });
                packsBar.Children.Add(chip);
            }

            packActions.Children.Clear();
            packActions.Children.Add(UiHelpers.PrimaryButton("+ 批量导入图片", P, S(12), async () =>
            {
                await ImportStickersIntoPackAsync(current.Id);
                PaintManager();
            }));
            packActions.Children.Add(UiHelpers.QuietButton("重命名分包", P, S(12), false, () =>
            {
                var nextName = newPackInput.Text.Trim();
                if (nextName.Length == 0) { feedback.Text = "请在上方输入框填写新名称后再点「重命名分包」。"; return; }
                stickerStore.RenamePack(current.Id, nextName);
                newPackInput.Text = "";
                feedback.Text = $"已重命名为「{nextName}」。";
                PaintManager();
            }));
            if (packs.Count > 1 || current.Stickers.Count > 0)
            {
                packActions.Children.Add(UiHelpers.DangerButton("删除当前分包", P, S(12), () =>
                {
                    stickerStore.DeletePack(current.Id);
                    activeStickerPackId = null;
                    feedback.Text = "已删除该表情包。";
                    PaintManager();
                }));
            }

            stickersGridHost.Children.Clear();
            if (current.Stickers.Count == 0)
            {
                stickersGridHost.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(16, 24, 16, 24),
                    Background = UiHelpers.Brush(P.Bg),
                    BorderBrush = UiHelpers.Brush(P.Line),
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock
                    {
                        Text = "该分包暂无表情图，点击「+ 批量导入图片」添加本地 PNG / JPG / WEBP / GIF。",
                        FontSize = S(12),
                        Foreground = UiHelpers.Brush(P.Muted),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextWrapping = TextWrapping.Wrap
                    }
                });
                return;
            }

            const int cols = 5;
            var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            for (var c = 0; c < cols; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var rows = (int)Math.Ceiling(current.Stickers.Count / (double)cols);
            for (var r = 0; r < rows; r++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var i = 0; i < current.Stickers.Count; i++)
            {
                var item = current.Stickers[i];
                var path = stickerStore.GetStickerFilePath(item);
                var cardStack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
                cardStack.Children.Add(new Border
                {
                    Width = 72,
                    Height = 72,
                    CornerRadius = new CornerRadius(8),
                    Background = UiHelpers.Brush(P.Card),
                    BorderBrush = UiHelpers.Brush(P.Line),
                    BorderThickness = new Thickness(1),
                    Child = File.Exists(path)
                        ? new Image { Source = new BitmapImage(new Uri(path)), Stretch = Stretch.Uniform, Margin = new Thickness(4) }
                        : UiHelpers.Icon("img", 20, UiHelpers.Brush(P.Muted))
                });
                cardStack.Children.Add(new TextBlock
                {
                    Text = item.Name,
                    FontSize = S(10.5),
                    Foreground = UiHelpers.Brush(P.Sub),
                    MaxWidth = 78,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                cardStack.Children.Add(BuildTinyLink("移除", () =>
                {
                    stickerStore.RemoveSticker(current.Id, item.Id);
                    PaintManager();
                }));

                var tile = new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(6),
                    Background = UiHelpers.Brush(P.Bg),
                    BorderBrush = UiHelpers.Brush(P.Line),
                    BorderThickness = new Thickness(1),
                    Child = cardStack
                };
                Grid.SetRow(tile, i / cols);
                Grid.SetColumn(tile, i % cols);
                grid.Children.Add(tile);
            }
            stickersGridHost.Children.Add(grid);
        }

        var createBtn = UiHelpers.QuietButton("新建分包", P, S(12), false, () =>
        {
            var name = newPackInput.Text.Trim();
            if (name.Length == 0) { feedback.Text = "请输入新表情包名称。"; return; }
            var created = stickerStore.CreatePack(name);
            activeStickerPackId = created.Id;
            newPackInput.Text = "";
            feedback.Text = $"已创建表情包「{created.Name}」。";
            PaintManager();
        });
        Grid.SetColumn(createBtn, 1);
        createRow.Children.Add(createBtn);

        body.Children.Add(createRow);
        body.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = packsBar
        });
        body.Children.Add(packActions);
        body.Children.Add(stickersGridHost);
        body.Children.Add(feedback);

        PaintManager();
        var dlg = YongboDialog.Create(
            P,
            XamlRoot,
            "自定义表情包管理",
            body,
            DialogSize.Wide,
            closeText: "完成",
            subtitle: "本地保存、随时在工作频道与私聊中一键发送",
            icon: "smile");
        await YongboDialog.ShowAsync(dlg);
    }
}
