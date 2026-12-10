using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>客户端原生多媒体预览请求（支持图片/音视频/PDF/源文件预览与本机打开）。</summary>
public sealed record NativeMediaPreviewRequest(
    string Title,
    string FileName,
    string? PreviewUrl,
    string? DownloadUrl,
    string? MimeType = null,
    long FileSize = 0,
    string DeliveryChannel = "云端",
    Func<Task<(string? Url, string? FileName, long FileSize)>>? ResolveDownloadAsync = null,
    string? CacheKey = null);

/// <summary>
/// 客户端原生多媒体预览器：
/// 1. 图片（含 PSD/AI 服务端预览图）：本地磁盘缓存 + 滚轮/按钮无级缩放 + 1:1/适应窗口 + 下载/本机打开
/// 2. 视频 & 音频：WinUI 3 原生 MediaPlayerElement（Media Foundation 硬解，支持进度拖拽/倍速/音量/全屏）
/// 3. PDF：Windows WinRT 原生 PdfDocument 引擎逐页矢量高清渲染 + 翻页 + 缩放 + 本地打开
/// 4. 其它设计源文件/文档：高速下载至下载中心或一键下载并用系统默认程序（如 Photoshop）打开
/// </summary>
public static class NativeMediaPreviewDialog
{
    public enum MediaKind { Image, Video, Audio, Pdf, DesignWithPreview, DownloadOnly }

