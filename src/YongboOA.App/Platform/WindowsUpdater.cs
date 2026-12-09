using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Velopack;
using Velopack.Sources;
using YongboOA.Core;
using YongboOA.Core.Models;
using YongboOA.Core.Update;

namespace YongboOA.App.Platform;

public enum UpdatePhaseKind
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Verifying,
    Installing,
    Failed
}

/// <summary>
/// 永箔工作台 Windows 热更新器（100% 对齐 CHH Verge 实战修复方案 + 强制热更新策略）：
/// 1. 使用内置独立 Ed25519 公钥校验 releases.win.json + releases.win.json.sig，防劫持与篡改；
/// 2. 所有属性更新严格封送回 UI DispatcherQueue + 进度节流，彻底杜绝 WinUI 3 跨线程 RPC_E_WRONG_THREAD 闪退；
/// 3. 安装版优先走 Velopack 独立渠道（win-x64 / win-arm64 → releases.win-x64.json，绝不与签名清单冲突）增量热更新；
/// 4. 便携/调试态或增量链路异常时自动无缝回退至已验签 Setup.exe 流式下载 + SHA-256 校验 + 原目录 --installto 覆盖重启；
/// 5. 支持 forceUpdate / minSupportedBuild 强制热更新：检出后立即自动弹出不可关闭遮罩，确保紧急修复 100% 推达到位。
/// </summary>
public sealed partial class WindowsUpdater : ObservableObject, IDisposable
{
    public static string VelopackChannel =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";

    private readonly AppSettings _settings;
    private readonly Action<Action>? _postUi;
    private readonly SynchronizationContext? _uiSyncContext;
    private readonly HttpClient _http;
    private CancellationTokenSource? _workCts;
    private CancellationTokenSource? _loopCts;
    private bool _disposed;

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v
            ? $"{v.Major}.{v.Minor}.{v.Build}"
            : "1.0.0";

    public static int CurrentBuild =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v && v.Revision > 0
            ? v.Revision
            : 1;

    [ObservableProperty] private UpdatePhaseKind _phase = UpdatePhaseKind.Idle;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private UpdateManifest? _manifest;
    [ObservableProperty] private DateTimeOffset? _lastChecked;
    [ObservableProperty] private bool _isSheetPresented;

    public bool HasUpdate => Manifest != null;
    public bool IsForceUpdate => Manifest != null && UpdateVerifier.IsForceRequired(Manifest, CurrentBuild);
    public bool CanDismissSheet => !IsForceUpdate && !IsBusy;
    public bool CanCancelDownload => !IsForceUpdate;
    public bool IsBusy => Phase is UpdatePhaseKind.Checking or UpdatePhaseKind.Downloading or UpdatePhaseKind.Verifying or UpdatePhaseKind.Installing;

    public event Action<UpdateManifest>? ForceUpdateDetected;

    public bool AutoCheck
    {
        get => _settings.AutoCheckUpdates;
        set
        {
            _settings.AutoCheckUpdates = value;
            RunOnUi(() => OnPropertyChanged());
        }
    }

