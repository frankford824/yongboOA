using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>资产工作台：真实网盘文件列表 + 上传目录选择 + 右侧常驻实时上传队列。</summary>
public sealed class AssetWorkbenchView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly ScrollViewer _galleryScroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Grid _dockHost = new();
    private readonly StackPanel _uploadItemsStack = new() { Spacing = 0, Padding = new Thickness(12, 6, 12, 12) };
    private readonly ScrollViewer _uploadScroller;
    private TextBlock? _summaryText;
    private bool _stacked;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public AssetWorkbenchView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();
        _uploadScroller = new ScrollViewer
        {
            Content = _uploadItemsStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        SizeChanged += (_, e) =>
        {
            var nextStacked = e.NewSize.Width > 0 && e.NewSize.Width < 940;
            if (nextStacked != _stacked)
            {
                _stacked = nextStacked;
                Rebuild();
            }
        };

        _store.UploadsTicked += OnUploadsTicked;
        Unloaded += (_, _) => _store.UploadsTicked -= OnUploadsTicked;

        Rebuild();
    }

    private void OnUploadsTicked() => UiDispatch.Run(_dq, "AssetWorkbenchView.RefreshUploadList", RefreshUploadList);

    public void Rebuild()
    {
        var p = _store.Settings.CurrentPalette;
        Children.Clear();
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();

        if (_stacked)
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(300) });
            Grid.SetRow(_galleryScroller, 0);
            Grid.SetRow(_dockHost, 1);
            Grid.SetColumn(_galleryScroller, 0);
            Grid.SetColumn(_dockHost, 0);
        }
        else
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            Grid.SetColumn(_galleryScroller, 0);
            Grid.SetColumn(_dockHost, 1);
            Grid.SetRow(_galleryScroller, 0);
            Grid.SetRow(_dockHost, 0);
        }

        BuildGallery(p);
        BuildDock(p);

        Children.Add(_galleryScroller);
        Children.Add(_dockHost);
    }

    private void BuildGallery(ThemePalette p)
    {
        var root = new StackPanel { Spacing = 16, Padding = new Thickness(24, 22, 24, 28) };

        var hero = new Grid { ColumnSpacing = 14 };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 6 };
        left.Children.Add(new TextBlock { Text = "资产工作台", FontSize = S(22), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        left.Children.Add(new TextBlock
        {
            Text = "选择本地目录即可高速直传，失败项支持单独重试；切换其它页面时队列继续运行。",
            FontSize = S(13.5),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        hero.Children.Add(left);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };
        actions.Children.Add(UiHelpers.PrimaryButton("选择目录上传", p, S(13), () => _store.RequestLocalFolderPick()));
        actions.Children.Add(UiHelpers.QuietButton("刷新网盘", p, S(12.5), false, () => _ = _store.RefreshLiveWorkbenchAsync()));
        Grid.SetColumn(actions, 1);
        hero.Children.Add(actions);
        root.Children.Add(hero);

        var bannerCard = UiHelpers.ModuleBannerCard(
            _store.GetModuleBanner(OaModule.Assets),
            p,
            S(12.5),
            onRetry: () => _ = _store.RefreshLiveWorkbenchAsync());
        if (bannerCard != null) root.Children.Add(bannerCard);

        if (_store.UploadDirectories.Count > 0)
        {
            var dirRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            dirRow.Children.Add(new TextBlock
            {
                Text = "目标上传目录：",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Sub),
                VerticalAlignment = VerticalAlignment.Center
            });
            foreach (var dir in _store.UploadDirectories.Take(8))
            {
                var capturedId = dir.Id;
                var active = _store.ActiveUploadDirectoryId == dir.Id;
                dirRow.Children.Add(UiHelpers.QuietButton(dir.Name, p, S(11.5), active, () =>
                {
                    _store.ActiveUploadDirectoryId = capturedId;
                    Rebuild();
                }));
            }
            root.Children.Add(new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = dirRow
            });
        }

        if (_store.LiveDriveFiles.Count > 0)
        {
            var driveTable = new StackPanel { Spacing = 0 };
            for (var i = 0; i < _store.LiveDriveFiles.Count; i++)
            {
                var f = _store.LiveDriveFiles[i];
                var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { Spacing = 2 };
                info.Children.Add(new TextBlock { Text = f.OriginalFilename, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                info.Children.Add(new TextBlock { Text = $"#{f.Id} · {f.MimeType}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
                row.Children.Add(info);

                var sz = new TextBlock { Text = WorkspaceStore.FormatBytes(f.FileSize), FontFamily = FontCatalog.MonospaceFont, FontSize = S(12), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(sz, 1);
                row.Children.Add(sz);

                var pill = UiHelpers.StatusPill(string.IsNullOrWhiteSpace(f.QcStatus) ? "已入库" : f.QcStatus, p, S(10.5));
                Grid.SetColumn(pill, 2);
                row.Children.Add(pill);

                driveTable.Children.Add(new Border
                {
                    BorderBrush = i < _store.LiveDriveFiles.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = i < _store.LiveDriveFiles.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                    Child = row
                });
            }
            root.Children.Add(UiHelpers.Card(driveTable, p, new Thickness(0)));
        }
        else
        {
            var emptyBox = new StackPanel { Spacing = 8, Padding = new Thickness(20, 32, 20, 32), HorizontalAlignment = HorizontalAlignment.Center };
            emptyBox.Children.Add(UiHelpers.Icon("folder", S(24), UiHelpers.Brush(p.Muted)));
            emptyBox.Children.Add(new TextBlock
            {
                Text = "当前网盘暂无文件",
                FontSize = S(14),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            emptyBox.Children.Add(new TextBlock
            {
                Text = "点击右上角「选择目录上传」即可将本地文件上传至永箔资产库。",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Sub),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            root.Children.Add(UiHelpers.Card(emptyBox, p));
        }

        _galleryScroller.Content = root;
    }

    private void BuildDock(ThemePalette p)
    {
        _dockHost.Children.Clear();
        _dockHost.RowDefinitions.Clear();
        _dockHost.Background = UiHelpers.Brush(p.Feed);
        _dockHost.BorderBrush = UiHelpers.Brush(p.Line);
        _dockHost.BorderThickness = _stacked ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);

        _dockHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _dockHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _dockHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headStack = new StackPanel { Spacing = 4, Padding = new Thickness(14, 16, 14, 10) };
        headStack.Children.Add(new TextBlock
        {
            Text = "上传队列",
            FontSize = S(15),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        _summaryText = new TextBlock
        {
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Muted)
        };
        headStack.Children.Add(_summaryText);

        _dockHost.Children.Add(new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = headStack
        });

        Grid.SetRow(_uploadScroller, 1);
        _dockHost.Children.Add(_uploadScroller);

        var footRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(12) };
        footRow.Children.Add(UiHelpers.PrimaryButton("只重试失败项", p, S(12.5), () => _store.RetryFailedUploads()));
        footRow.Children.Add(UiHelpers.QuietButton("清理已完成", p, S(12), false, () => _store.ClearCompletedUploads()));

        var footBorder = new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = footRow
        };
        Grid.SetRow(footBorder, 2);
        _dockHost.Children.Add(footBorder);

        RefreshUploadList();
    }

    private void RefreshUploadList()
    {
        var p = _store.Settings.CurrentPalette;
        var (run, bad, done) = _store.UploadSummary;
        if (_summaryText != null)
            _summaryText.Text = $"{run} 个进行中 · {bad} 个失败 · {done} 个完成";

        _uploadItemsStack.Children.Clear();
        if (_store.Uploads.Count == 0)
        {
            _uploadItemsStack.Children.Add(new TextBlock
            {
                Text = "队列为空，选择本地目录即可开始上传。",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(2, 14, 2, 14)
            });
            return;
        }

        for (var i = 0; i < _store.Uploads.Count; i++)
        {
            var u = _store.Uploads[i];
            var itemStack = new StackPanel { Spacing = 4, Padding = new Thickness(0, 10, 0, 10) };

            var top = new Grid { ColumnSpacing = 8 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            top.Children.Add(new TextBlock
            {
                Text = u.Name,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            var pillText = u.State == "上传中" ? $"{Math.Round(u.Progress):F0}%" : u.State;
            var pill = UiHelpers.StatusPill(pillText, p, S(10));
            Grid.SetColumn(pill, 1);
            top.Children.Add(pill);
            itemStack.Children.Add(top);

            itemStack.Children.Add(new TextBlock
            {
                Text = u.Size,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted)
            });

            var track = new Grid
            {
                Height = 4,
                Margin = new Thickness(0, 4, 0, 0),
                CornerRadius = new CornerRadius(2),
                Background = UiHelpers.Brush(26, 128, 128, 128)
            };
            var ratio = Math.Clamp(u.Progress / 100.0, 0, 1);
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, ratio), GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1.0 - ratio), GridUnitType.Star) });
            track.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(2),
                Background = u.State == "失败" ? UiHelpers.Brush(p.Bad) : UiHelpers.ProgressGradient(p)
            });
            itemStack.Children.Add(track);

            _uploadItemsStack.Children.Add(new Border
            {
                BorderBrush = i < _store.Uploads.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.Uploads.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = itemStack
            });
        }
    }
}
