using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>设计资产模块配套弹窗集：压缩包在线浏览、图片安全预览、批量移动/删除、上传目录维护、跨月提交确认、自助补录。</summary>
public static class AssetWorkbenchDialogs
{
    public static async Task ShowArchiveBrowserAsync(WorkspaceStore store, XamlRoot xamlRoot, WorkbenchDriveFileFullDto archiveFile)
    {
        var p = store.Settings.CurrentPalette;
        double S(double x) => store.Settings.ScaleUi(x);

        var currentPath = "";
        var listPanel = new StackPanel { Spacing = 6 };
        var pathText = new TextBlock
        {
            Text = $"压缩包：{archiveFile.EffectiveName}  /",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Sub)
        };
        var backBtn = UiHelpers.QuietButton("返回上级", p, S(11.5), false, () => { });
        backBtn.IsEnabled = false;

        var topBar = new Grid { ColumnSpacing = 8 };
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topBar.Children.Add(pathText);
        Grid.SetColumn(backBtn, 1);
        topBar.Children.Add(backBtn);

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(topBar);
        body.Children.Add(listPanel);

        async Task LoadPathAsync(string nextPath)
        {
            currentPath = nextPath ?? "";
            pathText.Text = $"压缩包：{archiveFile.EffectiveName}  /{currentPath}";
            backBtn.IsEnabled = !string.IsNullOrWhiteSpace(currentPath);
            listPanel.Children.Clear();
            listPanel.Children.Add(new TextBlock { Text = "正在解析压缩包目录...", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted) });

            try
            {
                var res = await store.Api.Workbench.BrowseArchiveFileAsync(archiveFile.Id, currentPath);
                listPanel.Children.Clear();

                if (res.Folders.Count == 0 && res.Files.Count == 0)
                {
                    listPanel.Children.Add(new TextBlock { Text = "此目录为空。", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), Margin = new Thickness(0, 12, 0, 12) });
                    return;
                }