    public WindowsUpdater(AppSettings settings, Action<Action>? postUi = null)
    {
        _settings = settings;
        _postUi = postUi;
        _uiSyncContext = SynchronizationContext.Current;
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"YongboOA/{CurrentVersion} (Windows; Build {CurrentBuild})");
        _http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
    }

    private void RunOnUi(Action action)
    {
        if (_disposed) return;
        if (_postUi != null)
        {
            _postUi(action);
            return;
        }
        if (_uiSyncContext != null && SynchronizationContext.Current != _uiSyncContext)
        {
            _uiSyncContext.Post(_ => action(), null);
            return;
        }
        action();
    }

    private void SetState(
        UpdatePhaseKind? phase = null,
        double? progress = null,
        string? status = null,
        bool clearStatus = false,
        string? error = null,
        bool clearError = false,
        UpdateManifest? manifest = null,
        bool updateManifest = false,
        DateTimeOffset? lastChecked = null,
        bool? presentSheet = null)
    {
        RunOnUi(() =>
        {
            if (lastChecked.HasValue) LastChecked = lastChecked.Value;
            if (updateManifest) Manifest = manifest;
            if (clearError) ErrorMessage = null;
            else if (error != null) ErrorMessage = error;
            if (clearStatus) StatusMessage = null;
            else if (status != null) StatusMessage = status;
            if (progress.HasValue) DownloadProgress = progress.Value;
            if (phase.HasValue) Phase = phase.Value;
            if (presentSheet.HasValue) IsSheetPresented = presentSheet.Value;
            if (updateManifest || phase.HasValue)
            {
                OnPropertyChanged(nameof(HasUpdate));
                OnPropertyChanged(nameof(IsForceUpdate));
                OnPropertyChanged(nameof(CanDismissSheet));
                OnPropertyChanged(nameof(CanCancelDownload));
            }
        });
    }

    public void Start()
    {
        if (_disposed || _loopCts != null || OtaConfig.ManifestUrl == null) return;
        _loopCts = new CancellationTokenSource();
        var ct = _loopCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(8), ct);
                while (!ct.IsCancellationRequested)
                {
                    if (!IsBusy)
                        await CheckAsync(userInitiated: false, ct);
                    // 每 15 分钟轮询一次轻量签名清单（<1 KB），确保管理员推送强制热更新时在线终端快速响应
                    await Task.Delay(TimeSpan.FromMinutes(15), ct);
                }
            }
            catch { }
        }, ct);
    }

    public void CheckFromUser()
    {
        RunOnUi(() => IsSheetPresented = true);
        if (IsBusy) return;
        if (Phase == UpdatePhaseKind.Available && Manifest != null) return;
        _workCts?.Cancel();
        _workCts = new CancellationTokenSource();
        _ = CheckAsync(userInitiated: true, _workCts.Token);
    }

    public void PresentAvailableUpdate()
    {
        if (Manifest != null)
            RunOnUi(() => IsSheetPresented = true);
        else
            CheckFromUser();
    }

    public void DismissSheet()
    {
        if (!CanDismissSheet) return;
        RunOnUi(() => IsSheetPresented = false);
    }

    public async Task CheckAsync(bool userInitiated, CancellationToken ct = default)
    {
        if (_disposed || IsBusy) return;
        if (userInitiated || Phase == UpdatePhaseKind.Idle)
            SetState(phase: UpdatePhaseKind.Checking, clearError: true, clearStatus: true);
        else
            SetState(clearError: true);

        try
        {
            var fresh = await FetchVerifiedManifestAsync(ct);
            var now = DateTimeOffset.Now;
            if (UpdateVerifier.IsUpdateAvailable(fresh, CurrentBuild))
            {
                var forced = UpdateVerifier.IsForceRequired(fresh, CurrentBuild);
                // 若用户关闭了自动检查，仅在命中强制更新时静默介入；普通更新保持静默不打扰
                if (!userInitiated && !AutoCheck && !forced)
                {
                    SetState(phase: Manifest == null ? UpdatePhaseKind.Idle : UpdatePhaseKind.Available, lastChecked: now);
                    return;
                }

                WriteLog($"CheckAsync: found v{fresh.Version} (build {fresh.Build}, force={forced}, minSupported={fresh.MinSupportedBuild}), current={CurrentVersion} (build {CurrentBuild})");
                SetState(
                    phase: UpdatePhaseKind.Available,
                    manifest: fresh,
                    updateManifest: true,
                    lastChecked: now,
                    clearError: true,
                    presentSheet: forced ? true : null);

                if (forced)
                    RunOnUi(() => ForceUpdateDetected?.Invoke(fresh));
            }
            else
            {
                WriteLog($"CheckAsync: up to date (remote build={fresh.Build}, current={CurrentBuild})");
                SetState(phase: UpdatePhaseKind.UpToDate, manifest: null, updateManifest: true, lastChecked: now, clearError: true);
            }
        }
        catch (Exception ex)
        {
            WriteLog($"CheckAsync failed: {ex.GetType().Name}: {ex.Message}");
            var now = DateTimeOffset.Now;
            if (userInitiated)
            {
                SetState(phase: UpdatePhaseKind.Failed, error: ex.Message, lastChecked: now);
            }
            else
            {
                SetState(phase: Manifest == null ? UpdatePhaseKind.Idle : UpdatePhaseKind.Available, lastChecked: now);
            }
        }
    }

    public void Install()
    {
        if (_disposed || Manifest == null || IsBusy) return;
        _workCts?.Cancel();
        _workCts = new CancellationTokenSource();
        var target = Manifest;
        var token = _workCts.Token;
        _ = Task.Run(() => PerformInstallAsync(target, token), token);
    }

    public void Cancel()
    {
        if (IsForceUpdate) return;
        _workCts?.Cancel();
        _workCts = null;
        SetState(phase: Manifest == null ? UpdatePhaseKind.Idle : UpdatePhaseKind.Available, clearStatus: true);
    }

    private async Task<UpdateManifest> FetchVerifiedManifestAsync(CancellationToken ct)
    {
        var manifestUrl = OtaConfig.ManifestUrl;
        var pubKey = OtaConfig.PublicKey;
        if (manifestUrl == null || pubKey == null)
            throw UpdateException.NotConfigured();

        var sigUrl = new Uri(manifestUrl.AbsoluteUri + ".sig");
        var bodyTask = DownloadBytesAsync(manifestUrl, ct);
        var sigTask = DownloadBytesAsync(sigUrl, ct);
        await Task.WhenAll(bodyTask, sigTask);

        var sigText = Encoding.UTF8.GetString(sigTask.Result);
        return UpdateVerifier.VerifyAndParseManifest(bodyTask.Result, sigText, pubKey);
    }

    private async Task<byte[]> DownloadBytesAsync(Uri url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            using var resp = await _http.SendAsync(req, ct);
            if ((int)resp.StatusCode != 200)
                throw UpdateException.Network($"更新服务器返回 HTTP {(int)resp.StatusCode}");
            return await resp.Content.ReadAsByteArrayAsync(ct);
        }
        catch (UpdateException) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw UpdateException.Network($"无法连接更新服务器：{ex.Message}");
        }
    }

    private async Task PerformInstallAsync(UpdateManifest manifest, CancellationToken ct)
    {
        try
        {
            var manifestUrl = OtaConfig.ManifestUrl ?? throw UpdateException.NotConfigured();
            var baseUrl = new Uri(manifestUrl, ".");

            WriteLog($"Install start: target=v{manifest.Version} (build {manifest.Build}, force={manifest.ForceUpdate}), file={manifest.File}, channel={VelopackChannel}");
            SetState(phase: UpdatePhaseKind.Downloading, progress: 0, status: "正在连接高速更新通道…", clearError: true);

            // 1. 优先尝试 Velopack 增量热更新（独立渠道 releases.win-x64.json，仅下载 delta 补丁包）
            if (await TryInstallWithVelopackAsync(baseUrl, manifest, ct))
                return;

            ct.ThrowIfCancellationRequested();

            // 2. 非安装态（便携/调试版）或增量通道不可用时，无缝回退到已验签 Setup.exe + SHA-256 校验 + --installto 原地升级
            await DownloadAndLaunchSetupAsync(baseUrl, manifest, ct);
        }
        catch (OperationCanceledException)
        {
            WriteLog("Install cancelled by user.");
            SetState(phase: UpdatePhaseKind.Available, clearStatus: true);
        }
        catch (Exception ex)
        {
            WriteLog($"Install failed: {ex}");
            SetState(phase: UpdatePhaseKind.Failed, error: ex.Message, clearStatus: true);
        }
    }

    private async Task<bool> TryInstallWithVelopackAsync(Uri baseUrl, UpdateManifest manifest, CancellationToken ct)
    {
        try
        {
            var mgr = new UpdateManager(
                new SimpleWebSource(baseUrl.AbsoluteUri),
                new UpdateOptions { ExplicitChannel = VelopackChannel });

            if (!mgr.IsInstalled)
            {
                WriteLog("Velopack reports IsInstalled=false; using verified Setup installer path.");
                return false;
            }

            SetState(status: "正在检查增量补丁包…");
            var info = await mgr.CheckForUpdatesAsync();
            ct.ThrowIfCancellationRequested();

            if (info == null)
            {
                WriteLog("Velopack CheckForUpdatesAsync returned null; falling back to verified Setup installer.");
                SetState(progress: 0, status: "正在切换为完整安装包下载…");
                return false;
            }

            WriteLog($"Velopack found target={info.TargetFullRelease.Version}, deltas={info.DeltasToTarget.Length}");
            var lastReportedPercent = -1;
            var lastReportTicks = 0L;
            var label = info.DeltasToTarget.Length > 0 ? "正在下载增量热更新包…" : "正在下载更新包…";
            SetState(progress: 0, status: label);

            await mgr.DownloadUpdatesAsync(info, progress =>
            {
                var clamped = Math.Clamp(progress, 0, 100);
                var now = Environment.TickCount64;
                if (clamped == lastReportedPercent && clamped < 100) return;
                if (clamped < 100 && now - lastReportTicks < 60 && clamped - lastReportedPercent < 2) return;
                lastReportedPercent = clamped;
                lastReportTicks = now;
                SetState(progress: clamped / 100.0);
            }, ct);

            ct.ThrowIfCancellationRequested();
            SetState(phase: UpdatePhaseKind.Verifying, progress: 1.0, status: "正在校验更新包完整性…");
            SetState(phase: UpdatePhaseKind.Installing, status: "正在应用热更新并重启永箔工作台…");
            WriteLog("Calling Velopack ApplyUpdatesAndRestart...");
            mgr.ApplyUpdatesAndRestart(info);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            WriteLog($"Velopack update path failed, falling back to Setup.exe: {ex.GetType().Name}: {ex.Message}");
            SetState(phase: UpdatePhaseKind.Downloading, progress: 0, status: "增量通道不可用，正在自动下载完整安装包…");
            return false;
        }
    }

    private async Task DownloadAndLaunchSetupAsync(Uri baseUrl, UpdateManifest manifest, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(manifest.File)
            || manifest.File.Contains('/')
            || manifest.File.Contains('\\')
            || manifest.File.StartsWith('.'))
        {
            throw UpdateException.BadPackage("更新清单中的安装包文件名不合法");
        }

        if (!manifest.File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw UpdateException.BadPackage("当前更新包不是可执行安装程序，请联系管理员");

        var fileUrl = new Uri(baseUrl, manifest.File);
        using var resp = await _http.GetAsync(fileUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        if ((int)resp.StatusCode != 200)
            throw UpdateException.Network($"安装包下载失败（HTTP {(int)resp.StatusCode}）");

        var total = resp.Content.Headers.ContentLength ?? manifest.Size;
        var tempPath = Path.Combine(Path.GetTempPath(), $"yongbooa-update-{manifest.Version}-{Guid.NewGuid():N}-{manifest.File}");

        try
        {
            long downloaded = 0;
            var lastReportedPercent = -1;
            var lastReportTicks = 0L;
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            await using (var netStream = await resp.Content.ReadAsStreamAsync(ct))
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                var buf = new byte[64 * 1024];
                int read;
                while ((read = await netStream.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, read), ct);
                    hasher.AppendData(buf, 0, read);
                    downloaded += read;

                    if (total > 0)
                    {
                        var ratio = Math.Min(1.0, (double)downloaded / total);
                        var pct = (int)(ratio * 100);
                        var now = Environment.TickCount64;
                        if (pct != lastReportedPercent && (now - lastReportTicks >= 80 || pct == 100))
                        {
                            lastReportedPercent = pct;
                            lastReportTicks = now;
                            SetState(progress: ratio, status: $"正在下载安装包… {downloaded / 1048576.0:F1} / {total / 1048576.0:F1} MB");
                        }
                    }
                }
            }

            ct.ThrowIfCancellationRequested();
            SetState(phase: UpdatePhaseKind.Verifying, progress: 1.0, status: "正在校验数字签名与 SHA-256…");

            if (manifest.Size > 0 && downloaded != manifest.Size)
                throw UpdateException.BadPackage($"安装包体积不符（实际 {downloaded} 字节，预期 {manifest.Size} 字节）");

            if (!string.IsNullOrEmpty(manifest.Sha256))
            {
                var actualHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actualHash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw UpdateException.BadPackage("安装包 SHA-256 校验未通过，已中止安装");
            }

            SetState(phase: UpdatePhaseKind.Installing, status: "校验通过，正在原地覆盖升级并重启…");

            // 若当前运行于 Velopack 安装目录（<installRoot>\current\YongboOA.exe），保留原安装目录原地覆盖升级
            var installRoot = TryDetectVelopackInstallRoot();
            var psi = new ProcessStartInfo(tempPath) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(installRoot))
            {
                psi.Arguments = $"--installto \"{installRoot}\"";
                WriteLog($"Launching verified Setup.exe with preserved install root: {installRoot}");
            }
            else
            {
                WriteLog("Launching verified Setup.exe (default install path).");
            }

            Process.Start(psi);
            await Task.Delay(600, ct);
            Environment.Exit(0);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    private static string? TryDetectVelopackInstallRoot()
    {
        try
        {
            var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parent = Directory.GetParent(baseDir)?.FullName;
            if (!string.IsNullOrEmpty(parent) && File.Exists(Path.Combine(parent, "Update.exe")))
                return parent;
        }
        catch { }
        return null;
    }

    private static void WriteLog(string message)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDirectory);
            var logFile = Path.Combine(AppPaths.LogsDirectory, "updater.log");
            var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {message}{Environment.NewLine}";
            File.AppendAllText(logFile, line);
        }
        catch { }
    }

    partial void OnPhaseChanged(UpdatePhaseKind value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanDismissSheet));
    }

    partial void OnManifestChanged(UpdateManifest? value)
    {
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(IsForceUpdate));
        OnPropertyChanged(nameof(CanDismissSheet));
        OnPropertyChanged(nameof(CanCancelDownload));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _loopCts?.Cancel(); } catch { }
        try { _workCts?.Cancel(); } catch { }
        _loopCts?.Dispose();
        _workCts?.Dispose();
        _http.Dispose();
    }
}
