using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>标题栏右上角 Aa 外观浮窗：3 种点睛色、6 种皮肤、4 种中文字体与 85%~125% 全局界面缩放。</summary>
public sealed class AppearanceFlyoutView : StackPanel
{
    private readonly WorkspaceStore _store;
    private readonly Action _onClose;

    public AppearanceFlyoutView(WorkspaceStore store, Action onClose)
    {
        _store = store;
        _onClose = onClose;
        Width = 336;
        Spacing = 12;
        Padding = new Thickness(14);
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        Build();
    }

    private void Build()
    {
        Children.Clear();
        var s = _store.Settings;
        var p = s.CurrentPalette;
        RequestedTheme = p.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        Background = UiHelpers.Brush(p.Card);
        BorderBrush = UiHelpers.Brush(p.LineStrong);
        UiHelpers.ApplyAccentResources(Resources, p);

        // 同步刷新宿主 FlyoutPresenter，避免实时切换深/浅皮肤时外框残留旧主题底色
        if (Parent is FlyoutPresenter presenter)
        {
            presenter.RequestedTheme = RequestedTheme;
            presenter.Background = UiHelpers.Brush(p.Card);
            presenter.BorderBrush = UiHelpers.Brush(p.LineStrong);
        }

        // 1. 点睛色
        Children.Add(SectionLabel("点睛色", p));
        var accentGrid = MakeGrid(3);
        var accents = Enum.GetValues<AccentTheme>();
        for (var i = 0; i < accents.Length; i++)
        {
            var a = accents[i];
            var on = s.Accent == a;
            var btn = SwatchChip(a.Label(), a.SwatchRgb(), on, p, () => { s.Accent = a; Build(); });
            Grid.SetColumn(btn, i);
            accentGrid.Children.Add(btn);
        }
        Children.Add(accentGrid);

        // 2. 皮肤 (2 × 3)
        Children.Add(SectionLabel("皮肤", p));
        var skins = Enum.GetValues<AppSkin>();
        for (var row = 0; row < 2; row++)
        {
            var skinGrid = MakeGrid(3);
            for (var col = 0; col < 3; col++)
            {
                var idx = row * 3 + col;
                if (idx >= skins.Length) continue;
                var sk = skins[idx];
                var on = s.Skin == sk;
                var btn = SwatchChip(sk.Label(), sk.SwatchRgb(), on, p, () => { s.Skin = sk; Build(); });
                Grid.SetColumn(btn, col);
                skinGrid.Children.Add(btn);
            }
            Children.Add(skinGrid);
        }

        // 3. 字体 (4 列，真实字体预览)
        Children.Add(SectionLabel("字体", p));
        var fontGrid = MakeGrid(4);
        var fonts = Enum.GetValues<AppFont>();
        for (var i = 0; i < fonts.Length; i++)
        {
            var f = fonts[i];
            var on = s.Font == f;
            var tb = new TextBlock
            {
                Text = f.Label(),
                FontFamily = FontCatalog.Resolve(f),
                Tag = FontCatalog.KeepFontTag,
                FontSize = 12.5,
                FontWeight = on ? FontWeights.Bold : FontWeights.Normal,
                Foreground = on ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Fg)
            };
            var btn = new Button
            {
                Content = tb,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinHeight = 32,
                Padding = new Thickness(4),
                CornerRadius = new CornerRadius(8),
                Background = on ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(14, 128, 128, 128),
                BorderBrush = on ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1)
            };
            var captured = f;
            btn.Click += (_, _) => { s.Font = captured; Build(); };
            Grid.SetColumn(btn, i);
            fontGrid.Children.Add(btn);
        }
        Children.Add(fontGrid);

        // 4. 界面缩放 85% ~ 125%
        var scaleHeader = SectionLabel($"界面缩放 {s.UiScalePercent}%", p);
        Children.Add(scaleHeader);

        var scaleRow = new Grid { ColumnSpacing = 8 };
        scaleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        scaleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        scaleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var slider = new Slider
        {
            Minimum = 85,
            Maximum = 125,
            StepFrequency = 5,
            Value = s.UiScalePercent,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.ValueChanged += (_, e) =>
        {
            var next = (int)Math.Round(e.NewValue);
            if (next != s.UiScalePercent) s.UiScalePercent = next;
            scaleHeader.Text = $"界面缩放 {next}%";
        };

        var decBtn = UiHelpers.QuietButton("A-", p, 12, false, () =>
        {
            s.AdjustScale(-5);
            slider.Value = s.UiScalePercent;
        });
        var incBtn = UiHelpers.QuietButton("A+", p, 12, false, () =>
        {
            s.AdjustScale(5);
            slider.Value = s.UiScalePercent;
        });

        scaleRow.Children.Add(decBtn);
        Grid.SetColumn(slider, 1);
        scaleRow.Children.Add(slider);
        Grid.SetColumn(incBtn, 2);
        scaleRow.Children.Add(incBtn);
        Children.Add(scaleRow);

        // 5. 底部操作行
        var foot = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var resetBtn = UiHelpers.QuietButton("恢复默认", p, 12, false, () =>
        {
            s.ResetAppearance();
            Build();
        });
        foot.Children.Add(resetBtn);

        var doneBtn = UiHelpers.GhostButton("完成", p, 12.5, _onClose);
        Grid.SetColumn(doneBtn, 2);
        foot.Children.Add(doneBtn);
        Children.Add(foot);

        FontCatalog.ApplyToElementTree(this, s.Font);
    }

    private static TextBlock SectionLabel(string text, ThemePalette p) => new()
    {
        Text = text,
        FontSize = 11.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = UiHelpers.Brush(p.Muted)
    };

    private static Grid MakeGrid(int cols)
    {
        var g = new Grid { ColumnSpacing = 6 };
        for (var i = 0; i < cols; i++)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        return g;
    }

    private static Button SwatchChip(string label, RgbColor swatch, bool on, ThemePalette p, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            Background = UiHelpers.Brush(swatch),
            BorderBrush = UiHelpers.Brush(60, 0, 0, 0),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontWeight = on ? FontWeights.Bold : FontWeights.Normal,
            Foreground = on ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Fg),
            VerticalAlignment = VerticalAlignment.Center
        });

        var btn = new Button
        {
            Content = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 32,
            Padding = new Thickness(6, 4, 6, 4),
            CornerRadius = new CornerRadius(8),
            Background = on ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(14, 128, 128, 128),
            BorderBrush = on ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }
}
