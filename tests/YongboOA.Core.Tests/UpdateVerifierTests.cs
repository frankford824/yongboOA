using System.Text;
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
    public void Ed25519_SignVerifyAndForceAndInstallerFields_RoundTripSucceeds()
    {
        var (priv, pub) = UpdateVerifier.GenerateKeyPair();
        var json = """
        {
          "version": "1.0.2",
          "build": 12,
          "minimumSystem": "10.0.19041",
          "file": "YongboOA-1.0.2-win-x64-Setup.exe",
          "size": 52428800,
          "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
          "installerType": "inno",
          "silentArgs": "/SP- /SILENT /DIR=\"{DIR}\" /AUTOUPGRADE=1",
          "notes": ["精装安装向导", "支持自定义目录原地热更新"],
          "publishedAt": "2026-12-10T09:00:00Z",
          "forceUpdate": true,
          "minSupportedBuild": 10,
          "minSupportedVersion": "1.0.1",
          "forceReason": "结算协议升级，须立即升级"
        }
        """;
        var raw = Encoding.UTF8.GetBytes(json);
        var sigB64 = Convert.ToBase64String(UpdateVerifier.Sign(priv, raw));

        var parsed = UpdateVerifier.VerifyAndParseManifest(raw, sigB64, pub);

        Assert.Equal("1.0.2", parsed.Version);
        Assert.Equal(12, parsed.Build);
        Assert.Equal("inno", parsed.InstallerType);
        Assert.Equal("/SP- /SILENT /DIR=\"{DIR}\" /AUTOUPGRADE=1", parsed.SilentArgs);
        Assert.True(parsed.ForceUpdate);
        Assert.Equal(10, parsed.MinSupportedBuild);
        Assert.Equal("1.0.1", parsed.MinSupportedVersion);
        Assert.Equal("结算协议升级，须立即升级", parsed.ForceReason);
        Assert.Equal(2, parsed.Notes.Count);
    }

    [Fact]
    public void Ed25519_TamperedManifestForceOrSilentArgs_ThrowsBadSignature()
    {
        var (priv, pub) = UpdateVerifier.GenerateKeyPair();
        var original = Encoding.UTF8.GetBytes("""{"version":"1.0.2","build":5,"file":"YongboOA-win-x64-Setup.exe","size":10,"sha256":"abc","installerType":"inno","forceUpdate":false}""");
        var sigB64 = Convert.ToBase64String(UpdateVerifier.Sign(priv, original));

        var tamperedForce = Encoding.UTF8.GetBytes("""{"version":"1.0.2","build":5,"file":"YongboOA-win-x64-Setup.exe","size":10,"sha256":"abc","installerType":"inno","forceUpdate":true}""");
        var ex1 = Assert.Throws<UpdateException>(() => UpdateVerifier.VerifyAndParseManifest(tamperedForce, sigB64, pub));
        Assert.Equal(UpdateErrorKind.BadSignature, ex1.Kind);

        var tamperedArgs = Encoding.UTF8.GetBytes("""{"version":"1.0.2","build":5,"file":"YongboOA-win-x64-Setup.exe","size":10,"sha256":"abc","installerType":"inno","silentArgs":"/EVIL","forceUpdate":false}""");
        var ex2 = Assert.Throws<UpdateException>(() => UpdateVerifier.VerifyAndParseManifest(tamperedArgs, sigB64, pub));
        Assert.Equal(UpdateErrorKind.BadSignature, ex2.Kind);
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
    public void SemVerFallback_DetectsNewerVersionWhenBuildUnchangedAndMinSupportedVersion()
    {
        var manifest = new UpdateManifest
        {
            Version = "1.1.0",
            Build = 1,
            MinSupportedVersion = "1.0.5"
        };

        Assert.True(UpdateVerifier.IsUpdateAvailable(manifest, currentBuild: 1, currentVersion: "1.0.0", new Version(10, 0, 26200)));
        Assert.False(UpdateVerifier.IsUpdateAvailable(manifest, currentBuild: 1, currentVersion: "1.1.0", new Version(10, 0, 26200)));
        Assert.True(UpdateVerifier.IsForceRequired(manifest, currentBuild: 1, currentVersion: "1.0.0"));
        Assert.False(UpdateVerifier.IsForceRequired(manifest, currentBuild: 1, currentVersion: "1.0.5"));
    }

    [Fact]
    public void BuildInstallerArguments_HandlesInnoCustomDirSilentOverrideAndVelopack()
    {
        var innoManifest = new UpdateManifest { Version = "1.0.1", Build = 2, InstallerType = "inno" };
        var args1 = UpdateVerifier.BuildInstallerArguments(innoManifest, @"D:\Apps\YongboOA\", isInnoInstalled: true, isVelopackInstalled: false);
        Assert.Contains("/SILENT", args1);
        Assert.Contains("/CLOSEAPPLICATIONS", args1);
        Assert.Contains("/AUTOUPGRADE=1", args1);
        Assert.Contains("/DIR=\"D:\\Apps\\YongboOA\"", args1);

        var overrideManifest = new UpdateManifest
        {
            Version = "2.0.0",
            Build = 20,
            InstallerType = "inno",
            SilentArgs = "/VERYSILENT /DIR=\"{DIR}\" /MIGRATE=2"
        };
        var args2 = UpdateVerifier.BuildInstallerArguments(overrideManifest, @"C:\Tools\YongboOA", isInnoInstalled: true, isVelopackInstalled: false);
        Assert.Equal("/VERYSILENT /DIR=\"C:\\Tools\\YongboOA\" /MIGRATE=2", args2);

        var argsNoDir = UpdateVerifier.BuildInstallerArguments(overrideManifest, null, isInnoInstalled: true, isVelopackInstalled: false);
        Assert.Equal("/VERYSILENT /MIGRATE=2", argsNoDir);

        var vpkManifest = new UpdateManifest { Version = "1.0.1", Build = 2, InstallerType = "velopack" };
        var argsVpk = UpdateVerifier.BuildInstallerArguments(vpkManifest, @"C:\Users\me\AppData\Local\YongboOA", isInnoInstalled: false, isVelopackInstalled: true);
        Assert.Equal("--installto \"C:\\Users\\me\\AppData\\Local\\YongboOA\"", argsVpk);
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
