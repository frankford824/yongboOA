using System.Collections.Concurrent;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace YongboOA.App.Controls;

/// <summary>
/// Windows 原生 Composition GPU 动画工具集（Fluent Design 贝塞尔缓动曲线）：
/// 提供页面切换、浮层弹入/缩回、侧栏滑入/收起、Toast 浮现/隐退与卡片错峰入场动画。
/// </summary>
public static class MotionHelper
{
    private static volatile int _refreshHz = 60;
    private static volatile YongboOA.Core.Models.RenderPerformanceMode _renderMode = YongboOA.Core.Models.RenderPerformanceMode.Auto;

    public static int RefreshHz => _refreshHz;
    public static bool IsSoftwareMode => _renderMode == YongboOA.Core.Models.RenderPerformanceMode.Software;

    /// <summary>按当前显示器刷新率与硬件/软件加速模式动态调优动画曲线与耗时。</summary>
    public static void Configure(int refreshHz, YongboOA.Core.Models.RenderPerformanceMode mode)
    {
        _refreshHz = Math.Clamp(refreshHz, 30, 360);
        _renderMode = mode;
    }

    private static int ScaleDuration(int baseMs)
    {
        if (IsSoftwareMode) return 0;
        // 高刷屏（120Hz/144Hz/240Hz）略微收紧时长，让交互跟手更脆；低刷屏适度柔化。
        var factor = _refreshHz >= 120 ? 0.84 : _refreshHz >= 90 ? 0.92 : 1.0;
        return Math.Max(60, (int)Math.Round(baseMs * factor));
    }

    // 持有活跃 ScopedBatch 强引用，防止 CsWinRT 垃圾回收导致 Completed 回调丢失
    private static readonly ConcurrentDictionary<CompositionScopedBatch, byte> ActiveBatches = new();
    private static CubicBezierEasingFunction EaseOut(Compositor c)
        => c.CreateCubicBezierEasingFunction(new Vector2(0.10f, 0.90f), new Vector2(0.20f, 1.00f));

    private static CubicBezierEasingFunction EaseIn(Compositor c)
        => c.CreateCubicBezierEasingFunction(new Vector2(0.70f, 0.00f), new Vector2(1.00f, 0.50f));

    private static CubicBezierEasingFunction StandardEase(Compositor c)
        => c.CreateCubicBezierEasingFunction(new Vector2(0.20f, 0.00f), new Vector2(0.00f, 1.00f));