    public static MediaKind DetectKind(string fileName, string? mimeType, bool hasPreviewUrl)
    {
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        var mime = (mimeType ?? "").ToLowerInvariant();

        if (ext is ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" or ".wmv" or ".m4v" || mime.StartsWith("video/", StringComparison.Ordinal))
            return MediaKind.Video;

        if (ext is ".mp3" or ".wav" or ".m4a" or ".flac" or ".ogg" or ".aac" or ".wma" || mime.StartsWith("audio/", StringComparison.Ordinal))
            return MediaKind.Audio;

        if (ext == ".pdf" || mime == "application/pdf")
            return MediaKind.Pdf;

        if (ext is ".psd" or ".psb" or ".ai" or ".eps" or ".cdr" or ".sketch" || mime.Contains("photoshop", StringComparison.Ordinal))
            return hasPreviewUrl ? MediaKind.DesignWithPreview : MediaKind.DownloadOnly;

        if (ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".tif" or ".tiff"
            || mime.StartsWith("image/", StringComparison.Ordinal))
            return MediaKind.Image;

        return hasPreviewUrl ? MediaKind.Image : MediaKind.DownloadOnly;
    }

    public static async Task ShowAsync(WorkspaceStore store, XamlRoot xamlRoot, NativeMediaPreviewRequest req)
    {
        var p = store.Settings.CurrentPalette;
        double S(double x) => store.Settings.ScaleUi(x);

        var viewportW = xamlRoot.Size.Width > 0 ? xamlRoot.Size.Width : 1280;
        var viewportH = xamlRoot.Size.Height > 0 ? xamlRoot.Size.Height : 800;
        var dialogW = Math.Clamp(viewportW - 96, 560, 1060);
        var stageH = Math.Clamp(viewportH - 250, 340, 620);

        var kind = DetectKind(req.FileName, req.MimeType, !string.IsNullOrWhiteSpace(req.PreviewUrl));
        var iconName = kind switch
        {
            MediaKind.Video => "video",
            MediaKind.Audio => "video",
            MediaKind.Pdf => "doc",
            MediaKind.Image or MediaKind.DesignWithPreview => "img",
            _ => "doc"
        };

        var root = new StackPanel { Spacing = 10, Width = dialogW - 48 };

        // ---- 顶部标题栏 ----
        var header = new Grid { ColumnSpacing = 10 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        header.Children.Add(UiHelpers.Icon(iconName, S(18), UiHelpers.Brush(p.Accent)));

        var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(req.Title) ? req.FileName : req.Title,
            FontSize = S(14.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var subParts = new List<string>();
        if (req.FileSize > 0) subParts.Add(WorkspaceStore.FormatBytes(req.FileSize));
        subParts.Add(kind switch
        {
            MediaKind.Video => "原生硬件解码播放",
            MediaKind.Audio => "原生音频播放",
            MediaKind.Pdf => "原生 PDF 矢量渲染",
            MediaKind.DesignWithPreview => "设计稿预览（可下载原件编辑）",
            MediaKind.Image => "高清图片查看器",
            _ => "源文件"
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", subParts),
            FontSize = S(11),
            Foreground = UiHelpers.Brush(p.Muted)
        });
        Grid.SetColumn(titleStack, 1);
        header.Children.Add(titleStack);

        // 右上角快捷动作：下载原件 + 本机打开
        var headerOps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        headerOps.Children.Add(UiHelpers.PrimaryButton("下载原件", p, S(11.5), () => _ = TriggerDownloadAsync(store, req, openAfter: false)));
        headerOps.Children.Add(UiHelpers.QuietButton("本机打开", p, S(11.5), false, () => _ = TriggerDownloadAsync(store, req, openAfter: true)));
        Grid.SetColumn(headerOps, 2);
        header.Children.Add(headerOps);

        root.Children.Add(header);
        root.Children.Add(UiHelpers.HairlineHorizontal(p));

        // ---- 内容主舞台 ----
        var stageHost = new Grid { Height = stageH };
        root.Children.Add(stageHost);

        using var cts = new CancellationTokenSource();
        MediaPlayer? activePlayer = null;
        MediaPlayerElement? activePlayerEl = null;
        IDisposable? activePdfStream = null;

        var dlg = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Content = root,
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light,
            Background = UiHelpers.Brush(p.Card),
            BorderBrush = UiHelpers.Brush(p.LineStrong),
            CornerRadius = new CornerRadius(14),
            MaxWidth = dialogW
        };
        dlg.Resources["ContentDialogMaxWidth"] = dialogW;
        dlg.Resources["ContentDialogMinWidth"] = Math.Min(dialogW, 560);
        dlg.Resources["ContentDialogMaxHeight"] = viewportH - 48;

        dlg.Closed += (_, _) =>
        {
            cts.Cancel();
            try
            {
                activePlayer?.Pause();
                activePlayerEl?.SetMediaPlayer(null);
                activePlayer?.Dispose();
                activePlayer = null;
                activePlayerEl = null;
            }
            catch { }
            try
            {
                activePdfStream?.Dispose();
                activePdfStream = null;
            }
            catch { }
            // 立即清空舞台视觉树，促使大图 BitmapImage 与解码纹理尽快脱离引用被 GC 回收
            stageHost.Children.Clear();
        };

        var showTask = UiHelpers.ShowDialogSafeAsync(dlg);

        // 后台启动对应原生渲染器
        switch (kind)
        {
            case MediaKind.Video:
            case MediaKind.Audio:
                (activePlayer, activePlayerEl) = await MountVideoOrAudioAsync(store, req, stageHost, stageH, kind == MediaKind.Audio, p, S, cts.Token);
                break;

            case MediaKind.Pdf:
                activePdfStream = await MountPdfViewerAsync(store, req, stageHost, stageH, p, S, cts.Token);
                break;

            case MediaKind.Image:
            case MediaKind.DesignWithPreview:
                activePdfStream = await MountImageViewerAsync(store, req, stageHost, stageH, kind == MediaKind.DesignWithPreview, p, S, cts.Token);
                break;

            default:
                MountDownloadOnlyCard(store, req, stageHost, p, S);
                break;
        }

        await showTask;
    }

    // =========================================================================
    // 1. 原生视频 / 音频播放器（MediaPlayerElement 硬解流式播放）
    // =========================================================================
    private static async Task<(MediaPlayer?, MediaPlayerElement?)> MountVideoOrAudioAsync(
        WorkspaceStore store,
        NativeMediaPreviewRequest req,
        Grid stageHost,
        double stageH,
        bool isAudio,
        ThemePalette p,
        Func<double, double> S,
        CancellationToken ct)
    {
        var loading = BuildLoadingOverlay(isAudio ? "正在加载音频流..." : "正在加载高清视频流...", p, S);
        stageHost.Children.Add(loading);

        try
        {
            var streamUrl = await ResolveBestMediaUrlAsync(store, req, preferOriginal: true, ct);
            if (ct.IsCancellationRequested) return (null, null);

            if (string.IsNullOrWhiteSpace(streamUrl))
            {
                stageHost.Children.Clear();
                stageHost.Children.Add(BuildErrorOverlay("未获取到可播放的媒体地址，请尝试点击右上角「下载原件」。", p, S));
                return (null, null);
            }

            Uri? mediaUri = null;
            if (Uri.TryCreate(streamUrl, UriKind.Absolute, out var abs) &&
                !string.Equals(abs.GetLeftPart(UriPartial.Authority), store.Api.Transport.BaseAddress.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            {
                // 外链签名直链（阿里云 OSS 或公司内网加速网关）：原生流式直播，秒开！
                mediaUri = abs;
            }
            else
            {
                // 同源鉴权路径：先缓存到本地临时文件再用原生硬解播放
                var data = await store.Api.Transfer.DownloadPreviewImageBytesAsync(streamUrl, maxBytes: 128 * 1024 * 1024, ct: ct);
                var localPath = await LocalMediaCache.SavePreviewTempFileAsync(streamUrl, req.FileName, data, ct);
                mediaUri = new Uri(localPath);
            }

            if (ct.IsCancellationRequested) return (null, null);

            var player = new MediaPlayer
            {
                AutoPlay = true,
                Source = MediaSource.CreateFromUri(mediaUri)
            };

            var mpe = new MediaPlayerElement
            {
                AreTransportControlsEnabled = true,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            mpe.TransportControls.IsZoomButtonVisible = !isAudio;
            mpe.TransportControls.IsPlaybackRateButtonVisible = true;
            mpe.TransportControls.IsPlaybackRateEnabled = true;
            mpe.TransportControls.IsCompact = isAudio;
            mpe.SetMediaPlayer(player);

            stageHost.Children.Clear();

            if (isAudio)
            {
                var audioCard = new Grid
                {
                    CornerRadius = new CornerRadius(12),
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(24)
                };
                audioCard.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                audioCard.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var cover = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                cover.Children.Add(new Border
                {
                    Width = 88,
                    Height = 88,
                    CornerRadius = new CornerRadius(22),
                    Background = UiHelpers.Brush(p.AccentSoft),
                    Child = UiHelpers.Icon("video", 36, UiHelpers.Brush(p.AccentFg))
                });
                cover.Children.Add(new TextBlock
                {
                    Text = req.FileName,
                    FontSize = S(14),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg),
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center
                });
                audioCard.Children.Add(cover);

                mpe.Height = 86;
                Grid.SetRow(mpe, 1);
                audioCard.Children.Add(mpe);
                stageHost.Children.Add(audioCard);
            }
            else
            {
                var videoFrame = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Colors.Black),
                    Child = mpe
                };
                stageHost.Children.Add(videoFrame);
            }

            return (player, mpe);
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                stageHost.Children.Clear();
                stageHost.Children.Add(BuildErrorOverlay($"无法直接播放该媒体文件（{ex.Message}），请点击右上角「本机打开」。", p, S));
            }
            return (null, null);
        }
    }

    // =========================================================================
    // 2. 原生 PDF 阅读器（Windows.Data.Pdf.PdfDocument 逐页矢量高清渲染）
    // =========================================================================
    private static async Task<IDisposable?> MountPdfViewerAsync(
        WorkspaceStore store,
        NativeMediaPreviewRequest req,
        Grid stageHost,
        double stageH,
        ThemePalette p,
        Func<double, double> S,
        CancellationToken ct)
    {
        stageHost.Children.Add(BuildLoadingOverlay("正在下载并解析 PDF 文档...", p, S));

        InMemoryRandomAccessStream? ras = null;
        try
        {
            byte[] bytes;
            if (!string.IsNullOrWhiteSpace(req.CacheKey) && LocalMediaCache.TryReadPreviewFile(req.CacheKey, out var cachedBytes))
            {
                bytes = cachedBytes;
            }
            else
            {
                var pdfUrl = await ResolveBestMediaUrlAsync(store, req, preferOriginal: true, ct);
                if (ct.IsCancellationRequested) return null;
                if (string.IsNullOrWhiteSpace(pdfUrl))
                {
                    stageHost.Children.Clear();
                    stageHost.Children.Add(BuildErrorOverlay("未获取到 PDF 地址。", p, S));
                    return null;
                }

                bytes = await store.Api.Transfer.DownloadPreviewImageBytesAsync(pdfUrl, maxBytes: 80 * 1024 * 1024, ct: ct);
                if (ct.IsCancellationRequested) return null;
                if (!string.IsNullOrWhiteSpace(req.CacheKey) && bytes.Length > 0)
                    _ = Task.Run(() => LocalMediaCache.SavePreviewTempFileAsync(req.CacheKey!, req.FileName, bytes));
            }

            // 如果服务端返回的是图片预览而不是原始 PDF 字节，直接退回到高清图片查看器
            if (!LocalMediaCache.LooksLikePdf(bytes))
            {
                await MountImageBytesViewerAsync(bytes, stageHost, stageH, false, p, S);
                return null;
            }

            ras = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            ras.Seek(0);

            var pdfDoc = await PdfDocument.LoadFromStreamAsync(ras);
            if (pdfDoc.PageCount == 0)
            {
                ras.Dispose();
                stageHost.Children.Clear();
                stageHost.Children.Add(BuildErrorOverlay("该 PDF 文档没有可渲染的页面。", p, S));
                return null;
            }

            uint currentPage = 0;
            double zoom = 1.0;

            var layout = new Grid { RowSpacing = 8 };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var pageLabel = new TextBlock
            {
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Fg),
                VerticalAlignment = VerticalAlignment.Center
            };
            var zoomLabel = new TextBlock
            {
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Sub),
                VerticalAlignment = VerticalAlignment.Center
            };
            var pageImg = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };

            async Task RenderCurrentPageAsync()
            {
                pageLabel.Text = $"第 {currentPage + 1} / {pdfDoc.PageCount} 页";
                zoomLabel.Text = $"{Math.Round(zoom * 100)}%";
                try
                {
                    using var page = pdfDoc.GetPage(currentPage);
                    var baseW = Math.Clamp((uint)Math.Round(860 * zoom), 360u, 2400u);
                    var ratio = page.Size.Width > 0 ? page.Size.Height / page.Size.Width : 1.414;
                    var opts = new PdfPageRenderOptions
                    {
                        DestinationWidth = baseW,
                        DestinationHeight = Math.Max(1u, (uint)Math.Round(baseW * ratio))
                    };
                    using var outStream = new InMemoryRandomAccessStream();
                    await page.RenderToStreamAsync(outStream, opts);
                    outStream.Seek(0);
                    var bmp = new BitmapImage();
                    await bmp.SetSourceAsync(outStream);
                    pageImg.Source = bmp;
                    pageImg.Width = baseW;
                }
                catch { }
            }

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
            bar.Children.Add(UiHelpers.QuietButton("上一页", p, S(11.5), false, () =>
            {
                if (currentPage > 0) { currentPage--; _ = RenderCurrentPageAsync(); }
            }));
            bar.Children.Add(pageLabel);
            bar.Children.Add(UiHelpers.QuietButton("下一页", p, S(11.5), false, () =>
            {
                if (currentPage + 1 < pdfDoc.PageCount) { currentPage++; _ = RenderCurrentPageAsync(); }
            }));
            bar.Children.Add(UiHelpers.HairlineVertical(p, 18));
            bar.Children.Add(UiHelpers.QuietButton("－", p, S(11.5), false, () =>
            {
                zoom = Math.Max(0.5, zoom - 0.25); _ = RenderCurrentPageAsync();
            }));
            bar.Children.Add(zoomLabel);
            bar.Children.Add(UiHelpers.QuietButton("＋", p, S(11.5), false, () =>
            {
                zoom = Math.Min(2.5, zoom + 0.25); _ = RenderCurrentPageAsync();
            }));
            bar.Children.Add(UiHelpers.QuietButton("重置", p, S(11.5), false, () =>
            {
                zoom = 1.0; _ = RenderCurrentPageAsync();
            }));
            layout.Children.Add(bar);