                foreach (var folder in res.Folders)
                {
                    var capturedPath = folder.Path;
                    var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(10, 8, 10, 8) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(UiHelpers.Icon("folder", S(15), UiHelpers.Brush(p.Accent)));
                    var nameTb = new TextBlock { Text = folder.Name, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(nameTb, 1);
                    row.Children.Add(nameTb);
                    var cntTb = new TextBlock { Text = $"{folder.FileCount} 项", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(cntTb, 2);
                    row.Children.Add(cntTb);

                    var btn = new Button
                    {
                        Content = row,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(0),
                        Background = UiHelpers.Brush(p.Feed),
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8)
                    };
                    btn.Click += (_, _) => _ = LoadPathAsync(capturedPath);
                    listPanel.Children.Add(btn);
                }

                foreach (var file in res.Files)
                {
                    var captured = file;
                    var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(10, 8, 10, 8) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var info = new StackPanel { Spacing = 2 };
                    info.Children.Add(new TextBlock { Text = captured.Name, FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg), TextTrimming = TextTrimming.CharacterEllipsis });
                    info.Children.Add(new TextBlock { Text = $"{WorkspaceStore.FormatBytes(captured.FileSize)} · {captured.MimeType}", FontFamily = FontCatalog.MonospaceFont, FontSize = S(11), Foreground = UiHelpers.Brush(p.Muted) });
                    row.Children.Add(info);

                    var dlBtn = UiHelpers.QuietButton("提取下载", p, S(11.5), false, () =>
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var (bytes, _, fn) = await store.Api.Workbench.DownloadArchiveEntryAsync(archiveFile.Id, captured.Path, disposition: "attachment");
                                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YongboOA", "ArchiveExtract");
                                Directory.CreateDirectory(dir);
                                var savePath = Path.Combine(dir, WorkspaceStore.SanitizeLocalFileName(fn ?? captured.Name));
                                await File.WriteAllBytesAsync(savePath, bytes);
                                store.ShowToast($"已提取保存：{savePath}", "checkmark");
                                WorkspaceStore.OpenLocalPathInExplorer(savePath);
                            }
                            catch (Exception ex)
                            {
                                store.ShowToast($"提取失败：{ex.Message}", "warn");
                            }
                        });
                    });
                    Grid.SetColumn(dlBtn, 2);
                    row.Children.Add(dlBtn);

                    listPanel.Children.Add(new Border
                    {
                        Background = UiHelpers.Brush(p.Card),
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Child = row
                    });
                }
            }
            catch (Exception ex)
            {
                listPanel.Children.Clear();
                listPanel.Children.Add(new TextBlock { Text = $"压缩包解析失败：{ex.Message}", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap });
            }
        }

        backBtn.Click += (_, _) =>
        {
            var idx = currentPath.LastIndexOf('/');
            _ = LoadPathAsync(idx > 0 ? currentPath[..idx] : "");
        };

        var dlg = YongboDialog.Create(p, xamlRoot, "在线浏览压缩包", body, DialogSize.Wide, closeText: "关闭", subtitle: $"文件 #{archiveFile.Id} · 支持目录导航与单文件提取", icon: "folder");
        _ = LoadPathAsync("");
        await YongboDialog.ShowAsync(dlg);
    }

    public static async Task ShowImagePreviewAsync(WorkspaceStore store, XamlRoot xamlRoot, string title, string previewUrl)
    {
        var p = store.Settings.CurrentPalette;
        double S(double x) => store.Settings.ScaleUi(x);

        var statusTb = new TextBlock { Text = "正在安全加载预览图...", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Muted), HorizontalAlignment = HorizontalAlignment.Center };
        var img = new Image { MaxHeight = 480, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        var body = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        body.Children.Add(statusTb);
        body.Children.Add(img);

        var dlg = YongboDialog.Create(p, xamlRoot, title, body, DialogSize.Wide, closeText: "关闭", icon: "img");
        var showTask = YongboDialog.ShowAsync(dlg);

        try
        {
            var bytes = await store.Api.Transfer.DownloadPreviewImageBytesAsync(previewUrl);
            using var ras = new InMemoryRandomAccessStream();
            await ras.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes));
            ras.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ras);
            img.Source = bmp;
            img.Visibility = Visibility.Visible;
            statusTb.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            statusTb.Text = $"预览加载失败：{ex.Message}";
            statusTb.Foreground = UiHelpers.Brush(p.Bad);
        }

        await showTask;
    }

    public static async Task ShowBatchMoveDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, List<long> fileIds)
    {
        var p = store.Settings.CurrentPalette;
        if (store.UploadDirectories.Count == 0)
        {
            store.ShowToast("当前没有可移动的目标上传目录", "warn");
            return;
        }

        var dirCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = store.UploadDirectories.Select(d => $"{d.Name} ({d.DifficultyClass})").ToList(),
            SelectedIndex = 0
        };
        var reasonBox = new TextBox { PlaceholderText = "移动原因（可选）" };
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock { Text = $"将已选中的 {fileIds.Count} 个文件移动至目标目录：", Foreground = UiHelpers.Brush(p.Sub) });
        body.Children.Add(new TextBlock
        {
            Text = "说明：支持员工移动本人未结算作品或管理员批量调整分类；移动到新难度目录后，系统将自动按新分类重算计件单价。",
            FontSize = 11.5,
            Foreground = UiHelpers.Brush(p.Muted),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(dirCombo);
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "移动文件与分类", body, DialogSize.Compact, primaryText: "确认移动", closeText: "取消", icon: "folder");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var targetDir = store.UploadDirectories[Math.Clamp(dirCombo.SelectedIndex, 0, store.UploadDirectories.Count - 1)];
        try
        {
            var res = await store.Api.Workbench.BatchMoveFilesAsync(fileIds, targetDir.Id, reasonBox.Text.Trim());
            store.ClearDriveSelection();
            var failCount = res.Failures?.Count ?? 0;
            if (failCount > 0)
            {
                var firstErr = res.Failures![0].Reason;
                store.ShowToast($"移动完成：成功 {Math.Max(0, fileIds.Count - failCount)} 个，跳过/失败 {failCount} 个（{firstErr}）", "warn");
            }
            else
            {
                store.ShowToast($"已将 {fileIds.Count} 个文件移动至「{targetDir.Name} ({targetDir.DifficultyClass})」，符合条件的作品已同步重算单价", "checkmark");
            }
            _ = store.RefreshActiveAssetsTabAsync(force: true);
        }
        catch (Exception ex)
        {
            store.ShowToast($"批量移动失败：{ex.Message}", "warn");
        }
    }

    public static async Task ShowBatchDeleteDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, List<long> fileIds)
    {
        var p = store.Settings.CurrentPalette;
        var reasonBox = new TextBox { PlaceholderText = "请填写删除原因（将记入删除溯源审计日志）" };
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = $"确认删除已选中的 {fileIds.Count} 个文件？后端将自动补全所属整件作品并记录删除溯源。",
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(reasonBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "批量删除文件", body, DialogSize.Compact, primaryText: "确认删除", closeText: "取消", primaryDanger: true, icon: "warn");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var reason = string.IsNullOrWhiteSpace(reasonBox.Text) ? "客户端手动删除" : reasonBox.Text.Trim();
        try
        {
            await store.Api.Workbench.BatchDeleteFilesAsync(fileIds, reason);
            store.ClearDriveSelection();
            store.ShowToast($"已删除 {fileIds.Count} 个文件并写入溯源审计", "checkmark");
            _ = store.RefreshActiveAssetsTabAsync(force: true);
        }
        catch (Exception ex)
        {
            store.ShowToast($"批量删除失败：{ex.Message}", "warn");
        }
    }

    public static async Task ShowRenameFileDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, WorkbenchDriveFileFullDto file)
    {
        var p = store.Settings.CurrentPalette;
        var nameBox = new TextBox { Text = file.EffectiveName, PlaceholderText = "新的显示名称" };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = $"原文件名：{file.OriginalFilename}", FontSize = 12, Foreground = UiHelpers.Brush(p.Muted) });
        body.Children.Add(nameBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "重命名文件", body, DialogSize.Compact, primaryText: "保存", closeText: "取消");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var nextName = nameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(nextName)) return;
        try
        {
            await store.Api.Workbench.RenameFileAsync(file.Id, nextName);
            store.ShowToast("重命名成功", "checkmark");
            _ = store.RefreshActiveAssetsTabAsync(force: true);
        }
        catch (Exception ex)
        {
            store.ShowToast($"重命名失败：{ex.Message}", "warn");
        }
    }

    public static async Task ShowUpsertUploadDirectoryDialogAsync(WorkspaceStore store, XamlRoot xamlRoot, WorkbenchUploadDirectoryDto? existing = null)
    {
        var p = store.Settings.CurrentPalette;
        var nameBox = new TextBox { Header = "目录名称", Text = existing?.Name ?? "", PlaceholderText = "例如：定制精修图" };
        var prefixBox = new TextBox { Header = "OSS 前缀", Text = existing?.OssPrefix ?? "", PlaceholderText = "例如：custom-refine/" };
        var diffBox = new TextBox { Header = "默认难度等级代码", Text = existing?.DifficultyClass ?? (store.AssetDifficultyClasses.FirstOrDefault()?.Code ?? "A"), PlaceholderText = "如 A / B / C" };
        var descBox = new TextBox { Header = "说明", Text = existing?.Description ?? "" };
        var sortBox = new TextBox { Header = "排序号", Text = (existing?.SortOrder ?? 0).ToString() };
        var enabledToggle = new ToggleSwitch { Header = "启用状态", IsOn = existing?.Enabled ?? true };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(nameBox);
        body.Children.Add(prefixBox);
        body.Children.Add(diffBox);
        body.Children.Add(descBox);
        body.Children.Add(sortBox);
        body.Children.Add(enabledToggle);

        var dlg = YongboDialog.Create(p, xamlRoot, existing == null ? "新建上传目录" : "编辑上传目录", body, DialogSize.Standard, primaryText: "保存", closeText: "取消", icon: "folder");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        int.TryParse(sortBox.Text.Trim(), out var sortOrder);
        try
        {
            if (existing == null)
            {
                await store.Api.WorkbenchAdmin.CreateUploadDirectoryAsync(
                    nameBox.Text.Trim(), prefixBox.Text.Trim(), diffBox.Text.Trim(), descBox.Text.Trim(), null, sortOrder, enabledToggle.IsOn);
            }
            else
            {
                await store.Api.WorkbenchAdmin.UpdateUploadDirectoryAsync(
                    existing.Id, nameBox.Text.Trim(), prefixBox.Text.Trim(), diffBox.Text.Trim(), descBox.Text.Trim(), enabledToggle.IsOn, sortOrder);
            }
            store.ShowToast("上传目录配置已保存", "checkmark");
            _ = store.RefreshActiveAssetsTabAsync(force: true);
        }
        catch (Exception ex)
        {
            store.ShowToast($"保存上传目录失败：{ex.Message}", "warn");
        }
    }

    public static async Task ShowSelfSupplementDialogAsync(WorkspaceStore store, XamlRoot xamlRoot)
    {
        var p = store.Settings.CurrentPalette;
        if (store.MySupplementMonths.Count == 0)
        {
            store.ShowToast("管理员暂未为您开放任何历史月份补录权限", "info");
            return;
        }

        var monthCombo = new ComboBox { Header = "补录月份", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = store.MySupplementMonths, SelectedIndex = 0 };
        var orderBox = new TextBox { Header = "单号 / 作品标识", PlaceholderText = "必填" };
        var diffCombo = new ComboBox
        {
            Header = "难度等级",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = store.AssetDifficultyClasses.Count > 0 ? store.AssetDifficultyClasses.Select(d => d.Code).ToList() : new List<string> { "A", "B", "C" },
            SelectedIndex = 0
        };
        var pageBox = new TextBox { Header = "页数", Text = "1" };
        var amountBox = new TextBox { Header = "预估金额（元，0 表示自动按规则计价）", Text = "0" };

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(monthCombo);
        body.Children.Add(orderBox);
        body.Children.Add(diffCombo);
        body.Children.Add(pageBox);
        body.Children.Add(amountBox);

        var dlg = YongboDialog.Create(p, xamlRoot, "自助补录计件", body, DialogSize.Standard, primaryText: "提交补录", closeText: "取消", icon: "coin");
        if (await YongboDialog.ShowAsync(dlg) != ContentDialogResult.Primary) return;

        var uid = store.LiveSession?.User?.Id ?? 0;
        if (uid <= 0 || string.IsNullOrWhiteSpace(orderBox.Text))
        {
            store.ShowToast("请填写完整单号", "warn");
            return;
        }

        int.TryParse(pageBox.Text.Trim(), out var pages);
        decimal.TryParse(amountBox.Text.Trim(), out var gross);
        var month = store.MySupplementMonths[Math.Clamp(monthCombo.SelectedIndex, 0, store.MySupplementMonths.Count - 1)];
        var diff = diffCombo.SelectedItem?.ToString() ?? "A";

        try
        {
            await store.Api.WorkbenchSettlement.CreateSupplementAsync(uid, month, orderBox.Text.Trim(), diff, Math.Max(1, pages), gross);
            store.ShowToast($"已提交 {month} 补录记录", "checkmark");
            _ = store.RefreshLiveSettlementAsync();
        }
        catch (Exception ex)
        {
            store.ShowToast($"自助补录失败：{ex.Message}", "warn");
        }
    }

    public static async Task ShowMonthRolloverConfirmAsync(
        WorkspaceStore store,
        XamlRoot xamlRoot,
        string expectedMonth,
        List<UploadedSessionItem> sessions,
        string? diff,
        string? orderNo,
        string? notes)
    {
        var p = store.Settings.CurrentPalette;
        var body = new TextBlock
        {
            Text = $"检测到系统业务月份已跨月（原预期月份 {expectedMonth}）。是否确认按最新业务月份生成计件提交单（共 {sessions.Count} 个已上传文件）？",
            TextWrapping = TextWrapping.Wrap,
            Foreground = UiHelpers.Brush(p.Sub)
        };
        var dlg = YongboDialog.Create(p, xamlRoot, "跨月提交二次确认", body, DialogSize.Compact, primaryText: "确认跨月提交", closeText: "取消", icon: "warn");
        if (await YongboDialog.ShowAsync(dlg) == ContentDialogResult.Primary)
        {
            await store.FinalizeSubmissionForSessionsAsync(null, sessions, DriveUploadPlanner.CurrentBusinessMonth(), diff, orderNo, notes, monthRolloverAck: true);
        }
    }
}
