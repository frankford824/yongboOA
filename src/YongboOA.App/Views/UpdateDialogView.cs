using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 永箔工作台软件热更新弹窗（460px 卡片）：
/// 1. 下载态仅原地更新 ProgressBar 与文案，绝不销毁重建弹窗树（杜绝 WinUI 3 进度闪烁与跨线程异常）；
/// 2. 支持强制热更新模式（forceUpdate / minSupportedBuild）：隐藏稍后/关闭/取消按钮、阻断遮罩关闭，必须升级或退出。
/// </summary>
public sealed class UpdateDialogView : Grid
{
    private readonly AppSettings _settings;
    private readonly WindowsUpdater _updater;
    private readonly Action _onClose;
    private readonly Action _onForceExit;
    private readonly StackPanel _body = new() { Spacing = 14 };
    private readonly Border _card;
    private UpdatePhaseKind? _renderedPhase;
    private bool _renderedForced;
    private TextBlock? _downloadLabel;
    private ProgressBar? _downloadBar;

    public UpdateDialogView(AppSettings settings, WindowsUpdater updater, Action onClose, Action onForceExit)
    {
        _settings = settings;
        _updater = updater;
        _onClose = onClose;
        _onForceExit = onForceExit;

        var p = _settings.CurrentPalette;
        Background = UiHelpers.Brush(136, 12, 12, 16);
        PointerReleased += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this) && _updater.CanDismissSheet)
                _onClose();
        };

        _card = UiHelpers.Card(_body, p, new Thickness(24, 22, 24, 22), 16);
        _card.Width = 460;
        _card.VerticalAlignment = VerticalAlignment.Center;
        _card.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(_card);

        _updater.PropertyChanged += OnUpdaterChanged;
        Unloaded += (_, _) => _updater.PropertyChanged -= OnUpdaterChanged;
        Render();
    }

    private void OnUpdaterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        void Apply()
        {
            // 下载中只原地更新进度条与提示文字，避免每次 1% 进度都销毁重建弹窗控件
            if (_updater.Phase == UpdatePhaseKind.Downloading
                && _renderedPhase == UpdatePhaseKind.Downloading
                && _renderedForced == _updater.IsForceUpdate
                && (e.PropertyName == nameof(WindowsUpdater.DownloadProgress)
                    || e.PropertyName == nameof(WindowsUpdater.StatusMessage)))
            {
                UpdateDownloadingProgress();
                return;
            }

            if (e.PropertyName is nameof(WindowsUpdater.Phase)
                or nameof(WindowsUpdater.Manifest)
                or nameof(WindowsUpdater.ErrorMessage)
                or nameof(WindowsUpdater.StatusMessage)
                or nameof(WindowsUpdater.IsForceUpdate))
            {
                Render();
            }
        }

        var dq = DispatcherQueue;
        if (dq != null && !dq.HasThreadAccess)
            dq.TryEnqueue(Apply);
        else
            Apply();
    }

    private void UpdateDownloadingProgress()
    {
        var pct = Math.Clamp(_updater.DownloadProgress * 100.0, 0, 100);
        if (_downloadLabel != null)
        {
            var status = string.IsNullOrWhiteSpace(_updater.StatusMessage) ? "正在下载更新…" : _updater.StatusMessage;
            _downloadLabel.Text = status.Contains("MB", StringComparison.Ordinal)
                ? $"{status}（{pct:F0}%）"
                : $"{status} {pct:F0}%";
        }
        if (_downloadBar != null)
            _downloadBar.Value = pct;
    }

    private void Render()
    {
        var p = _settings.CurrentPalette;
        var forced = _updater.IsForceUpdate;
        _renderedPhase = _updater.Phase;
        _renderedForced = forced;
        _downloadLabel = null;
        _downloadBar = null;
        _body.Children.Clear();

        _card.Background = UiHelpers.Brush(p.Card);
        _card.BorderBrush = forced ? UiHelpers.Brush(p.Bad) : UiHelpers.Brush(p.LineStrong);

        // 顶部品牌与版本头
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        top.Children.Add(UiHelpers.BrandMark(40));
        var tCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        tCol.Children.Add(new TextBlock
        {
            Text = forced ? "永箔工作台 · 强制更新" : "永箔工作台软件更新",
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = UiHelpers.Brush(p.Fg)
        });
        tCol.Children.Add(new TextBlock
        {
            Text = $"当前版本：v{WindowsUpdater.CurrentVersion}（build {WindowsUpdater.CurrentBuild}）",
            FontSize = 11.5,
            Foreground = UiHelpers.Brush(p.Muted)
        });
        top.Children.Add(tCol);
        _body.Children.Add(top);

        // 强制更新警示横幅
        if (forced && _updater.Manifest != null)
        {
            var reason = string.IsNullOrWhiteSpace(_updater.Manifest.ForceReason)
                ? "本次发布包含关键功能或安全协议更新，必须升级到最新版本后才能继续使用永箔工作台。"
                : _updater.Manifest.ForceReason!;
            _body.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Background = UiHelpers.Brush(p.BadBg),
                BorderBrush = UiHelpers.Brush(p.Bad),
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = "必须立即升级", FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = UiHelpers.Brush(p.Bad) },
                        new TextBlock { Text = reason, FontSize = 12, Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap, LineHeight = 18 }
                    }
                }
            });
        }

        switch (_updater.Phase)
        {
            case UpdatePhaseKind.Checking:
                _body.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Children =
                    {
                        new ProgressRing { Width = 18, Height = 18, IsActive = true },
                        new TextBlock { Text = "正在校验数字签名并检查新版本…", FontSize = 13, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center }
                    }
                });
                break;

            case UpdatePhaseKind.UpToDate:
                _body.Children.Add(new TextBlock
                {
                    Text = "当前已是最新版本",
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Good)
                });
                var okRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                okRow.Children.Add(UiHelpers.PrimaryButton("好的", p, 12.5, _onClose));
                _body.Children.Add(okRow);
                break;

            case UpdatePhaseKind.Available when _updater.Manifest != null:
                var m = _updater.Manifest;
                _body.Children.Add(new TextBlock
                {
                    Text = $"发现新版本 v{m.Version}（build {m.Build}）",
                    FontSize = 14.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(p.Fg)
                });
                _body.Children.Add(new TextBlock
                {
                    Text = $"发布日期：{m.PublishedAt ?? "-"} · 完整包：{m.Size / 1048576.0:F1} MB（安装版自动优先增量热更新）",
                    FontSize = 11.5,
                    Foreground = UiHelpers.Brush(p.Muted),
                    TextWrapping = TextWrapping.Wrap
                });

                if (m.Notes.Count > 0)
                {
                    var notesText = string.Join("\n", m.Notes.Select(n => $"• {n}"));
                    _body.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(12),
                        MaxHeight = 200,
                        Background = UiHelpers.Brush(12, 128, 128, 128),
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1),
                        Child = new ScrollViewer
                        {
                            Content = new TextBlock
                            {
                                Text = notesText,
                                FontSize = 12.5,
                                Foreground = UiHelpers.Brush(p.Fg),
                                TextWrapping = TextWrapping.Wrap,
                                LineHeight = 20
                            }
                        }
                    });
                }

                var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
                if (forced)
                    btns.Children.Add(UiHelpers.QuietButton("退出软件", p, 12.5, false, _onForceExit));
                else
                    btns.Children.Add(UiHelpers.QuietButton("稍后", p, 12.5, false, _onClose));

                btns.Children.Add(UiHelpers.PrimaryButton(forced ? "立即热更新" : "下载并更新", p, 12.5, () => _updater.Install()));
                _body.Children.Add(btns);
                break;

            case UpdatePhaseKind.Downloading:
                _downloadLabel = new TextBlock { FontSize = 13, Foreground = UiHelpers.Brush(p.Fg), TextWrapping = TextWrapping.Wrap };
                _downloadBar = new ProgressBar { Maximum = 100, Foreground = UiHelpers.Brush(p.Accent) };
                UpdateDownloadingProgress();
                _body.Children.Add(_downloadLabel);
                _body.Children.Add(_downloadBar);
                if (!forced)
                {
                    var cancelRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                    cancelRow.Children.Add(UiHelpers.QuietButton("取消", p, 12.5, false, () => _updater.Cancel()));
                    _body.Children.Add(cancelRow);
                }
                else
                {
                    _body.Children.Add(new TextBlock
                    {
                        Text = "正在执行强制热更新，完成后将自动重启，请勿关闭窗口…",
                        FontSize = 11.5,
                        Foreground = UiHelpers.Brush(p.Muted)
                    });
                }
                break;

            case UpdatePhaseKind.Verifying:
                _body.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Children =
                    {
                        new ProgressRing { Width = 18, Height = 18, IsActive = true },
                        new TextBlock { Text = _updater.StatusMessage ?? "正在校验数字签名与 SHA-256…", FontSize = 13, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center }
                    }
                });
                break;

            case UpdatePhaseKind.Installing:
                _body.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Children =
                    {
                        new ProgressRing { Width = 18, Height = 18, IsActive = true },
                        new TextBlock { Text = _updater.StatusMessage ?? "正在应用更新并准备重启…", FontSize = 13, Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center }
                    }
                });
                break;

            case UpdatePhaseKind.Failed:
                _body.Children.Add(new TextBlock
                {
                    Text = _updater.ErrorMessage ?? "更新失败",
                    FontSize = 12.5,
                    Foreground = UiHelpers.Brush(p.Bad),
                    TextWrapping = TextWrapping.Wrap
                });
                var fBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
                if (forced)
                    fBtns.Children.Add(UiHelpers.QuietButton("退出软件", p, 12.5, false, _onForceExit));
                else
                    fBtns.Children.Add(UiHelpers.QuietButton("关闭", p, 12.5, false, _onClose));

                if (_updater.Manifest != null)
                    fBtns.Children.Add(UiHelpers.PrimaryButton("重试更新", p, 12.5, () => _updater.Install()));
                else
                    fBtns.Children.Add(UiHelpers.PrimaryButton("重试检查", p, 12.5, () => _ = _updater.CheckAsync(userInitiated: true)));

                _body.Children.Add(fBtns);
                break;
        }
    }
}
