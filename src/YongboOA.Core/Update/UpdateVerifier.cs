using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace YongboOA.Core.Update;

/// <summary>
/// Ed25519 签名热更新清单（受数字签名全字段保护，防止中间人篡改或伪造强制更新）。
/// 同时兼容 Inno Setup 原地静默升级与 Velopack 增量热更新双轨。
/// </summary>
public sealed record UpdateManifest
{
    [JsonPropertyName("version")] public string Version { get; init; } = "";
    [JsonPropertyName("build")] public int Build { get; init; }
    [JsonPropertyName("minimumSystem")] public string? MinimumSystem { get; init; }
    [JsonPropertyName("file")] public string File { get; init; } = "";
    [JsonPropertyName("size")] public long Size { get; init; }
    [JsonPropertyName("sha256")] public string Sha256 { get; init; } = "";
    [JsonPropertyName("notes")] public List<string> Notes { get; init; } = [];
    [JsonPropertyName("publishedAt")] public string? PublishedAt { get; init; }

    /// <summary>安装器类型："inno"（Inno Setup 精装向导，支持自定义目录原地静默升级）或 "velopack"（Velopack 增量/安装器）。</summary>
    [JsonPropertyName("installerType")] public string? InstallerType { get; init; }

    /// <summary>可选服务端下发的静默安装参数模板（支持 {DIR} 占位符替换为当前安装目录），为未来大改版保留终极兼容扩展口。</summary>
    [JsonPropertyName("silentArgs")] public string? SilentArgs { get; init; }

    /// <summary>为 true 时对所有旧版本客户端弹出不可关闭的强制热更新遮罩。</summary>
    [JsonPropertyName("forceUpdate")] public bool ForceUpdate { get; init; }

    /// <summary>最低允许继续运行的 build 号；当前客户端 build 小于该值时自动触发强制热更新。</summary>
    [JsonPropertyName("minSupportedBuild")] public int? MinSupportedBuild { get; init; }

    /// <summary>可选最低允许继续运行的语义版本号（如 "1.0.5"）；当前版本低于该值时自动触发强制热更新。</summary>
    [JsonPropertyName("minSupportedVersion")] public string? MinSupportedVersion { get; init; }

    /// <summary>强制热更新原因说明，展示在不可关闭的更新弹窗顶部。</summary>
    [JsonPropertyName("forceReason")] public string? ForceReason { get; init; }
}

public enum UpdateErrorKind { NotConfigured, BadSignature, BadPackage, Network }

public sealed class UpdateException : Exception
{
    public UpdateErrorKind Kind { get; }

    public UpdateException(UpdateErrorKind kind, string message) : base(message) => Kind = kind;

    public static UpdateException NotConfigured() => new(UpdateErrorKind.NotConfigured, "当前版本未配置更新服务器");
    public static UpdateException BadSignature() => new(UpdateErrorKind.BadSignature, "更新信息安全校验未通过，请稍后重试或联系管理员");
    public static UpdateException BadPackage(string reason) => new(UpdateErrorKind.BadPackage, $"更新包校验未通过：{reason}");
    public static UpdateException Network(string reason) => new(UpdateErrorKind.Network, reason);
}

/// <summary>混淆后的永箔工作台 Windows OTA 清单地址与专属 Ed25519 公钥（独立密钥对，不存明文）。</summary>
public static class OtaConfig
{
    // 托管于阿里云 OSS 独立前缀 /yongbooa/win/releases.win.json + 永箔工作台专属 Ed25519 密钥对
    private static readonly byte[] UrlData = [0x32, 0x84, 0xC3, 0x72, 0xD9, 0xDD, 0xA0, 0x6E, 0x7A, 0xF6, 0x43, 0xBA, 0xE6, 0x61, 0x05, 0x32, 0x36, 0x49, 0x53, 0xEB, 0x48, 0x16, 0xCE, 0xA7, 0x6E, 0xDE, 0x9C, 0x5A, 0xBB, 0x68, 0x1B, 0x6D, 0x23, 0x1C, 0xD3, 0x01, 0x6A, 0xBD, 0xA8, 0x4E, 0x72, 0xA3, 0x83, 0x4F, 0xE1, 0x6D, 0x11, 0xC2, 0xA7, 0xB6, 0x19, 0x1C, 0xAC, 0x30, 0x15, 0xC3, 0xE0, 0xE9, 0xA5, 0x12, 0x2C, 0xE9, 0x43, 0x34, 0x4A, 0xF5, 0xE4, 0x09, 0xCB, 0x78, 0x63, 0xD6, 0xD2, 0xB9];
    private static readonly byte[] UrlKey = [0x73, 0x82, 0x0C, 0x06, 0xE7, 0x71, 0x50, 0x69, 0x68, 0x24, 0x28, 0x80, 0x16, 0xCD, 0x0C, 0x2D, 0xFC, 0x38, 0x35, 0x1C, 0xFB, 0x1D, 0xC9, 0x7E, 0x01, 0xF3, 0x75, 0xEE, 0xF1];
    private static readonly byte[] KeyData = [0xB2, 0x22, 0x62, 0x47, 0x8E, 0x2C, 0x8B, 0x68, 0xB0, 0x9F, 0x11, 0x56, 0xEE, 0x7B, 0xB7, 0x5A, 0xFB, 0x01, 0xD5, 0xFB, 0x79, 0xB9, 0x0F, 0x18, 0x68, 0x6B, 0xBC, 0xF5, 0x04, 0xDF, 0xC9, 0xF2, 0x17, 0x78, 0x16, 0x42, 0x0F, 0x7D, 0xC6, 0x4A, 0xAE, 0xC2, 0xAE, 0xAE];
    private static readonly byte[] KeyKey = [0xFF, 0x3A, 0x9D, 0x0F, 0x8F, 0x8A, 0x22, 0x04, 0x92, 0x71, 0x40, 0x58, 0x42, 0xCC, 0xFF, 0x42, 0x6D, 0x51, 0xEC, 0x58, 0xEF, 0xED, 0x13, 0x93, 0x58, 0x4C, 0x46, 0x02, 0x54];