    /// <summary>通用入场动画（透明度 + 平移 + 可选缩放）。</summary>
    public static void AnimateEntrance(
        UIElement element,
        float offsetY = 12f,
        float offsetX = 0f,
        float fromScale = 1f,
        int durationMs = 240,
        int delayMs = 0)
    {
        if (IsSoftwareMode)
        {
            ResetVisual(element);
            return;
        }
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var ease = EaseOut(compositor);
            var duration = TimeSpan.FromMilliseconds(ScaleDuration(durationMs));
            var delay = TimeSpan.FromMilliseconds(delayMs);

            var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.InsertKeyFrame(0f, 0f);
            opacityAnim.InsertKeyFrame(1f, 1f, ease);
            opacityAnim.Duration = duration;
            opacityAnim.DelayTime = delay;
            visual.Opacity = 0f;
            visual.StartAnimation(nameof(Visual.Opacity), opacityAnim);

            if (MathF.Abs(offsetX) > 0.1f || MathF.Abs(offsetY) > 0.1f)
            {
                var transAnim = compositor.CreateVector3KeyFrameAnimation();
                transAnim.InsertKeyFrame(0f, new Vector3(offsetX, offsetY, 0f));
                transAnim.InsertKeyFrame(1f, Vector3.Zero, ease);
                transAnim.Duration = duration;
                transAnim.DelayTime = delay;
                visual.Properties.InsertVector3("Translation", new Vector3(offsetX, offsetY, 0f));
                visual.StartAnimation("Translation", transAnim);
            }

            if (MathF.Abs(fromScale - 1f) > 0.001f)
            {
                if (element is FrameworkElement fe)
                {
                    var cx = (float)(fe.ActualWidth > 0 ? fe.ActualWidth / 2.0 : (double.IsNaN(fe.Width) ? 240 : fe.Width / 2.0));
                    var cy = (float)(fe.ActualHeight > 0 ? fe.ActualHeight / 2.0 : (double.IsNaN(fe.Height) ? 180 : fe.Height / 2.0));
                    visual.CenterPoint = new Vector3(cx, cy, 0f);
                }
                var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
                scaleAnim.InsertKeyFrame(0f, new Vector3(fromScale, fromScale, 1f));
                scaleAnim.InsertKeyFrame(1f, Vector3.One, ease);
                scaleAnim.Duration = duration;
                scaleAnim.DelayTime = delay;
                visual.Scale = new Vector3(fromScale, fromScale, 1f);
                visual.StartAnimation(nameof(Visual.Scale), scaleAnim);
            }
        }
        catch
        {
            // Composition 不可用时静默回退到直接呈现
        }
    }

    /// <summary>通用退场动画，完成后触发回调卸载或隐藏元素。</summary>
    public static void AnimateExit(
        UIElement element,
        Action onCompleted,
        float offsetY = 8f,
        float offsetX = 0f,
        float toScale = 1f,
        int durationMs = 150)
    {
        if (IsSoftwareMode)
        {
            onCompleted();
            return;
        }
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var ease = EaseIn(compositor);
            var duration = TimeSpan.FromMilliseconds(ScaleDuration(durationMs));

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            ActiveBatches[batch] = 0;
            batch.Completed += (_, _) =>
            {
                ActiveBatches.TryRemove(batch, out _);
                try { onCompleted(); }
                catch (Exception ex) { YongboOA.App.Platform.CrashLogger.Log("MotionHelper.BatchCompleted", ex); }
            };

            var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.InsertKeyFrame(1f, 0f, ease);
            opacityAnim.Duration = duration;
            visual.StartAnimation(nameof(Visual.Opacity), opacityAnim);

            if (MathF.Abs(offsetX) > 0.1f || MathF.Abs(offsetY) > 0.1f)
            {
                var transAnim = compositor.CreateVector3KeyFrameAnimation();
                transAnim.InsertKeyFrame(1f, new Vector3(offsetX, offsetY, 0f), ease);
                transAnim.Duration = duration;
                visual.StartAnimation("Translation", transAnim);
            }

            if (MathF.Abs(toScale - 1f) > 0.001f)
            {
                if (element is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
                    visual.CenterPoint = new Vector3((float)(fe.ActualWidth / 2.0), (float)(fe.ActualHeight / 2.0), 0f);

                var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
                scaleAnim.InsertKeyFrame(1f, new Vector3(toScale, toScale, 1f), ease);
                scaleAnim.Duration = duration;
                visual.StartAnimation(nameof(Visual.Scale), scaleAnim);
            }

            batch.End();
        }
        catch
        {
            onCompleted();
        }
    }

    /// <summary>模态浮层弹出：背景遮罩淡入 + 卡片缩放上浮。</summary>
    public static void AnimateOverlayShow(UIElement scrim, UIElement? card = null, int durationMs = 220)
    {
        AnimateEntrance(scrim, offsetY: 0f, fromScale: 1f, durationMs: Math.Max(140, durationMs - 40));
        if (card != null)
            AnimateEntrance(card, offsetY: 16f, fromScale: 0.96f, durationMs: durationMs);
    }

    /// <summary>模态浮层收起：背景淡出 + 卡片轻缩下沉，完成后卸载。</summary>
    public static void AnimateOverlayHide(UIElement scrim, UIElement? card, Action onCompleted, int durationMs = 150)
    {
        if (card != null)
            AnimateExit(card, () => { }, offsetY: 10f, toScale: 0.965f, durationMs: durationMs);
        AnimateExit(scrim, onCompleted, offsetY: 0f, toScale: 1f, durationMs: durationMs);
    }

    /// <summary>模块/视图切换轻柔入场动画。</summary>
    public static void AnimatePageSwitch(UIElement content)
        => AnimateEntrance(content, offsetY: 8f, fromScale: 1f, durationMs: 200);

    /// <summary>左侧导航栏平滑滑入。</summary>
    public static void AnimateSidebarShow(UIElement sidebar)
    {
        if (IsSoftwareMode)
        {
            ResetVisual(sidebar);
            return;
        }
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(sidebar, true);
            var visual = ElementCompositionPreview.GetElementVisual(sidebar);
            var compositor = visual.Compositor;
            var ease = StandardEase(compositor);
            var duration = TimeSpan.FromMilliseconds(ScaleDuration(220));

            var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.InsertKeyFrame(0f, 0f);
            opacityAnim.InsertKeyFrame(1f, 1f, ease);
            opacityAnim.Duration = duration;
            visual.Opacity = 0f;
            visual.StartAnimation(nameof(Visual.Opacity), opacityAnim);

            var transAnim = compositor.CreateVector3KeyFrameAnimation();
            transAnim.InsertKeyFrame(0f, new Vector3(-26f, 0f, 0f));
            transAnim.InsertKeyFrame(1f, Vector3.Zero, ease);
            transAnim.Duration = duration;
            visual.Properties.InsertVector3("Translation", new Vector3(-26f, 0f, 0f));
            visual.StartAnimation("Translation", transAnim);
        }
        catch { }
    }

    /// <summary>左侧导航栏平滑滑出，完成后收起列宽。</summary>
    public static void AnimateSidebarHide(UIElement sidebar, Action onCompleted)
        => AnimateExit(sidebar, () =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(sidebar);
                visual.Opacity = 1f;
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
            }
            catch { }
            onCompleted();
        }, offsetY: 0f, offsetX: -22f, toScale: 1f, durationMs: 165);

    /// <summary>底部 Toast 弹性滑入。</summary>
    public static void AnimateToastShow(UIElement toast)
        => AnimateEntrance(toast, offsetY: 18f, fromScale: 0.96f, durationMs: 210);

    /// <summary>底部 Toast 顺滑隐退。</summary>
    public static void AnimateToastHide(UIElement toast, Action onCompleted)
        => AnimateExit(toast, () =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(toast);
                visual.Opacity = 1f;
                visual.Scale = Vector3.One;
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
            }
            catch { }
            onCompleted();
        }, offsetY: 14f, toScale: 0.96f, durationMs: 145);

    /// <summary>按钮或卡片重置视觉状态（确保未残留退场透明/位移）。</summary>
    public static void ResetVisual(UIElement element)
    {
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            visual.Opacity = 1f;
            visual.Scale = Vector3.One;
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
        }
        catch { }
    }
}
