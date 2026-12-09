using System.Runtime.InteropServices;

namespace YongboOA.App.Platform;

/// <summary>
/// Windows 任务栏图标未读角标（ITaskbarList3 + DPI 感知 + 4× 超采样抗锯齿圆环与锐利白字 + 真 32-bit 预乘 Alpha HICON）。
/// 彻底消除 16px 硬切圆在高分屏上的锯齿八边形与发糊问题。
/// </summary>
public sealed class TaskbarBadgeHelper : IDisposable
{
    private const int SM_CXSMICON = 49;
    private const uint ANTIALIASED_QUALITY = 4;
    private const uint DT_SINGLELINE = 0x00000020;
    private const uint DT_CENTER = 0x00000001;
    private const uint DT_VCENTER = 0x00000004;
    private const uint DT_NOPREFIX = 0x00000800;

    private ITaskbarList3? _taskbar;
    private IntPtr _currentIcon;
    private int _lastCount;
    private uint _lastDpi;

    public TaskbarBadgeHelper()
    {
        try
        {
            var clsid = new Guid("56FDF344-FD6D-11d0-958A-006097C9A090");
            var type = Type.GetTypeFromCLSID(clsid);
            if (type != null)
            {
                _taskbar = Activator.CreateInstance(type) as ITaskbarList3;
                _taskbar?.HrInit();
            }
        }
        catch { _taskbar = null; }
    }

    public void SetBadgeCount(IntPtr hwnd, int count)
    {
        if (_taskbar == null || hwnd == IntPtr.Zero) return;
        try
        {
            if (count <= 0)
            {
                _lastCount = 0;
                _taskbar.SetOverlayIcon(hwnd, IntPtr.Zero, null);
                DestroyCurrentIcon();
                return;
            }

            var dpi = GetWindowDpiSafe(hwnd);
            if (count == _lastCount && dpi == _lastDpi && _currentIcon != IntPtr.Zero)
                return;

            var label = count > 99 ? "99+" : count.ToString();
            var size = ResolveTargetIconSize(dpi);
            var hIcon = CreateBadgeIcon(label, size);
            if (hIcon == IntPtr.Zero) return;

            _taskbar.SetOverlayIcon(hwnd, hIcon, $"{count} 条未读通知");
            DestroyCurrentIcon();
            _currentIcon = hIcon;
            _lastCount = count;
            _lastDpi = dpi;
        }
        catch { }
    }

    public void RefreshForDpi(IntPtr hwnd)
    {
        if (_lastCount > 0)
            SetBadgeCount(hwnd, _lastCount);
    }

    private static uint GetWindowDpiSafe(IntPtr hwnd)
    {
        try
        {
            var dpi = GetDpiForWindow(hwnd);
            return dpi >= 96 ? dpi : 96u;
        }
        catch
        {
            return 96u;
        }
    }

    private static int ResolveTargetIconSize(uint dpi)
    {
        var sm = 16;
        try { sm = GetSystemMetricsForDpi(SM_CXSMICON, dpi); } catch { }
        // 至少使用 32px 真 32-bit 预乘 Alpha 渲染（高分屏 200% 原生 1:1，100%~150% 由 DWM 高质量滤镜下采样无锯齿）
        return Math.Clamp(Math.Max(32, sm), 32, 64);
    }