            var scroller = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = UiHelpers.Brush(p.Feed),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                Content = pageImg
            };
            Grid.SetRow(scroller, 1);
            layout.Children.Add(scroller);

            stageHost.Children.Clear();
            stageHost.Children.Add(layout);
            await RenderCurrentPageAsync();
            return ras;
        }
        catch (Exception ex)
        {
            ras?.Dispose();
            if (!ct.IsCancellationRequested)
            {
                stageHost.Children.Clear();
                stageHost.Children.Add(BuildErrorOverlay($"PDF 渲染失败：{ex.Message}，请点击右上角「本机打开」。", p, S));
            }
            return null;
        }
    }

    // =========================================================================
    // 3. 原生高清图片查看器（支持缩放、平移、1:1 原图）
    // =========================================================================
    private static async Task<IDisposable?> MountImageViewerAsync(
        WorkspaceStore store,
        NativeMediaPreviewRequest req,
        Grid stageHost,
        double stageH,
        bool isDesignPreview,
        ThemePalette p,
        Func<double, double> S,
        CancellationToken ct)
    {
        stageHost.Children.Add(BuildLoadingOverlay("正在加载高清预览图...", p, S));

        try
        {
            byte[] bytes;
            if (!string.IsNullOrWhiteSpace(req.CacheKey) && LocalMediaCache.TryReadPreviewFile(req.CacheKey, out var cachedBytes))
            {
                bytes = cachedBytes;
            }
            else
            {
                var imgUrl = !string.IsNullOrWhiteSpace(req.PreviewUrl)
                    ? req.PreviewUrl
                    : await ResolveBestMediaUrlAsync(store, req, preferOriginal: false, ct);

                if (ct.IsCancellationRequested) return null;
                if (string.IsNullOrWhiteSpace(imgUrl))
                {
                    stageHost.Children.Clear();
                    MountDownloadOnlyCard(store, req, stageHost, p, S);
                    return null;
                }

                bytes = await store.Api.Transfer.DownloadPreviewImageBytesAsync(imgUrl, maxBytes: 48 * 1024 * 1024, ct: ct);
                if (ct.IsCancellationRequested) return null;
                if (!string.IsNullOrWhiteSpace(req.CacheKey) && bytes.Length > 0)
                    _ = Task.Run(() => LocalMediaCache.SavePreviewTempFileAsync(req.CacheKey!, req.FileName, bytes));
            }

            if (LocalMediaCache.LooksLikePdf(bytes))
                return await MountPdfViewerAsync(store, req, stageHost, stageH, p, S, ct);

            await MountImageBytesViewerAsync(bytes, stageHost, stageH, isDesignPreview, p, S);
            return null;
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                stageHost.Children.Clear();
                stageHost.Children.Add(BuildErrorOverlay($"预览加载失败：{ex.Message}，请尝试点击「下载原件」或「本机打开」。", p, S));
            }
            return null;
        }
    }

    private static async Task MountImageBytesViewerAsync(
        byte[] bytes,
        Grid stageHost,
        double stageH,
        bool isDesignPreview,
        ThemePalette p,
        Func<double, double> S)
    {
        using var ras = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        ras.Seek(0);
        var bmp = new BitmapImage();
        await bmp.SetSourceAsync(ras);

        var layout = new Grid { RowSpacing = 8 };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var zoomLabel = new TextBlock
        {
            Text = "适应窗口",
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(11.5),
            Foreground = UiHelpers.Brush(p.Sub),
            VerticalAlignment = VerticalAlignment.Center
        };

        var img = new Image
        {
            Source = bmp,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var scroller = new ScrollViewer
        {
            ZoomMode = ZoomMode.Enabled,
            MinZoomFactor = 0.25f,
            MaxZoomFactor = 4.0f,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = UiHelpers.Brush(p.Feed),
            CornerRadius = new CornerRadius(10),
            Content = img
        };

        void ApplyZoom(float factor)
        {
            var clamped = Math.Clamp(factor, 0.25f, 4.0f);
            scroller.ChangeView(null, null, clamped);
            zoomLabel.Text = $"{Math.Round(clamped * 100)}%";
        }

        scroller.ViewChanged += (_, _) =>
        {
            zoomLabel.Text = $"{Math.Round(scroller.ZoomFactor * 100)}%";
        };

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        bar.Children.Add(UiHelpers.QuietButton("缩小", p, S(11), false, () => ApplyZoom(scroller.ZoomFactor - 0.25f)));
        bar.Children.Add(zoomLabel);
        bar.Children.Add(UiHelpers.QuietButton("放大", p, S(11), false, () => ApplyZoom(scroller.ZoomFactor + 0.25f)));
        bar.Children.Add(UiHelpers.QuietButton("1:1", p, S(11), false, () => ApplyZoom(1.0f)));
        if (isDesignPreview)
        {
            bar.Children.Add(UiHelpers.HairlineVertical(p, 16));
            bar.Children.Add(new TextBlock
            {
                Text = "当前展示设计稿预览图，点右上角可下载原件编辑",
                FontSize = S(11),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        layout.Children.Add(bar);

        Grid.SetRow(scroller, 1);
        layout.Children.Add(scroller);

        stageHost.Children.Clear();
        stageHost.Children.Add(layout);
    }

    // =========================================================================
    // 4. 源文件下载/本机打开引导卡（如无预览图的 PSD/AI/Office 等）
    // =========================================================================
    private static void MountDownloadOnlyCard(
        WorkspaceStore store,
        NativeMediaPreviewRequest req,
        Grid stageHost,
        ThemePalette p,
        Func<double, double> S)
    {
        var ext = Path.GetExtension(req.FileName ?? "").TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(ext)) ext = "FILE";

        var box = new StackPanel
        {
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        box.Children.Add(new Border
        {
            Width = 76,
            Height = 76,
            CornerRadius = new CornerRadius(18),
            Background = UiHelpers.Brush(p.AccentSoft),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = ext,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(18),
                FontWeight = FontWeights.Bold,
                Foreground = UiHelpers.Brush(p.AccentFg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        });
        box.Children.Add(new TextBlock
        {
            Text = req.FileName,
            FontSize = S(14.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(p.Fg),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 560
        });
        box.Children.Add(new TextBlock
        {
            Text = "该格式为专业源文件，客户端可直接高速下载并用您本机的对应软件打开（如 Photoshop / Illustrator / Office）。",
            FontSize = S(12),
            Foreground = UiHelpers.Brush(p.Sub),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 480
        });

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        btns.Children.Add(UiHelpers.PrimaryButton("下载并用本机程序打开", p, S(12.5), () => _ = TriggerDownloadAsync(store, req, openAfter: true)));
        btns.Children.Add(UiHelpers.QuietButton("仅下载到下载目录", p, S(12.5), false, () => _ = TriggerDownloadAsync(store, req, openAfter: false)));
        box.Children.Add(btns);

        stageHost.Children.Clear();
        stageHost.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24),
            Child = box
        });
    }

    // =========================================================================
    // 地址解析与下载动作
    // =========================================================================
    private static async Task<string?> ResolveBestMediaUrlAsync(
        WorkspaceStore store,
        NativeMediaPreviewRequest req,
        bool preferOriginal,
        CancellationToken ct)
    {
        if (preferOriginal)
        {
            if (!string.IsNullOrWhiteSpace(req.DownloadUrl)) return req.DownloadUrl;
            if (req.ResolveDownloadAsync != null)
            {
                var (url, _, _) = await req.ResolveDownloadAsync().ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(url)) return url;
            }
            return req.PreviewUrl;
        }

        if (!string.IsNullOrWhiteSpace(req.PreviewUrl)) return req.PreviewUrl;
        if (!string.IsNullOrWhiteSpace(req.DownloadUrl)) return req.DownloadUrl;
        if (req.ResolveDownloadAsync != null)
        {
            var (url, _, _) = await req.ResolveDownloadAsync().ConfigureAwait(false);
            return url;
        }
        return null;
    }

    private static async Task TriggerDownloadAsync(WorkspaceStore store, NativeMediaPreviewRequest req, bool openAfter)
    {
        try
        {
            var url = req.DownloadUrl;
            var fileName = req.FileName;
            var fileSize = req.FileSize;

            if (string.IsNullOrWhiteSpace(url) && req.ResolveDownloadAsync != null)
            {
                var resolved = await req.ResolveDownloadAsync().ConfigureAwait(false);
                url = resolved.Url;
                if (!string.IsNullOrWhiteSpace(resolved.FileName)) fileName = resolved.FileName!;
                if (resolved.FileSize > 0) fileSize = resolved.FileSize;
            }

            if (string.IsNullOrWhiteSpace(url)) url = req.PreviewUrl;
            if (string.IsNullOrWhiteSpace(url))
            {
                store.ShowToast("未获取到可用下载地址", "warn");
                return;
            }

            var savedPath = await store.EnqueueDownloadAndReturnPathAsync(fileName, url!, fileSize, req.DeliveryChannel).ConfigureAwait(false);
            if (openAfter && !string.IsNullOrWhiteSpace(savedPath) && File.Exists(savedPath))
            {
                LocalMediaCache.OpenWithSystemApp(savedPath);
            }
        }
        catch (Exception ex)
        {
            store.ShowToast($"下载失败：{ex.Message}", "warn");
        }
    }

    private static Border BuildLoadingOverlay(string text, ThemePalette p, Func<double, double> S) => new()
    {
        CornerRadius = new CornerRadius(12),
        Background = UiHelpers.Brush(p.Feed),
        Child = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new ProgressRing { IsActive = true, Width = 32, Height = 32 },
                new TextBlock { Text = text, FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Sub) }
            }
        }
    };

    private static Border BuildErrorOverlay(string text, ThemePalette p, Func<double, double> S) => new()
    {
        CornerRadius = new CornerRadius(12),
        Background = UiHelpers.Brush(p.Feed),
        Padding = new Thickness(24),
        Child = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                UiHelpers.Icon("warn", S(28), UiHelpers.Brush(p.Gold)),
                new TextBlock { Text = text, FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Sub), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 460 }
            }
        }
    };
}
