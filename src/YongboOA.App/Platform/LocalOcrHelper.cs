using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.ApplicationModel.DataTransfer;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;
using YongboOA.Core.Api;

namespace YongboOA.App.Platform;

/// <summary>
/// Windows 10 / Windows 11 兼容的本地离线轻量 OCR 与剪贴板解析助手。
/// 兼容处理：
/// 1. 自动按优先级探测 zh-Hans-CN → zh-Hans → 系统首选语言 → en-US，兼容中/英文系统与精简版 Windows；
/// 2. 自动按 OcrEngine.MaxImageDimension 缩放超大图（4K 全屏 / 手机长截图），并适度放大极小截图，避免 Win10/11 OCR 静默失败；
/// 3. 统一转换为 Gray8 像素格式，规避旧版 Win10 (19041/19044) 对 Premultiplied Alpha 位图拒绝识别的问题；
/// 4. 缺失语言包时优雅降级，不影响截图粘贴上传与文本解析。
/// </summary>
public static class LocalOcrHelper
{
    public enum OcrCapability
    {
        Unavailable,
        EnglishOrFallbackOnly,
        ChineseReady
    }

    public sealed record PastedFileData(string FileName, byte[] Bytes, string ContentType, bool IsImage);

    public sealed record ClipboardPayload(
        List<PastedFileData> Files,
        string? PlainText);

