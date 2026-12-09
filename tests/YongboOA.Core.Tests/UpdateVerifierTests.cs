using System.Text;
using System.Text.Json;
using Xunit;
using YongboOA.Core.Models;
using YongboOA.Core.Update;

namespace YongboOA.Core.Tests;

public sealed class UpdateVerifierTests
{
    [Fact]
    public void EmbeddedOtaConfig_RevealsHttpsManifestAndValid32BytePublicKey()
    {
        var url = OtaConfig.ManifestUrl;
        var pub = OtaConfig.PublicKey;

        Assert.NotNull(url);
        Assert.Equal("https", url!.Scheme);
        Assert.EndsWith("/yongbooa/win/releases.win.json", url.AbsolutePath);
        Assert.NotNull(pub);
        Assert.Equal(32, pub!.Length);
    }

    [Fact]
    public void Ed25519_SignVerifyAndForceFields_RoundTripSucceeds()
    {
        var (priv, pub) = UpdateVerifier.GenerateKeyPair();
        var json = """
        {
          "version": "1.0.2",
          "build": 12,
          "minimumSystem": "10.0.19041",
          "file": "YongboOA-win-x64-Setup.exe",
          "size": 10485760,
          "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
          "notes": ["高清任务栏角标", "支持强制热更新"],
          "publishedAt": "2026-12-09T09:00:00Z",
          "forceUpdate": true,
          "minSupportedBuild": 10,
          "forceReason": "结算协议升级，须立即升级"
        }
        """;
        var raw = Encoding.UTF8.GetBytes(json);
        var sigB64 = Convert.ToBase64String(UpdateVerifier.Sign(priv, raw));

        var parsed = UpdateVerifier.VerifyAndParseManifest(raw, sigB64, pub);

        Assert.Equal("1.0.2", parsed.Version);
        Assert.Equal(12, parsed.Build);
        Assert.True(parsed.ForceUpdate);
        Assert.Equal(10, parsed.MinSupportedBuild);
        Assert.Equal("结算协议升级，须立即升级", parsed.ForceReason);
        Assert.Equal(2, parsed.Notes.Count);
    }

    [Fact]
    public void Ed25519_TamperedManifestForceFlag_ThrowsBadSignature()
    {
        var (priv, pub) = UpdateVerifier.GenerateKeyPair();
        var original = Encoding.UTF8.GetBytes("""{"version":"1.0.2","build":5,"file":"YongboOA-win-x64-Setup.exe","size":10,"sha256":"abc","forceUpdate":false}""");
        var sigB64 = Convert.ToBase64String(UpdateVerifier.Sign(priv, original));

        var tampered = Encoding.UTF8.GetBytes("""{"version":"1.0.2","build":5,"file":"YongboOA-win-x64-Setup.exe","size":10,"sha256":"abc","forceUpdate":true}""");
        var ex = Assert.Throws<UpdateException>(() => UpdateVerifier.VerifyAndParseManifest(tampered, sigB64, pub));
        Assert.Equal(UpdateErrorKind.BadSignature, ex.Kind);
    }

    [Theory]
    [InlineData(5, false, null, 4, false)]
    [InlineData(5, true, null, 4, true)]
    [InlineData(5, true, null, 5, false)]
    [InlineData(5, false, 4, 3, true)]
    [InlineData(5, false, 4, 4, false)]
    [InlineData(5, false, 10, 5, false)]
    public void IsForceRequired_EvaluatesForceFlagAndMinSupportedBuildCorrectly(
        int remoteBuild,
        bool forceUpdate,
        int? minSupportedBuild,
        int currentBuild,
        bool expectedForce)
    {
        var manifest = new UpdateManifest
        {
            Version = "1.0.5",
            Build = remoteBuild,
            ForceUpdate = forceUpdate,
            MinSupportedBuild = minSupportedBuild
        };

        Assert.Equal(expectedForce, UpdateVerifier.IsForceRequired(manifest, currentBuild));
    }

    [Fact]
    public void SystemSatisfies_ComparesWindowsBuildVersionsProperly()
    {
        Assert.True(UpdateVerifier.SystemSatisfies("10.0.19041", new Version(10, 0, 26200)));
        Assert.True(UpdateVerifier.SystemSatisfies("10.0.19041", new Version(10, 0, 19041)));
        Assert.False(UpdateVerifier.SystemSatisfies("10.0.22000", new Version(10, 0, 19041)));
        Assert.True(UpdateVerifier.SystemSatisfies(null, new Version(10, 0, 10240)));
    }

    [Fact]
    public void AppSettings_DefaultsMinimizeToTrayAndAutoCheckUpdatesToTrue()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"yongbooa-settings-test-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings(tmp);
            Assert.True(settings.MinimizeToTrayOnClose);
            Assert.True(settings.AutoCheckUpdates);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
