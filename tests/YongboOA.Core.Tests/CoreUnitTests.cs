using Xunit;
using YongboOA.Core.Models;
using YongboOA.Core.Services;

namespace YongboOA.Core.Tests;

public sealed class CoreUnitTests
{
    [Fact]
    public void DemoSeeder_ContainsExpectedPrototypeEntities()
    {
        var snap = DemoDataSeeder.CreateInitialSnapshot();

        Assert.Equal(6, snap.Tasks.Count);
        Assert.Equal("RW-1203-0068", snap.Tasks[0].Id);
        Assert.Equal("山野集市 · 春季主视觉", snap.Tasks[0].Title);
        Assert.Equal(4, snap.Tasks[0].Version);
        Assert.Equal(3, snap.Threads["RW-1203-0068"].Count);
        Assert.Equal(3, snap.Bills.Count);
        Assert.Equal(3, snap.Uploads.Count);
        Assert.Equal(3, snap.Notifications.Count);
        Assert.Equal(2, snap.Notifications.Count(n => !n.IsRead));
        Assert.Equal(4, DemoDataSeeder.People.Count);
        Assert.Equal(3, DemoDataSeeder.Settlements.Count);
        Assert.Equal(12, DemoDataSeeder.SalesTrend.Count);
    }

    [Theory]
    [InlineData(AppSkin.Light, false)]
    [InlineData(AppSkin.Paper, false)]
    [InlineData(AppSkin.EInk, false)]
    [InlineData(AppSkin.Dark, true)]
    [InlineData(AppSkin.Night, true)]
    [InlineData(AppSkin.Ink, true)]
    public void ThemePalette_MatchesDarkFlagAndAccentSwatches(AppSkin skin, bool expectedDark)
    {
        foreach (var accent in Enum.GetValues<AccentTheme>())
        {
            var palette = ThemeExtensions.BuildPalette(skin, accent);
            Assert.Equal(expectedDark, palette.IsDark);
            Assert.Equal(accent.SwatchRgb(), palette.Accent);
        }
    }

    [Fact]
    public void Settings_PersistsAndReloadsAppearanceAndScale()
    {
        var tmpFile = Path.Combine(Path.GetTempPath(), $"yongbo-settings-{Guid.NewGuid():N}.json");
        try
        {
            var s1 = new AppSettings(tmpFile)
            {
                Accent = AccentTheme.Blue,
                Skin = AppSkin.Paper,
                Font = AppFont.Song,
                UiScalePercent = 115,
                MinimizeToTrayOnClose = true
            };

            var s2 = new AppSettings(tmpFile);
            Assert.Equal(AccentTheme.Blue, s2.Accent);
            Assert.Equal(AppSkin.Paper, s2.Skin);
            Assert.Equal(AppFont.Song, s2.Font);
            Assert.Equal(115, s2.UiScalePercent);
            Assert.True(s2.MinimizeToTrayOnClose);

            s2.AdjustScale(50);
            Assert.Equal(125, s2.UiScalePercent);
            s2.AdjustScale(-100);
            Assert.Equal(85, s2.UiScalePercent);
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    [Fact]
    public void WorkspacePersistence_RoundTripsMutations()
    {
        var tmpFile = Path.Combine(Path.GetTempPath(), $"yongbo-ws-{Guid.NewGuid():N}.json");
        try
        {
            var p = new WorkspacePersistence(tmpFile);
            var snap = p.LoadOrSeed();
            snap.Tasks[0].Version = 5;
            snap.Bills[0].State = "待付款";
            p.Save(snap);

            var reloaded = p.LoadOrSeed();
            Assert.Equal(5, reloaded.Tasks[0].Version);
            Assert.Equal("待付款", reloaded.Bills[0].State);
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    [Fact]
    public void FontResolution_ResolvesInstalledCandidateOrFallback()
    {
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Noto Serif SC", "LXGW WenKai" };
        Assert.Equal("Noto Serif SC", AppFont.Song.ResolveFontFamilyName(installed));
        Assert.Equal("LXGW WenKai", AppFont.Kai.ResolveFontFamilyName(installed));
        Assert.Equal("Microsoft YaHei UI", AppFont.Hei.ResolveFontFamilyName(installed));
    }
}
