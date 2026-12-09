using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 统一「设计资产」工作台（OaModule.Assets）：
/// 整合原主站 SKU 资产库 + 独立资产工作台（素材网盘/运营素材/客户端发布素材/全站搜索/压缩包浏览/递归上传交稿闭环/上传台账/目录设置）
/// + 右侧常驻双页签传输中心（上传队列 & 下载中心）与公司内网高速加速开关。
/// </summary>
public sealed class AssetWorkbenchView : Grid
{
    private readonly WorkspaceStore _store;
    private readonly DispatcherQueue _dq;
    private readonly ScrollViewer _mainScroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Grid _dockHost = new();
    private readonly StackPanel _transferItemsStack = new() { Spacing = 0, Padding = new Thickness(12, 6, 12, 12) };
    private readonly ScrollViewer _transferScroller;
    private TextBlock? _dockSummaryText;
    private string _dockTab = "upload"; // upload | download
    private bool _stacked;

    private double S(double baseSize) => _store.Settings.ScaleUi(baseSize);

    public AssetWorkbenchView(WorkspaceStore store)
    {
        _store = store;
        _dq = DispatcherQueue.GetForCurrentThread();
        _transferScroller = new ScrollViewer
        {
            Content = _transferItemsStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        SizeChanged += (_, e) =>
        {
            var nextStacked = e.NewSize.Width > 0 && e.NewSize.Width < 980;
            if (nextStacked != _stacked)
            {
                _stacked = nextStacked;
                Rebuild();
            }
        };

        _store.UploadsTicked += OnTransferTicked;
        _store.DownloadsTicked += OnTransferTicked;
        _store.MonthRolloverConfirmRequested += OnMonthRolloverRequested;
        Unloaded += (_, _) =>
        {
            _store.UploadsTicked -= OnTransferTicked;
            _store.DownloadsTicked -= OnTransferTicked;
            _store.MonthRolloverConfirmRequested -= OnMonthRolloverRequested;
        };

        Rebuild();
    }

    private void OnTransferTicked() => UiDispatch.Run(_dq, "AssetWorkbenchView.RefreshTransferList", RefreshTransferList);

    private void OnMonthRolloverRequested(string expectedMonth, List<UploadedSessionItem> sessions, string? diff, string? orderNo, string? notes)
    {
        UiDispatch.Run(_dq, "AssetWorkbenchView.MonthRollover", () =>
        {
            if (XamlRoot != null)
                _ = AssetWorkbenchDialogs.ShowMonthRolloverConfirmAsync(_store, XamlRoot, expectedMonth, sessions, diff, orderNo, notes);
        });
    }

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
            Grid.SetRow(_mainScroller, 0);
            Grid.SetRow(_dockHost, 1);
            Grid.SetColumn(_mainScroller, 0);
            Grid.SetColumn(_dockHost, 0);
        }
        else
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(348) });
            Grid.SetColumn(_mainScroller, 0);
            Grid.SetColumn(_dockHost, 1);
            Grid.SetRow(_mainScroller, 0);
            Grid.SetRow(_dockHost, 0);
        }

        BuildMainContent(p);
        BuildTransferDock(p);

        Children.Add(_mainScroller);
        Children.Add(_dockHost);
    }

    private void BuildMainContent(ThemePalette p)
    {
        var root = new StackPanel { Spacing = 14, Padding = new Thickness(24, 20, 24, 32) };

        // 1. 顶部栏
        var hero = new Grid { ColumnSpacing = 12 };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleCol = new StackPanel { Spacing = 4 };
        titleCol.Children.Add(new TextBlock { Text = "设计资产中心", FontSize = S(22), FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Fg) });
        titleCol.Children.Add(new TextBlock
        {
            Text = "统一整合 SKU 资产库、运营素材、客户端发布素材、网盘与计件上传交稿闭环。",
            FontSize = S(12.5),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        hero.Children.Add(titleCol);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };
        var lanLabel = _store.LanMediaProbing ? "探测内网中…" : (_store.Settings.LanMediaAccelerationEnabled ? $"⚡ {_store.LanMediaStatusText}" : "云端直连 · 开启内网加速");
        actions.Children.Add(UiHelpers.QuietButton(lanLabel, p, S(11.5), _store.Settings.LanMediaAccelerationEnabled, () => _ = _store.ToggleLanMediaAccelerationAsync()));
        actions.Children.Add(UiHelpers.PrimaryButton("选文件夹上传", p, S(12), () => _store.RequestLocalFolderPick()));
        actions.Children.Add(UiHelpers.QuietButton("选文件", p, S(12), false, () => _store.RequestLocalFilesPick()));
        actions.Children.Add(UiHelpers.QuietButton("刷新", p, S(12), false, () => _ = _store.RefreshUnifiedAssetsWorkbenchAsync()));
        Grid.SetColumn(actions, 1);
        hero.Children.Add(actions);
        root.Children.Add(hero);

        // 2. 5 大子 Tab
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var tabs = new List<(string Key, string Label)>
        {
            ("sku", "SKU 资产库"),
            ("drive", "素材网盘"),
            ("upload", "上传交稿"),
            ("ledger", "上传台账")
        };
        if (_store.CanManageUploadDirectories)
            tabs.Add(("dirs", "目录设置"));

        foreach (var (key, label) in tabs)
        {
            var cap = key;
            tabRow.Children.Add(UiHelpers.QuietButton(label, p, S(12.5), _store.AssetsActiveTab == key, () => _store.SetAssetsActiveTab(cap)));
        }
        root.Children.Add(tabRow);

        var bannerCard = UiHelpers.ModuleBannerCard(_store.GetModuleBanner(OaModule.Assets), p, S(12), onRetry: () => _ = _store.RefreshUnifiedAssetsWorkbenchAsync());
        if (bannerCard != null) root.Children.Add(bannerCard);

        // 3. 当前子 Tab 主体
        switch (_store.AssetsActiveTab)
        {
            case "sku":
                BuildSkuLibraryTab(root, p);
                break;
            case "drive":
                BuildDriveAndMaterialsTab(root, p);
                break;
            case "upload":
                BuildUploadSubmissionTab(root, p);
                break;
            case "ledger":
                BuildUploadLedgerTab(root, p);
                break;
            case "dirs":
                BuildDirectorySettingsTab(root, p);
                break;
        }

        _mainScroller.Content = root;
    }

    // =========================================================================
    // Tab 1: SKU 资产库（主站 ResourceGroupsView 统一集成）
    // =========================================================================
    private void BuildSkuLibraryTab(StackPanel root, ThemePalette p)
    {
        var searchRow = new Grid { ColumnSpacing = 8 };
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var queryBox = new TextBox { PlaceholderText = "搜索 SKU 编码、商品名称或任务号...", Text = _store.AssetsSkuQuery };
        queryBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                _store.AssetsSkuQuery = queryBox.Text.Trim();
                _ = _store.RefreshActiveAssetsTabAsync();
            }
        };
        searchRow.Children.Add(queryBox);
        var searchBtn = UiHelpers.PrimaryButton("搜索 SKU", p, S(12), () =>
        {
            _store.AssetsSkuQuery = queryBox.Text.Trim();
            _ = _store.RefreshActiveAssetsTabAsync();
        });
        Grid.SetColumn(searchBtn, 1);
        searchRow.Children.Add(searchBtn);
        root.Children.Add(searchRow);

        if (_store.AssetSkuGroups.Count == 0)
        {
            root.Children.Add(UiHelpers.Card(new TextBlock
            {
                Text = "暂无匹配的 SKU 资源组，可输入 SKU 编码检索或刷新。",
                FontSize = S(13),
                Foreground = UiHelpers.Brush(p.Muted),
                Margin = new Thickness(8, 20, 8, 20),
                HorizontalAlignment = HorizontalAlignment.Center
            }, p));
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.AssetSkuGroups.Count; i++)
        {
            var g = _store.AssetSkuGroups[i];
            var cap = g;
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 11, 14, 11) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var activeRev = g.FinalizedRevision ?? g.WorkingRevision;
            var skuLabel = string.IsNullOrWhiteSpace(g.SkuCode) ? (g.TaskNo ?? $"#{g.Id}") : g.SkuCode!;
            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(g.ProductName) ? skuLabel : $"{g.ProductName} · {skuLabel}",
                FontSize = S(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = $"组 #{g.Id} · 类型：{g.ScopeKind} · 模式：{activeRev?.Mode ?? "single"} · 负责人：{g.CreatorName ?? "—"}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            row.Children.Add(info);

            var statusPill = UiHelpers.StatusPill(g.FinalizedRevisionId.HasValue ? "已定稿" : (activeRev?.Status ?? "进行中"), p, S(10.5));
            Grid.SetColumn(statusPill, 1);
            row.Children.Add(statusPill);

            var detailBtn = UiHelpers.QuietButton("查看版本", p, S(11.5), _store.SelectedSkuGroupDetail?.Id == g.Id, () => _ = _store.LoadSkuGroupDetailAsync(cap.Id));
            Grid.SetColumn(detailBtn, 2);
            row.Children.Add(detailBtn);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.AssetSkuGroups.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.AssetSkuGroups.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));

        // 选中 SKU 详情与修订版本卡
        if (_store.SelectedSkuGroupDetail is { } detail)
        {
            var dRev = detail.FinalizedRevision ?? detail.WorkingRevision;
            var dTitle = string.IsNullOrWhiteSpace(detail.ProductName) ? (detail.SkuCode ?? $"#{detail.Id}") : $"{detail.ProductName} · {detail.SkuCode}";
            var dStack = new StackPanel { Spacing = 10 };
            dStack.Children.Add(new TextBlock
            {
                Text = $"SKU 详情：{dTitle}（#{detail.Id}）",
                FontSize = S(14.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg)
            });

            var metaLine = $"资源模式：{dRev?.Mode ?? "single"} · 定稿修订号：{detail.FinalizedRevisionId?.ToString() ?? "未定稿"} · 历史版本：{_store.SelectedSkuGroupRevisions.Count} 个";
            dStack.Children.Add(new TextBlock { Text = metaLine, FontSize = S(12), Foreground = UiHelpers.Brush(p.Sub) });

            var assetIds = (dRev?.Items ?? []).Select(x => x.TaskAssetId).Distinct().ToList();
            if (dRev?.SourceTaskAssetId is long srcId && !assetIds.Contains(srcId))
                assetIds.Insert(0, srcId);

            if (assetIds.Count > 0)
            {
                var assetBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                foreach (var aid in assetIds.Take(6))
                {
                    var capturedAid = aid;
                    assetBtns.Children.Add(UiHelpers.QuietButton($"预览资产 #{aid}", p, S(11.5), false, () =>
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var prev = await _store.Api.Resources.GetTaskAssetPreviewAsync(capturedAid);
                                if (!string.IsNullOrWhiteSpace(prev?.DownloadUrl) && XamlRoot != null)
                                    UiDispatch.Run(_dq, "SkuPreview", () => _ = AssetWorkbenchDialogs.ShowImagePreviewAsync(_store, XamlRoot, $"SKU 资产 #{capturedAid}", prev.DownloadUrl!));
                            }
                            catch (Exception ex) { _store.ShowToast($"获取预览失败：{ex.Message}", "warn"); }
                        });
                    }));
                    assetBtns.Children.Add(UiHelpers.PrimaryButton($"下载 #{aid}", p, S(11.5), () =>
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var dl = await _store.Api.Resources.GetTaskAssetDownloadAsync(capturedAid);
                                if (!string.IsNullOrWhiteSpace(dl?.DownloadUrl))
                                    await _store.EnqueueDownloadAsync(string.IsNullOrWhiteSpace(dl.Filename) ? $"sku_asset_{capturedAid}" : dl.Filename!, dl.DownloadUrl!, dl.FileSize, "SKU 资产");
                            }
                            catch (Exception ex) { _store.ShowToast($"下载失败：{ex.Message}", "warn"); }
                        });
                    }));
                }
                dStack.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = assetBtns });
            }

            if (_store.SelectedSkuGroupRevisions.Count > 0)
            {
                foreach (var rev in _store.SelectedSkuGroupRevisions.Take(8))
                {
                    dStack.Children.Add(new TextBlock
                    {
                        Text = $"  • Rev #{rev.RevisionNo} · {rev.Status} · {rev.CreatedByName ?? ""} · {rev.CreatedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? ""}",
                        FontFamily = FontCatalog.MonospaceFont,
                        FontSize = S(11.5),
                        Foreground = UiHelpers.Brush(p.Muted)
                    });
                }
            }

            root.Children.Add(UiHelpers.Card(dStack, p));
        }
    }

    // =========================================================================
    // Tab 2: 素材网盘（上传目录区 / 运营素材区 / 客户端发布素材 / 全站检索）
    // =========================================================================
    private void BuildDriveAndMaterialsTab(StackPanel root, ThemePalette p)
    {
        // 分区切换 + 搜索栏
        var zoneBar = new Grid { ColumnSpacing = 10 };
        zoneBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        zoneBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        zoneBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var zonePills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (zk, zl) in new[]
        {
            ("upload_dirs", "上传目录网盘"),
            ("materials", "运营素材区"),
            ("client_materials", "客户端发布素材"),
            ("overview_search", "全站跨源搜索")
        })
        {
            var cap = zk;
            zonePills.Children.Add(UiHelpers.QuietButton(zl, p, S(11.5), _store.AssetsDriveZone == zk, () => _store.SetAssetsDriveZone(cap)));
        }
        zoneBar.Children.Add(zonePills);

        var qBox = new TextBox { PlaceholderText = "输入文件名、单号、SKU 或创建人关键字...", Text = _store.AssetsSearchQuery };
        qBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                _store.AssetsSearchQuery = qBox.Text.Trim();
                _ = _store.RefreshActiveAssetsTabAsync();
            }
        };
        Grid.SetColumn(qBox, 1);
        zoneBar.Children.Add(qBox);

        var qBtn = UiHelpers.PrimaryButton("搜索", p, S(12), () =>
        {
            _store.AssetsSearchQuery = qBox.Text.Trim();
            _ = _store.RefreshActiveAssetsTabAsync();
        });
        Grid.SetColumn(qBtn, 2);
        zoneBar.Children.Add(qBtn);
        root.Children.Add(zoneBar);

        if (_store.AssetsDriveZone == "upload_dirs")
            BuildUploadDirsDriveZone(root, p);
        else if (_store.AssetsDriveZone == "materials")
            BuildOperationalMaterialsZone(root, p);
        else if (_store.AssetsDriveZone == "client_materials")
            BuildClientMaterialsZone(root, p);
        else
            BuildOverviewSearchZone(root, p);
    }

    private void BuildUploadDirsDriveZone(StackPanel root, ThemePalette p)
    {
        // 目录筛选胶囊
        var dirRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        dirRow.Children.Add(UiHelpers.QuietButton("全部目录", p, S(11.5), _store.AssetsBrowseDirectoryId == null && !_store.AssetsBrowseUnassigned, () => _store.SetAssetsBrowseDirectory(null, false)));
        foreach (var d in _store.DriveDirectories)
        {
            var capId = d.DirectoryId;
            var active = !_store.AssetsBrowseUnassigned && _store.AssetsBrowseDirectoryId == d.DirectoryId;
            dirRow.Children.Add(UiHelpers.QuietButton($"{d.Name} ({d.FileCount})", p, S(11.5), active, () => _store.SetAssetsBrowseDirectory(capId, false)));
        }
        dirRow.Children.Add(UiHelpers.QuietButton("未归属目录", p, S(11.5), _store.AssetsBrowseUnassigned, () => _store.SetAssetsBrowseDirectory(null, true)));
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = dirRow });

        // 面包屑 + 批量操作条
        var actionBar = new Grid { ColumnSpacing = 8 };
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var crumb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        crumb.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_store.AssetsDriveFolderPath) ? "路径：/" : $"路径：/{_store.AssetsDriveFolderPath}",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Sub),
            VerticalAlignment = VerticalAlignment.Center
        });
        if (!string.IsNullOrWhiteSpace(_store.AssetsDriveFolderPath))
        {
            crumb.Children.Add(UiHelpers.QuietButton("返回上级", p, S(11), false, () =>
            {
                var idx = _store.AssetsDriveFolderPath.LastIndexOf('/');
                _store.NavigateDriveFolder(idx > 0 ? _store.AssetsDriveFolderPath[..idx] : "");
            }));
        }
        actionBar.Children.Add(crumb);

        if (_store.SelectedDriveFileIds.Count > 0)
        {
            var bulk = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            bulk.Children.Add(new TextBlock { Text = $"已选 {_store.SelectedDriveFileIds.Count} 项", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.AccentFg), VerticalAlignment = VerticalAlignment.Center });
            bulk.Children.Add(UiHelpers.QuietButton("批量下载", p, S(11.5), false, () => _ = _store.BatchDownloadSelectedDriveFilesAsync()));
            bulk.Children.Add(UiHelpers.QuietButton("批量移动", p, S(11.5), false, () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchMoveDialogAsync(_store, XamlRoot, _store.SelectedDriveFileIds.ToList());
            }));
            bulk.Children.Add(UiHelpers.QuietButton("批量删除", p, S(11.5), false, () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowBatchDeleteDialogAsync(_store, XamlRoot, _store.SelectedDriveFileIds.ToList());
            }));
            bulk.Children.Add(UiHelpers.QuietButton("取消选择", p, S(11), false, () => _store.ClearDriveSelection()));
            Grid.SetColumn(bulk, 1);
            actionBar.Children.Add(bulk);
        }
        root.Children.Add(actionBar);

        // 子文件夹列表
        if (_store.DriveFolders.Count > 0)
        {
            var foldersWrap = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var folder in _store.DriveFolders.Take(20))
            {
                var capPath = folder.Path;
                foldersWrap.Children.Add(UiHelpers.QuietButton($"📁 {folder.Name} ({folder.FileCount})", p, S(12), false, () => _store.NavigateDriveFolder(capPath)));
            }
            root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = foldersWrap });
        }

        // 文件列表
        if (_store.DriveFilesFull.Count == 0)
        {
            root.Children.Add(UiHelpers.Card(new TextBlock
            {
                Text = "当前目录下暂无文件，可切换到「上传交稿」或点击右上角「选文件夹上传」。",
                FontSize = S(13),
                Foreground = UiHelpers.Brush(p.Muted),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(8, 22, 8, 22)
            }, p));
            return;
        }

        var table = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.DriveFilesFull.Count; i++)
        {
            var f = _store.DriveFilesFull[i];
            var cap = f;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(12, 9, 12, 9) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var chk = new CheckBox { IsChecked = _store.SelectedDriveFileIds.Contains(f.Id), MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            chk.Click += (_, _) => _store.ToggleSelectDriveFile(cap.Id);
            row.Children.Add(chk);

            var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = f.EffectiveName,
                FontSize = S(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var subMeta = $"#{f.Id} · {WorkspaceStore.FormatBytes(f.FileSize)} · {f.UploadDirectoryName} · {f.OwnerName ?? ""} · {f.BusinessMonth}";
            if (!string.IsNullOrWhiteSpace(f.OrderNo)) subMeta += $" · 单号 {f.OrderNo}";
            info.Children.Add(new TextBlock { Text = subMeta, FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(info, 1);
            row.Children.Add(info);

            var qcPill = UiHelpers.StatusPill(string.IsNullOrWhiteSpace(f.QcStatus) ? "已入库" : f.QcStatus!, p, S(10));
            Grid.SetColumn(qcPill, 2);
            row.Children.Add(qcPill);

            var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            if (f.IsArchive)
            {
                ops.Children.Add(UiHelpers.QuietButton("浏览压缩包", p, S(11), false, () =>
                {
                    if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowArchiveBrowserAsync(_store, XamlRoot, cap);
                }));
            }
            else
            {
                ops.Children.Add(UiHelpers.QuietButton("预览", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var prev = await _store.Api.Workbench.GetFilePreviewAsync(cap.Id);
                            var url = prev?.PreviewUrl ?? prev?.DownloadUrl;
                            if (!string.IsNullOrWhiteSpace(url) && XamlRoot != null)
                                UiDispatch.Run(_dq, "DrivePreview", () => _ = AssetWorkbenchDialogs.ShowImagePreviewAsync(_store, XamlRoot, cap.EffectiveName, url!));
                            else
                                _store.ShowToast("该格式暂不支持在线预览，请直接下载原件", "info");
                        }
                        catch (Exception ex) { _store.ShowToast($"获取预览失败：{ex.Message}", "warn"); }
                    });
                }));
            }
            ops.Children.Add(UiHelpers.QuietButton("下载", p, S(11), false, () => _ = _store.DownloadDriveFileAsync(cap)));
            ops.Children.Add(UiHelpers.QuietButton("重命名", p, S(11), false, () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowRenameFileDialogAsync(_store, XamlRoot, cap);
            }));
            Grid.SetColumn(ops, 3);
            row.Children.Add(ops);

            table.Children.Add(new Border
            {
                BorderBrush = i < _store.DriveFilesFull.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.DriveFilesFull.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(table, p, new Thickness(0)));
    }

    private void BuildOperationalMaterialsZone(StackPanel root, ThemePalette p)
    {
        var filterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (fk, fl) in new[] { ("all", "全部格式"), ("image", "图片"), ("design", "PSD/设计稿"), ("pdf", "PDF"), ("video", "视频"), ("archive", "压缩包") })
        {
            var cap = fk;
            filterRow.Children.Add(UiHelpers.QuietButton(fl, p, S(11.5), _store.AssetsMaterialFormat == fk, () =>
            {
                _store.AssetsMaterialFormat = cap;
                _ = _store.RefreshActiveAssetsTabAsync();
            }));
        }
        if (!string.IsNullOrWhiteSpace(_store.AssetsMaterialPath))
        {
            filterRow.Children.Add(UiHelpers.QuietButton($"← 返回上级 (/{_store.AssetsMaterialPath})", p, S(11.5), false, () =>
            {
                var idx = _store.AssetsMaterialPath.LastIndexOf('/');
                _store.NavigateMaterialFolder(idx > 0 ? _store.AssetsMaterialPath[..idx] : "");
            }));
        }
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = filterRow });

        if (_store.MaterialFolders.Count > 0)
        {
            var folderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var f in _store.MaterialFolders.Take(20))
            {
                var cap = f.Path;
                folderRow.Children.Add(UiHelpers.QuietButton($"📁 {f.Name} ({f.FileCount})", p, S(12), false, () => _store.NavigateMaterialFolder(cap)));
            }
            root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = folderRow });
        }

        if (_store.MaterialFiles.Count == 0)
        {
            root.Children.Add(UiHelpers.Card(new TextBlock { Text = "当前分类下暂无运营素材。", FontSize = S(13), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 22, 8, 22) }, p));
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.MaterialFiles.Count; i++)
        {
            var m = _store.MaterialFiles[i];
            var cap = m;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(14, 10, 14, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = m.DisplayTitle, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock
            {
                Text = $"#{m.Id} · {m.DisplaySku} · {m.SourceLabel ?? m.SourceType ?? "system"} · {m.CreatedByName ?? ""}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            row.Children.Add(info);

            var lanePill = UiHelpers.StatusPill(string.IsNullOrWhiteSpace(m.BusinessLane) ? "常规" : m.BusinessLane!, p, S(10));
            Grid.SetColumn(lanePill, 1);
            row.Children.Add(lanePill);

            var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            ops.Children.Add(UiHelpers.QuietButton("下载原件", p, S(11.5), false, () => _ = _store.DownloadMaterialAssetAsync(cap)));
            if (_store.CanPublishClientMaterials)
            {
                ops.Children.Add(UiHelpers.QuietButton("发布至客户端", p, S(11.5), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _store.Api.AssetResources.CreateClientMaterialAsync(new
                            {
                                asset_id = cap.Id,
                                source_type = cap.SourceType,
                                resource_id = cap.ResourceId,
                                title = cap.DisplayTitle,
                                enabled = true,
                                resource_group_id = cap.ResourceGroupId
                            });
                            _store.ShowToast($"已将「{cap.DisplayTitle}」发布至客户端素材库", "checkmark");
                        }
                        catch (Exception ex) { _store.ShowToast($"发布失败：{ex.Message}", "warn"); }
                    });
                }));
            }
            Grid.SetColumn(ops, 2);
            row.Children.Add(ops);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.MaterialFiles.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.MaterialFiles.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    private void BuildClientMaterialsZone(StackPanel root, ThemePalette p)
    {
        if (_store.AssetBatchJobs.Count > 0)
        {
            var jobSummary = string.Join("  |  ", _store.AssetBatchJobs.Take(3).Select(j => $"任务 {j.JobId[..Math.Min(8, j.JobId.Length)]}: {j.Status} ({j.ProcessedCount}/{j.TotalCount})"));
            root.Children.Add(UiHelpers.Card(new TextBlock { Text = $"异步批量发布任务：{jobSummary}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Sub) }, p, new Thickness(12, 8, 12, 8)));
        }

        if (_store.ClientMaterials.Count == 0)
        {
            root.Children.Add(UiHelpers.Card(new TextBlock { Text = "暂无已发布的客户端素材。", FontSize = S(13), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 22, 8, 22) }, p));
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.ClientMaterials.Count; i++)
        {
            var m = _store.ClientMaterials[i];
            var cap = m;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(14, 10, 14, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(m.Title) ? m.FilenameSnapshot : m.Title, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            info.Children.Add(new TextBlock
            {
                Text = $"#{m.Id} · {m.PrimarySkuCode ?? m.SkuCode ?? ""} · {WorkspaceStore.FormatBytes(m.FileSizeSnapshot)}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            row.Children.Add(info);

            var pill = UiHelpers.StatusPill(m.Enabled ? "已上架" : "已下架", p, S(10.5));
            Grid.SetColumn(pill, 1);
            row.Children.Add(pill);

            var ops = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            ops.Children.Add(UiHelpers.QuietButton("下载", p, S(11.5), false, () => _ = _store.DownloadClientMaterialAsync(cap)));
            if (_store.CanPublishClientMaterials)
            {
                ops.Children.Add(UiHelpers.QuietButton(m.Enabled ? "下架" : "上架", p, S(11.5), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _store.Api.AssetResources.UpdateClientMaterialAsync(cap.Id, new { enabled = !cap.Enabled });
                            _ = _store.RefreshActiveAssetsTabAsync();
                        }
                        catch (Exception ex) { _store.ShowToast($"操作失败：{ex.Message}", "warn"); }
                    });
                }));
                ops.Children.Add(UiHelpers.QuietButton("移除", p, S(11.5), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _store.Api.AssetResources.DeleteClientMaterialAsync(cap.Id);
                            _ = _store.RefreshActiveAssetsTabAsync();
                        }
                        catch (Exception ex) { _store.ShowToast($"移除失败：{ex.Message}", "warn"); }
                    });
                }));
            }
            Grid.SetColumn(ops, 2);
            row.Children.Add(ops);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.ClientMaterials.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.ClientMaterials.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    private void BuildOverviewSearchZone(StackPanel root, ThemePalette p)
    {
        if (_store.OverviewSearchResults.Count == 0)
        {
            root.Children.Add(UiHelpers.Card(new TextBlock
            {
                Text = "在上方输入关键字并回车，即可跨「系统资产 / 客户端发布素材 / 网盘文件 / 提交单 / 计件明细」全站统一检索。",
                FontSize = S(13),
                Foreground = UiHelpers.Brush(p.Muted),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 24, 12, 24)
            }, p));
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.OverviewSearchResults.Count; i++)
        {
            var r = _store.OverviewSearchResults[i];
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = r.Title, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            info.Children.Add(new TextBlock
            {
                Text = $"{r.SourceLabel ?? r.Source} · {r.PrimaryCode} · {r.CreatorName ?? ""} · {r.BusinessMonth ?? ""}",
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted)
            });
            row.Children.Add(info);

            var pill = UiHelpers.StatusPill(string.IsNullOrWhiteSpace(r.Status) ? r.Source : r.Status!, p, S(10.5));
            Grid.SetColumn(pill, 1);
            row.Children.Add(pill);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.OverviewSearchResults.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.OverviewSearchResults.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    // =========================================================================
    // Tab 3: 上传交稿（支持拖拽混合文件夹/文件、自动计件分组、正式提交单闭环）
    // =========================================================================
    private void BuildUploadSubmissionTab(StackPanel root, ThemePalette p)
    {
        var formCard = new StackPanel { Spacing = 12 };
        formCard.Children.Add(new TextBlock { Text = "交稿配置（上传完成后自动按顶层作品文件夹分组并提交计件单）", FontSize = S(14), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });

        // 目标目录
        if (_store.UploadDirectories.Count > 0)
        {
            var dirRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            dirRow.Children.Add(new TextBlock { Text = "上传目录：", FontSize = S(12), Foreground = UiHelpers.Brush(p.Sub), VerticalAlignment = VerticalAlignment.Center });
            foreach (var dir in _store.UploadDirectories)
            {
                var capId = dir.Id;
                var capDiff = dir.DifficultyClass;
                dirRow.Children.Add(UiHelpers.QuietButton($"{dir.Name} ({dir.DifficultyClass})", p, S(11.5), _store.ActiveUploadDirectoryId == dir.Id, () =>
                {
                    _store.ActiveUploadDirectoryId = capId;
                    if (!string.IsNullOrWhiteSpace(capDiff)) _store.AssetsUploadDifficultyClass = capDiff;
                    Rebuild();
                }));
            }
            formCard.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = dirRow });
        }

        // 难度等级 + 单号 + 备注
        var metaGrid = new Grid { ColumnSpacing = 10 };
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });

        var diffBox = new TextBox { Header = "难度等级代码", Text = _store.AssetsUploadDifficultyClass, PlaceholderText = "如 A / B / C" };
        diffBox.TextChanged += (_, _) => _store.AssetsUploadDifficultyClass = diffBox.Text.Trim();
        metaGrid.Children.Add(diffBox);

        var orderBox = new TextBox { Header = "关联单号（可选）", Text = _store.AssetsUploadOrderNo, PlaceholderText = "留空则由系统按文件名归集" };
        orderBox.TextChanged += (_, _) => _store.AssetsUploadOrderNo = orderBox.Text.Trim();
        Grid.SetColumn(orderBox, 1);
        metaGrid.Children.Add(orderBox);

        var notesBox = new TextBox { Header = "交稿备注（可选）", Text = _store.AssetsUploadNotes, PlaceholderText = "本次交稿说明" };
        notesBox.TextChanged += (_, _) => _store.AssetsUploadNotes = notesBox.Text.Trim();
        Grid.SetColumn(notesBox, 2);
        metaGrid.Children.Add(notesBox);
        formCard.Children.Add(metaGrid);

        // 原生拖拽投递区
        var dropZone = new Border
        {
            AllowDrop = true,
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.AccentLine),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24, 28, 24, 28)
        };
        var dropContent = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        dropContent.Children.Add(UiHelpers.Icon("upload", S(26), UiHelpers.Brush(p.Accent)));
        dropContent.Children.Add(new TextBlock { Text = "将本地作品文件夹或设计稿直接拖放到此处", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), HorizontalAlignment = HorizontalAlignment.Center });
        dropContent.Children.Add(new TextBlock
        {
            Text = "支持无限层级子目录递归扫描 · 自动过滤 .DS_Store / Thumbs.db / __MACOSX · 按顶层作品文件夹自动计件分组并生成提交单",
            FontSize = S(12),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var pickBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        pickBtns.Children.Add(UiHelpers.PrimaryButton("选择作品文件夹", p, S(12.5), () => _store.RequestLocalFolderPick()));
        pickBtns.Children.Add(UiHelpers.QuietButton("选择多个文件", p, S(12.5), false, () => _store.RequestLocalFilesPick()));
        if (_store.MySupplementMonths.Count > 0)
        {
            pickBtns.Children.Add(UiHelpers.QuietButton($"自助补录（{_store.MySupplementMonths.Count} 个开放月）", p, S(12.5), false, () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowSelfSupplementDialogAsync(_store, XamlRoot);
            }));
        }
        dropContent.Children.Add(pickBtns);
        dropZone.Child = dropContent;

        dropZone.DragOver += (_, e) =>
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "松开即可高速直传并生成计件提交单";
        };
        dropZone.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var paths = items.Select(it => it.Path).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                var (valid, skipped) = DriveUploadPlanner.EnumerateLocalPaths(paths);
                _store.QueueLocalCandidatesForUploadAndSubmit("拖放文件", valid, skipped);
            }
            catch (Exception ex)
            {
                _store.ShowToast($"读取拖放内容失败：{ex.Message}", "warn");
            }
        };

        formCard.Children.Add(dropZone);
        root.Children.Add(UiHelpers.Card(formCard, p));
    }

    // =========================================================================
    // Tab 4: 上传台账（提交单记录 + 作废 + 导出 .xlsx）
    // =========================================================================
    private void BuildUploadLedgerTab(StackPanel root, ThemePalette p)
    {
        var bar = new Grid { ColumnSpacing = 10 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var monthBox = new TextBox { Width = 136, Text = _store.AssetsLedgerMonth, PlaceholderText = "YYYY-MM" };
        bar.Children.Add(monthBox);

        var queryBtn = UiHelpers.QuietButton("按月份筛选", p, S(12), false, () =>
        {
            _store.AssetsLedgerMonth = monthBox.Text.Trim();
            _ = _store.RefreshActiveAssetsTabAsync();
        });
        Grid.SetColumn(queryBtn, 1);
        queryBtn.HorizontalAlignment = HorizontalAlignment.Left;
        bar.Children.Add(queryBtn);

        var exportBtn = UiHelpers.PrimaryButton("导出台账 (.xlsx)", p, S(12), () =>
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var rows = await _store.Api.Workbench.ExportDriveFilesAsync(dirId: _store.AssetsBrowseDirectoryId);
                    var sheet = new SheetSpec(
                        "上传台账",
                        ["文件ID", "提交单号", "业务月份", "上传目录", "单号", "文件名", "相对路径", "创建人", "工种", "难度", "大小(字节)", "质检状态", "金额", "上传时间"],
                        rows.Select(r => (IReadOnlyList<string>)
                        [
                            r.Id.ToString(), r.SubmissionNo, r.BusinessMonth, r.UploadDirectoryName, r.OrderNo,
                            r.EffectiveName, r.RelativePath ?? "", r.OwnerName ?? "", WorkspaceStore.MapWorkerTypeLabel(r.OwnerWorkerType),
                            r.DifficultyClass ?? "", r.FileSize.ToString(), r.QcStatus ?? "",
                            r.GrossAmount?.ToString("F2") ?? "", r.CreatedAt
                        ]).ToList());
                    var bytes = SpreadsheetExportHelper.BuildXlsx([sheet]);
                    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA");
                    Directory.CreateDirectory(dir);
                    var path = Path.Combine(dir, $"上传台账_{_store.AssetsLedgerMonth}_{DateTime.Now:HHmmss}.xlsx");
                    await File.WriteAllBytesAsync(path, bytes);
                    _store.ShowToast($"已导出上传台账（{rows.Count} 条）：{path}", "checkmark");
                    WorkspaceStore.OpenLocalPathInExplorer(path);
                }
                catch (Exception ex) { _store.ShowToast($"导出台账失败：{ex.Message}", "warn"); }
            });
        });
        Grid.SetColumn(exportBtn, 2);
        bar.Children.Add(exportBtn);
        root.Children.Add(bar);

        if (_store.AssetSubmissions.Count == 0)
        {
            root.Children.Add(UiHelpers.Card(new TextBlock { Text = "当前月份暂无提交单记录。", FontSize = S(13), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 22, 8, 22) }, p));
            return;
        }

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.AssetSubmissions.Count; i++)
        {
            var s = _store.AssetSubmissions[i];
            var cap = s;
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = $"{s.SubmissionNo}  ({s.BusinessMonth})", FontFamily = FontCatalog.MonospaceFont, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            info.Children.Add(new TextBlock { Text = $"作品 {s.ItemCount} 件 · 文件 {s.FileCount} 个 · 页数 {s.PageCount} · 提交于 {s.SubmittedAt ?? ""}", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
            row.Children.Add(info);

            var amt = new TextBlock
            {
                Text = _store.IsPersonalSettlementExplicitlyHidden && !_store.IsSettlementAdmin ? "已隐藏" : ApiValueHelpers.FormatYuan(s.GrossTotal),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(amt, 1);
            row.Children.Add(amt);

            var pill = UiHelpers.StatusPill(s.Status, p, S(10.5));
            Grid.SetColumn(pill, 2);
            row.Children.Add(pill);

            if (!string.Equals(s.Status, "voided", StringComparison.OrdinalIgnoreCase))
            {
                var voidBtn = UiHelpers.QuietButton("作废", p, S(11), false, () =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _store.Api.Workbench.VoidSubmissionAsync(cap.Id, "客户端操作作废提交单");
                            _store.ShowToast($"已作废提交单 {cap.SubmissionNo}", "checkmark");
                            _ = _store.RefreshActiveAssetsTabAsync();
                        }
                        catch (Exception ex) { _store.ShowToast($"作废失败：{ex.Message}", "warn"); }
                    });
                });
                Grid.SetColumn(voidBtn, 3);
                row.Children.Add(voidBtn);
            }

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.AssetSubmissions.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.AssetSubmissions.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    // =========================================================================
    // Tab 5: 目录设置（管理员 CRUD）
    // =========================================================================
    private void BuildDirectorySettingsTab(StackPanel root, ThemePalette p)
    {
        var top = new Grid();
        top.Children.Add(new TextBlock { Text = "上传目录与 OSS 前缀映射配置", FontSize = S(14.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
        var addBtn = UiHelpers.PrimaryButton("+ 新建上传目录", p, S(12), () =>
        {
            if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowUpsertUploadDirectoryDialogAsync(_store, XamlRoot);
        });
        addBtn.HorizontalAlignment = HorizontalAlignment.Right;
        top.Children.Add(addBtn);
        root.Children.Add(top);

        var list = new StackPanel { Spacing = 0 };
        for (var i = 0; i < _store.AdminUploadDirectories.Count; i++)
        {
            var d = _store.AdminUploadDirectories[i];
            var cap = d;
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 11, 14, 11) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = $"{d.Name}（难度：{d.DifficultyClass}）", FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            info.Children.Add(new TextBlock { Text = $"OSS 前缀：{d.OssPrefix} · 排序：{d.SortOrder} · {d.Description ?? ""}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
            row.Children.Add(info);

            var pill = UiHelpers.StatusPill(d.Enabled ? "启用" : "停用", p, S(10.5));
            Grid.SetColumn(pill, 1);
            row.Children.Add(pill);

            var editBtn = UiHelpers.QuietButton("编辑", p, S(11.5), false, () =>
            {
                if (XamlRoot != null) _ = AssetWorkbenchDialogs.ShowUpsertUploadDirectoryDialogAsync(_store, XamlRoot, cap);
            });
            Grid.SetColumn(editBtn, 2);
            row.Children.Add(editBtn);

            list.Children.Add(new Border
            {
                BorderBrush = i < _store.AdminUploadDirectories.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                BorderThickness = i < _store.AdminUploadDirectories.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                Child = row
            });
        }
        root.Children.Add(UiHelpers.Card(list, p, new Thickness(0)));
    }

    // =========================================================================
    // 右侧常驻双页签传输中心（上传队列 & 下载中心）
    // =========================================================================
    private void BuildTransferDock(ThemePalette p)
    {
        _dockHost.Children.Clear();
        _dockHost.RowDefinitions.Clear();
        _dockHost.Background = UiHelpers.Brush(p.Feed);
        _dockHost.BorderBrush = UiHelpers.Brush(p.Line);
        _dockHost.BorderThickness = _stacked ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);

        _dockHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _dockHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _dockHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headStack = new StackPanel { Spacing = 8, Padding = new Thickness(14, 14, 14, 10) };
        var switchRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        switchRow.Children.Add(UiHelpers.QuietButton($"上传队列 ({_store.Uploads.Count})", p, S(12), _dockTab == "upload", () => { _dockTab = "upload"; BuildTransferDock(p); }));
        switchRow.Children.Add(UiHelpers.QuietButton($"下载中心 ({_store.Downloads.Count})", p, S(12), _dockTab == "download", () => { _dockTab = "download"; BuildTransferDock(p); }));
        headStack.Children.Add(switchRow);

        _dockSummaryText = new TextBlock { FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) };
        headStack.Children.Add(_dockSummaryText);

        _dockHost.Children.Add(new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = headStack
        });

        Grid.SetRow(_transferScroller, 1);
        _dockHost.Children.Add(_transferScroller);

        var footRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(12) };
        if (_dockTab == "upload")
        {
            footRow.Children.Add(UiHelpers.PrimaryButton("重试失败项", p, S(12), () => _store.RetryFailedUploads()));
            footRow.Children.Add(UiHelpers.QuietButton("清理已完成", p, S(11.5), false, () => _store.ClearCompletedUploads()));
        }
        else
        {
            footRow.Children.Add(UiHelpers.QuietButton("打开下载目录", p, S(12), false, () =>
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA");
                Directory.CreateDirectory(dir);
                WorkspaceStore.OpenLocalPathInExplorer(dir);
            }));
            footRow.Children.Add(UiHelpers.QuietButton("清理已完成", p, S(11.5), false, () => _store.ClearCompletedDownloads()));
        }

        var footBorder = new Border
        {
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = footRow
        };
        Grid.SetRow(footBorder, 2);
        _dockHost.Children.Add(footBorder);

        RefreshTransferList();
    }

    private void RefreshTransferList()
    {
        var p = _store.Settings.CurrentPalette;
        _transferItemsStack.Children.Clear();

        if (_dockTab == "upload")
        {
            var (run, bad, done) = _store.UploadSummary;
            if (_dockSummaryText != null)
                _dockSummaryText.Text = $"{run} 上传中 · {bad} 失败 · {done} 已入库";

            if (_store.Uploads.Count == 0)
            {
                _transferItemsStack.Children.Add(new TextBlock { Text = "上传队列为空，拖放或选择作品目录即可自动计件交稿。", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 14, 2, 14) });
                return;
            }

            for (var i = 0; i < _store.Uploads.Count; i++)
            {
                var u = _store.Uploads[i];
                var itemStack = new StackPanel { Spacing = 3, Padding = new Thickness(0, 9, 0, 9) };

                var top = new Grid { ColumnSpacing = 8 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                top.Children.Add(new TextBlock { Text = u.Name, FontSize = S(12), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                var pillText = u.State == "上传中" ? $"{Math.Round(u.Progress):F0}%" : u.State;
                var pill = UiHelpers.StatusPill(pillText, p, S(9.5));
                Grid.SetColumn(pill, 1);
                top.Children.Add(pill);
                itemStack.Children.Add(top);

                var sub = string.IsNullOrWhiteSpace(u.RelativePath) ? u.Size : $"{u.RelativePath} · {u.Size}";
                itemStack.Children.Add(new TextBlock { Text = sub, FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });

                if (!string.IsNullOrWhiteSpace(u.ErrorMessage))
                    itemStack.Children.Add(new TextBlock { Text = u.ErrorMessage, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap });

                itemStack.Children.Add(BuildProgressTrack(u.Progress, u.State == "失败", p));

                _transferItemsStack.Children.Add(new Border
                {
                    BorderBrush = i < _store.Uploads.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = i < _store.Uploads.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                    Child = itemStack
                });
            }
        }
        else
        {
            var (run, bad, done) = _store.DownloadSummary;
            if (_dockSummaryText != null)
                _dockSummaryText.Text = $"{run} 下载中 · {bad} 失败 · {done} 完成";

            if (_store.Downloads.Count == 0)
            {
                _transferItemsStack.Children.Add(new TextBlock { Text = "下载中心暂无任务。", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(2, 14, 2, 14) });
                return;
            }

            for (var i = 0; i < _store.Downloads.Count; i++)
            {
                var d = _store.Downloads[i];
                var cap = d;
                var itemStack = new StackPanel { Spacing = 3, Padding = new Thickness(0, 9, 0, 9) };

                var top = new Grid { ColumnSpacing = 8 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                top.Children.Add(new TextBlock { Text = d.FileName, FontSize = S(12), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                var pill = UiHelpers.StatusPill(d.State == "下载中" ? $"{Math.Round(d.Progress):F0}%" : d.State, p, S(9.5));
                Grid.SetColumn(pill, 1);
                top.Children.Add(pill);
                itemStack.Children.Add(top);

                var metaRow = new Grid();
                metaRow.Children.Add(new TextBlock { Text = $"{d.DeliveryChannel} · {(d.FileSize > 0 ? WorkspaceStore.FormatBytes(d.FileSize) : "计算中")}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Muted) });
                if (d.State == "完成" && !string.IsNullOrWhiteSpace(d.SavePath))
                {
                    var openBtn = UiHelpers.GhostButton("定位文件", p, S(10.5), () => WorkspaceStore.OpenLocalPathInExplorer(cap.SavePath));
                    openBtn.HorizontalAlignment = HorizontalAlignment.Right;
                    metaRow.Children.Add(openBtn);
                }
                itemStack.Children.Add(metaRow);

                if (!string.IsNullOrWhiteSpace(d.ErrorMessage))
                    itemStack.Children.Add(new TextBlock { Text = d.ErrorMessage, FontSize = S(10.5), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap });

                itemStack.Children.Add(BuildProgressTrack(d.Progress, d.State == "失败", p));

                _transferItemsStack.Children.Add(new Border
                {
                    BorderBrush = i < _store.Downloads.Count - 1 ? UiHelpers.Brush(p.Line) : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = i < _store.Downloads.Count - 1 ? new Thickness(0, 0, 0, 1) : new Thickness(0),
                    Child = itemStack
                });
            }
        }
    }

    private static Grid BuildProgressTrack(double progress, bool isError, ThemePalette p)
    {
        var track = new Grid
        {
            Height = 4,
            Margin = new Thickness(0, 3, 0, 0),
            CornerRadius = new CornerRadius(2),
            Background = UiHelpers.Brush(26, 128, 128, 128)
        };
        var ratio = Math.Clamp(progress / 100.0, 0, 1);
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, ratio), GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1.0 - ratio), GridUnitType.Star) });
        track.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(2),
            Background = isError ? UiHelpers.Brush(p.Bad) : UiHelpers.ProgressGradient(p)
        });
        return track;
    }
}