    private static IntPtr CreateBadgeIcon(string text, int size)
    {
        var pixels = RenderBadgePixels(text, size);
        var screenDc = GetDC(IntPtr.Zero);
        IntPtr colorBmp = IntPtr.Zero, maskBmp = IntPtr.Zero;

        try
        {
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = size,
                    biHeight = -size, // top-down 32bpp BGRA
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };

            colorBmp = CreateDIBSection(screenDc, ref bmi, 0, out var colorBits, IntPtr.Zero, 0);
            if (colorBmp == IntPtr.Zero || colorBits == IntPtr.Zero)
                return IntPtr.Zero;

            Marshal.Copy(pixels, 0, colorBits, pixels.Length);

            // 全 0 单色掩码：告知 Windows 完全使用 32bpp Color DIB 的 8-bit Alpha 通道，避免 1-bit 硬裁切锯齿
            var maskStride = ((size + 15) / 16) * 2;
            var zeroMask = new byte[maskStride * size];
            maskBmp = CreateBitmap(size, size, 1, 1, zeroMask);

            var ii = new ICONINFO { fIcon = true, hbmColor = colorBmp, hbmMask = maskBmp };
            return CreateIconIndirect(ref ii);
        }
        finally
        {
            if (colorBmp != IntPtr.Zero) DeleteObject(colorBmp);
            if (maskBmp != IntPtr.Zero) DeleteObject(maskBmp);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>
    /// 生成 size×size 预乘 BGRA 像素数组：
    /// 1) 4×4 子像素解析超采样（SSAA）绘制平滑正圆、柔和阴影、清晰白描边与绯红渐变填充；
    /// 2) 4× 超采样离屏渲染抗锯齿 Segoe UI Bold 数字并盒滤下采样，与底图精确 Alpha 合成。
    /// </summary>
    private static int[] RenderBadgePixels(string text, int size)
    {
        var textAlpha = RenderSupersampledTextAlpha(text, size, scale: 4);
        var result = new int[size * size];

        const int ss = 4;
        const double invSs = 1.0 / ss;
        const double sampleWeight = 1.0 / (ss * ss);

        var cx = size * 0.5;
        var cy = size * 0.5;
        // 留出 0.5px 抗锯齿余量，杜绝边缘被画布边界裁平
        var outerR = size * 0.5 - 0.65;
        var borderWidth = Math.Max(1.6, size * 0.068);
        var innerR = outerR - borderWidth;

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                double accR = 0, accG = 0, accB = 0, accA = 0;

                for (var sy = 0; sy < ss; sy++)
                {
                    var py = y + (sy + 0.5) * invSs;
                    var dy = py - cy;
                    var tGrad = Math.Clamp(py / size, 0.0, 1.0);
                    // 品牌绯红纵向渐变：#EA3D4B -> #C01828
                    var fillR = 234.0 + (192.0 - 234.0) * tGrad;
                    var fillG = 61.0 + (24.0 - 61.0) * tGrad;
                    var fillB = 75.0 + (40.0 - 75.0) * tGrad;

                    for (var sx = 0; sx < ss; sx++)
                    {
                        var px = x + (sx + 0.5) * invSs;
                        var dx = px - cx;
                        var dist = Math.Sqrt(dx * dx + dy * dy);

                        if (dist <= innerR)
                        {
                            accR += fillR * sampleWeight;
                            accG += fillG * sampleWeight;
                            accB += fillB * sampleWeight;
                            accA += sampleWeight;
                        }
                        else if (dist <= outerR)
                        {
                            // 洁白高亮描边（微暖白，在浅/深任务栏上对比度均极佳）
                            accR += 255.0 * sampleWeight;
                            accG += 255.0 * sampleWeight;
                            accB += 255.0 * sampleWeight;
                            accA += sampleWeight;
                        }
                    }
                }

                // 合成 4× 超采样锐利白字
                var ta = textAlpha[y * size + x];
                if (ta > 0.001 && accA > 0.001)
                {
                    // 轻度提升文字笔画对比度，让 2~3 位小数字在任务栏 16~24px 上依然清晰锐利
                    var boostedTa = Math.Clamp(Math.Pow(ta, 0.85), 0.0, 1.0);
                    // 文字仅落在红底圆内
                    var srcR = 255.0 * boostedTa;
                    var srcG = 255.0 * boostedTa;
                    var srcB = 255.0 * boostedTa;
                    var invTa = 1.0 - boostedTa;
                    accR = srcR + accR * invTa;
                    accG = srcG + accG * invTa;
                    accB = srcB + accB * invTa;
                }

                // 转为 Windows 预乘 BGRA（注意 accR/G/B 在 SSAA 中已经按 alpha 累加即预乘值）
                var aByte = (byte)Math.Clamp((int)Math.Round(accA * 255.0), 0, 255);
                var rByte = (byte)Math.Clamp((int)Math.Round(accR), 0, aByte);
                var gByte = (byte)Math.Clamp((int)Math.Round(accG), 0, aByte);
                var bByte = (byte)Math.Clamp((int)Math.Round(accB), 0, aByte);

                result[y * size + x] = (aByte << 24) | (rByte << 16) | (gByte << 8) | bByte;
            }
        }