    private static (OcrEngine? Engine, OcrCapability Capability, string LanguageTag) ResolveEngine()
    {
        try
        {
            // 先查已安装识别语言列表（Win10 19041+ & Win11 全版本均支持，LTSC/精简版可能为空）
            IReadOnlyList<Language> available;
            try
            {
                available = OcrEngine.AvailableRecognizerLanguages;
            }
            catch
            {
                return (null, OcrCapability.Unavailable, "");
            }

            if (available == null || available.Count == 0)
                return (null, OcrCapability.Unavailable, "");

            // 优先简体中文，其次任意中文变体（zh-Hans / zh-CN / zh-Hant）
            var zhLang = available.FirstOrDefault(l =>
                    l.LanguageTag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(l.LanguageTag, "zh-CN", StringComparison.OrdinalIgnoreCase))
                ?? available.FirstOrDefault(l =>
                    l.LanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase));

            if (zhLang != null)
            {
                var eng = OcrEngine.TryCreateFromLanguage(zhLang);
                if (eng != null)
                    return (eng, OcrCapability.ChineseReady, zhLang.LanguageTag);
            }

            // 英文系统 / 未装中文语言包时，回退至用户语言或 en-US（仍可识别订单号、银行卡、金额数字与日期）
            var fallback = OcrEngine.TryCreateFromUserProfileLanguages()
                ?? available.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(e => e != null);
            if (fallback != null)
                return (fallback, OcrCapability.EnglishOrFallbackOnly, fallback.RecognizerLanguage?.LanguageTag ?? "en");

            return (null, OcrCapability.Unavailable, "");
        }
        catch
        {
            return (null, OcrCapability.Unavailable, "");
        }
    }

    public static bool IsAvailable => ResolveEngine().Engine != null;

    public static OcrCapability Capability => ResolveEngine().Capability;

    public static string DiagnosticHint => ResolveEngine().Capability switch
    {
        OcrCapability.ChineseReady => "Windows 本地中文 OCR 就绪",
        OcrCapability.EnglishOrFallbackOnly => "当前系统仅安装了英文 OCR 包（可识别订单号/金额/卡号，安装 Windows 简体中文语言包可识别中文标签）",
        _ => "当前精简版系统未安装 Windows OCR 语言包（仍可直接粘贴截图上传）"
    };

    public static bool IsImageFileName(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" or ".gif" or ".tif" or ".tiff";
    }

    public static string GuessContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".pdf" => "application/pdf",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".xls" => "application/vnd.ms-excel",
        _ => "application/octet-stream"
    };

    /// <summary>检测当前剪贴板是否包含图片位图或文件（用于拦截 Ctrl+V 时不干扰普通文本框粘贴）。</summary>
    public static bool ClipboardHasBitmapOrFiles()
    {
        try
        {
            var view = Clipboard.GetContent();
            return view != null && (view.Contains(StandardDataFormats.Bitmap) || view.Contains(StandardDataFormats.StorageItems));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>从剪贴板读取截图位图、复制的文件列表或纯文本（须在 UI 线程调用）。</summary>
    public static async Task<ClipboardPayload> ReadClipboardAsync()
    {
        var files = new List<PastedFileData>();
        string? plainText = null;

        try
        {
            var view = Clipboard.GetContent();
            if (view == null) return new ClipboardPayload(files, null);

            if (view.Contains(StandardDataFormats.StorageItems))
            {
                var items = await view.GetStorageItemsAsync();
                foreach (var item in items)
                {
                    if (item is StorageFile sf)
                    {
                        try
                        {
                            var bytes = await File.ReadAllBytesAsync(sf.Path);
                            files.Add(new PastedFileData(
                                sf.Name,
                                bytes,
                                string.IsNullOrWhiteSpace(sf.ContentType) ? GuessContentType(sf.Name) : sf.ContentType,
                                IsImageFileName(sf.Name)));
                        }
                        catch { }
                    }
                }
            }
            else if (view.Contains(StandardDataFormats.Bitmap))
            {
                var bmpRef = await view.GetBitmapAsync();
                using var srcStream = await bmpRef.OpenReadAsync();
                var pngBytes = await EncodeStreamToPngAsync(srcStream);
                if (pngBytes.Length > 0)
                {
                    var name = $"截图_{DateTime.Now:HHmmss}.png";
                    files.Add(new PastedFileData(name, pngBytes, "image/png", IsImage: true));
                }
            }

            if (view.Contains(StandardDataFormats.Text))
            {
                plainText = await view.GetTextAsync();
            }
        }
        catch { }

        return new ClipboardPayload(files, plainText);
    }

    /// <summary>对图片字节流执行 Windows 10/11 兼容的本地离线 OCR，并返回结构化解析结果。</summary>
    public static async Task<ApprovalTextParser.OcrParseResult> RecognizeImageBytesAsync(byte[] imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            return new ApprovalTextParser.OcrParseResult();

        var (engine, _, _) = ResolveEngine();
        if (engine == null)
            return new ApprovalTextParser.OcrParseResult();

        return await Task.Run(async () =>
        {
            try
            {
                using var ras = new InMemoryRandomAccessStream();
                await ras.WriteAsync(imageBytes.AsBuffer());
                ras.Seek(0);

                var decoder = await BitmapDecoder.CreateAsync(ras);
                var srcW = decoder.OrientedPixelWidth;
                var srcH = decoder.OrientedPixelHeight;
                if (srcW == 0 || srcH == 0)
                    return new ApprovalTextParser.OcrParseResult();

                // Win10/11 OcrEngine.MaxImageDimension 通常为 2600px，超限直接失败；同时极小截图适当放大 2x 提升数字识别率
                var maxDim = Math.Min(OcrEngine.MaxImageDimension, 2400u);
                var transform = new BitmapTransform { InterpolationMode = BitmapInterpolationMode.Fant };
                var longest = Math.Max(srcW, srcH);
                if (longest > maxDim)
                {
                    var scale = (double)maxDim / longest;
                    transform.ScaledWidth = Math.Max(1u, (uint)Math.Round(srcW * scale));
                    transform.ScaledHeight = Math.Max(1u, (uint)Math.Round(srcH * scale));
                }
                else if (srcW < 360 && longest * 2 <= maxDim)
                {
                    transform.ScaledWidth = srcW * 2;
                    transform.ScaledHeight = srcH * 2;
                }

                // 使用 Ignore Alpha 解码并转为 Gray8，兼容全版本 Win10 (19041+) 与 Win11，且内存占用仅为 1/4
                using var bgra = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Ignore,
                    transform,
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage);

                using var gray = SoftwareBitmap.Convert(bgra, BitmapPixelFormat.Gray8);
                var ocrResult = await engine.RecognizeAsync(gray);

                var lines = ocrResult.Lines
                    .Select(JoinOcrWordsSmart)
                    .Where(s => !string.IsNullOrWhiteSpace(s));
                var rawText = string.Join("\n", lines);
                return ApprovalTextParser.ParseOcrText(rawText);
            }
            catch
            {
                return new ApprovalTextParser.OcrParseResult();
            }
        }).ConfigureAwait(false);
    }

    private static string JoinOcrWordsSmart(OcrLine line)
    {
        if (line.Words.Count == 0) return "";
        var sb = new StringBuilder();
        for (var i = 0; i < line.Words.Count; i++)
        {
            var w = line.Words[i].Text;
            if (string.IsNullOrEmpty(w)) continue;
            if (sb.Length > 0)
            {
                var prev = sb[^1];
                var next = w[0];
                if (!(IsCjk(prev) && IsCjk(next)))
                    sb.Append(' ');
            }
            sb.Append(w);
        }
        return sb.ToString().Trim();
    }

    private static bool IsCjk(char c) => c is >= '\u4E00' and <= '\u9FFF';

    private static async Task<byte[]> EncodeStreamToPngAsync(IRandomAccessStream srcStream)
    {
        var decoder = await BitmapDecoder.CreateAsync(srcStream);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied);

        using var outStream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream);
        encoder.SetSoftwareBitmap(softwareBitmap);
        await encoder.FlushAsync();

        var bytes = new byte[outStream.Size];
        outStream.Seek(0);
        await outStream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }
}