    public static Uri? ManifestUrl
    {
        get
        {
            var s = Reveal(UrlData, UrlKey);
            return !string.IsNullOrEmpty(s) && Uri.TryCreate(s, UriKind.Absolute, out var u) ? u : null;
        }
    }

    public static byte[]? PublicKey
    {
        get
        {
            var s = Reveal(KeyData, KeyKey);
            if (string.IsNullOrEmpty(s)) return null;
            try { return Convert.FromBase64String(s); } catch { return null; }
        }
    }

    public static string Reveal(byte[] data, byte[] key)
    {
        if (data.Length == 0 || key.Length == 0) return "";
        var bytes = new byte[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            bytes[i] = (byte)(data[i] ^ key[i % key.Length] ^ unchecked((byte)(i * 73 + 41)));
        }
        return Encoding.UTF8.GetString(bytes);
    }

    public static (byte[] Data, byte[] Key) Obfuscate(string text, byte[]? fixedKey = null)
    {
        var raw = Encoding.UTF8.GetBytes(text);
        var key = fixedKey ?? RandomNumberGenerator.GetBytes(29);
        for (int i = 0; i < key.Length; i++) if (key[i] == 0) key[i] = 1;
        var data = new byte[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            data[i] = (byte)(raw[i] ^ key[i % key.Length] ^ unchecked((byte)(i * 73 + 41)));
        }
        return (data, key);
    }
}

/// <summary>使用 BouncyCastle.Cryptography 验证 Ed25519 更新清单签名、完整性、版本对比与安装参数构造。</summary>
public static class UpdateVerifier
{
    public static (byte[] PrivateKey, byte[] PublicKey) GenerateKeyPair()
    {
        var priv = new Ed25519PrivateKeyParameters(new Org.BouncyCastle.Security.SecureRandom());
        var pub = priv.GeneratePublicKey();
        return (priv.GetEncoded(), pub.GetEncoded());
    }

    public static byte[] Sign(byte[] privateKeyRaw, byte[] message)
    {
        var priv = new Ed25519PrivateKeyParameters(privateKeyRaw, 0);
        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    public static bool VerifyEd25519(byte[] publicKeyRaw, byte[] message, byte[] signature)
    {
        if (publicKeyRaw.Length != 32 || signature.Length != 64) return false;
        try
        {
            var pub = new Ed25519PublicKeyParameters(publicKeyRaw, 0);
            var verifier = new Ed25519Signer();
            verifier.Init(false, pub);
            verifier.BlockUpdate(message, 0, message.Length);
            return verifier.VerifySignature(signature);
        }
        catch
        {
            return false;
        }
    }

    public static UpdateManifest VerifyAndParseManifest(byte[] manifestBytes, string signatureBase64, byte[] publicKeyRaw)
    {
        byte[] sig;
        try
        {
            sig = Convert.FromBase64String(signatureBase64.Trim());
        }
        catch
        {
            throw UpdateException.BadSignature();
        }

        if (!VerifyEd25519(publicKeyRaw, manifestBytes, sig))
            throw UpdateException.BadSignature();

        try
        {
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(manifestBytes);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
                throw UpdateException.BadPackage("更新清单格式不正确");
            return manifest;
        }
        catch (UpdateException) { throw; }
        catch
        {
            throw UpdateException.BadPackage("更新清单格式不正确");
        }
    }

    public static bool SystemSatisfies(string? minimumSystem, Version? currentOs = null)
    {
        if (string.IsNullOrWhiteSpace(minimumSystem)) return true;
        var parts = minimumSystem.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => int.TryParse(p, out var n) ? n : 0)
            .ToArray();
        if (parts.Length == 0) return true;
        var req = new Version(
            parts[0],
            parts.Length > 1 ? parts[1] : 0,
            parts.Length > 2 ? parts[2] : 0);
        var os = currentOs ?? Environment.OSVersion.Version;
        var normalized = new Version(os.Major, os.Minor, Math.Max(0, os.Build));
        return normalized >= req;
    }