        return result;
    }

    private static double[] RenderSupersampledTextAlpha(string text, int size, int scale)
    {
        var alpha = new double[size * size];
        var hi = size * scale;
        var screenDc = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screenDc);
        IntPtr bmp = IntPtr.Zero, font = IntPtr.Zero;

        try
        {
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = hi,
                    biHeight = -hi,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };

            bmp = CreateDIBSection(screenDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            if (bmp == IntPtr.Zero || bits == IntPtr.Zero) return alpha;

            var oldBmp = SelectObject(memDc, bmp);

            // 黑底白字：字体亮度通道即精确 Alpha 覆盖率
            var fullRect = new RECT { Left = 0, Top = 0, Right = hi, Bottom = hi };
            FillRect(memDc, ref fullRect, GetStockObject(4)); // BLACK_BRUSH

            var fontHeightRatio = text.Length >= 3 ? 0.50 : text.Length == 2 ? 0.62 : 0.70;
            var fontHeight = -(int)Math.Round(hi * fontHeightRatio);
            font = CreateFontW(
                fontHeight, 0, 0, 0,
                700, // FW_BOLD
                0, 0, 0, 1, 0, 0,
                ANTIALIASED_QUALITY,
                0,
                "Segoe UI");

            var oldFont = SelectObject(memDc, font);
            SetBkMode(memDc, 1); // TRANSPARENT
            SetTextColor(memDc, 0x00FFFFFF);

            // 略微上移 ~2% 修正 Segoe UI 数字基线视觉居中
            var drawRect = new RECT
            {
                Left = 0,
                Top = -(int)Math.Round(hi * 0.02),
                Right = hi,
                Bottom = hi - (int)Math.Round(hi * 0.02)
            };
            DrawTextW(memDc, text, text.Length, ref drawRect, DT_SINGLELINE | DT_CENTER | DT_VCENTER | DT_NOPREFIX);
            GdiFlush();

            var hiPixels = new int[hi * hi];
            Marshal.Copy(bits, hiPixels, 0, hiPixels.Length);

            var invArea = 1.0 / (scale * scale * 255.0);
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var sum = 0;
                    var baseY = y * scale;
                    var baseX = x * scale;
                    for (var sy = 0; sy < scale; sy++)
                    {
                        var rowOffset = (baseY + sy) * hi + baseX;
                        for (var sx = 0; sx < scale; sx++)
                        {
                            // 白字 R/G/B 相等，取绿色通道即可
                            sum += (hiPixels[rowOffset + sx] >> 8) & 0xFF;
                        }
                    }
                    alpha[y * size + x] = sum * invArea;
                }
            }

            SelectObject(memDc, oldFont);
            SelectObject(memDc, oldBmp);
            return alpha;
        }
        finally
        {
            if (font != IntPtr.Zero) DeleteObject(font);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void DestroyCurrentIcon()
    {
        if (_currentIcon != IntPtr.Zero) { DestroyIcon(_currentIcon); _currentIcon = IntPtr.Zero; }
    }

    public void Dispose()
    {
        DestroyCurrentIcon();
        _taskbar = null;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }
    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] private static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawTextW(IntPtr hdc, string lpchText, int cchText, ref RECT lprc, uint format);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, byte[]? lpBits);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr ho);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int i);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr hdc, uint color);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight, uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fFullscreen);
        void SetProgressValue(IntPtr hwnd, ulong ullCompleted, ulong ullTotal);
        void SetProgressState(IntPtr hwnd, int tbpFlags);
        void RegisterTab(IntPtr hwndTab, IntPtr hwndMDI);
        void UnregisterTab(IntPtr hwndTab);
        void SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        void SetTabActive(IntPtr hwndTab, IntPtr hwndMDI, uint dwReserved);
        void ThumbBarAddButtons(IntPtr hwnd, uint cButtons, IntPtr pButtons);
        void ThumbBarUpdateButtons(IntPtr hwnd, uint cButtons, IntPtr pButtons);
        void ThumbBarSetImageList(IntPtr hwnd, IntPtr himl);
        void SetOverlayIcon(IntPtr hwnd, IntPtr hIcon, [MarshalAs(UnmanagedType.LPWStr)] string? pszDescription);
        void SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string? pszTip);
        void SetThumbnailClip(IntPtr hwnd, IntPtr prcClip);
    }
}