    public static int CompareSemVer(string? left, string? right)
    {
        static int[] Parse(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return [0, 0, 0];
            var core = raw.Trim().TrimStart('v', 'V').Split('-', '+')[0];
            var segs = core.Split('.', StringSplitOptions.RemoveEmptyEntries);
            return
            [
                segs.Length > 0 && int.TryParse(segs[0], out var a) ? a : 0,
                segs.Length > 1 && int.TryParse(segs[1], out var b) ? b : 0,
                segs.Length > 2 && int.TryParse(segs[2], out var c) ? c : 0
            ];
        }

        var l = Parse(left);
        var r = Parse(right);
        for (int i = 0; i < 3; i++)
        {
            if (l[i] != r[i]) return l[i].CompareTo(r[i]);
        }
        return 0;
    }

    public static bool IsUpdateAvailable(UpdateManifest manifest, int currentBuild, Version? currentOs = null)
        => IsUpdateAvailable(manifest, currentBuild, currentVersion: null, currentOs);

    public static bool IsUpdateAvailable(UpdateManifest manifest, int currentBuild, string? currentVersion, Version? currentOs = null)
    {
        if (!SystemSatisfies(manifest.MinimumSystem, currentOs))
            return false;
        if (manifest.Build > currentBuild)
            return true;
        if (manifest.Build == currentBuild && !string.IsNullOrWhiteSpace(currentVersion))
            return CompareSemVer(manifest.Version, currentVersion) > 0;
        return false;
    }

    /// <summary>判定当前客户端是否必须强制执行本次热更新。</summary>
    public static bool IsForceRequired(UpdateManifest manifest, int currentBuild, string? currentVersion = null)
    {
        if (!IsUpdateAvailable(manifest, currentBuild, currentVersion, new Version(99, 0, 0)))
            return false;
        if (manifest.ForceUpdate)
            return true;
        if (manifest.MinSupportedBuild is > 0 && currentBuild < manifest.MinSupportedBuild.Value)
            return true;
        if (!string.IsNullOrWhiteSpace(manifest.MinSupportedVersion)
            && !string.IsNullOrWhiteSpace(currentVersion)
            && CompareSemVer(currentVersion, manifest.MinSupportedVersion) < 0)
            return true;
        return false;
    }

    public static bool IsInnoManifest(UpdateManifest manifest)
        => string.Equals(manifest.InstallerType?.Trim(), "inno", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 根据签名清单与本机安装形态，安全构造 Setup.exe 原地静默升级参数。
    /// 优先级：1) 清单签名下发的 silentArgs（支持 {DIR} 替换，为未来大改版留扩展口）；
    ///        2) Inno Setup 精装安装器静默原地覆盖（自动关闭旧进程 + 保留自定义安装目录 + 升级后自动启动）；
    ///        3) Velopack 安装器 --installto 原地升级。
    /// </summary>
    public static string BuildInstallerArguments(
        UpdateManifest manifest,
        string? detectedInstallDir,
        bool isInnoInstalled,
        bool isVelopackInstalled)
    {
        var cleanDir = string.IsNullOrWhiteSpace(detectedInstallDir)
            ? null
            : detectedInstallDir.Trim().TrimEnd('\\', '/');

        if (!string.IsNullOrWhiteSpace(manifest.SilentArgs))
        {
            var template = manifest.SilentArgs!.Trim();
            if (template.Contains("{DIR}", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(cleanDir))
                    return template.Replace("{DIR}", cleanDir, StringComparison.OrdinalIgnoreCase);
                // 未检测到旧目录时移除 /DIR="{DIR}" 等带占位符分段，让安装器回退默认目录
                return string.Join(' ', template.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(tok => !tok.Contains("{DIR}", StringComparison.OrdinalIgnoreCase)));
            }
            return template;
        }

        if (IsInnoManifest(manifest) || isInnoInstalled)
        {
            var args = new List<string>
            {
                "/CURRENTUSER",
                "/SP-",
                "/SILENT",
                "/SUPPRESSMSGBOXES",
                "/NORESTART",
                "/CLOSEAPPLICATIONS",
                "/FORCECLOSEAPPLICATIONS",
                "/AUTOUPGRADE=1"
            };
            if (!string.IsNullOrEmpty(cleanDir))
                args.Add($"/DIR=\"{cleanDir}\"");
            return string.Join(' ', args);
        }

        if (isVelopackInstalled && !string.IsNullOrEmpty(cleanDir))
            return $"--installto \"{cleanDir}\"";

        return "";
    }

    public static string ComputeSha256Hex(byte[] data) =>
        Convert.ToHexStringLower(SHA256.HashData(data));
}
