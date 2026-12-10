using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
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
/// 永箔工作台 Windows 热更新器（双轨全场景加固版）：
/// 1. 内置独立 Ed25519 公钥校验 releases.win.json + releases.win.json.sig，所有版本/强更/静默安装参数均受签名保护；
/// 2. 所有状态属性严格封送回 UI DispatcherQueue + 下载进度/网速节流，杜绝 WinUI 3 跨线程异常；
/// 3. 双轨热更新路由：
///    - Inno Setup 精装安装态（1.0.0+ 标准安装器）或清单指定 installerType=inno：流式下载已验签 Setup.exe + 完整大小与 SHA-256 校验 + 注册表目录自动定位 + 原地静默升级自动重启（未来无论大改版怎么变目录/换框架都 100% 平滑升级）；
///    - Velopack 安装态：优先走 releases.win-x64.json 增量热更新，异常自动无缝回退已验签 Setup.exe；
/// 4. 权限自适应：装在自定义普通目录零 UAC 静默升级；装在 Program Files 等系统目录自动请求 UAC，取消时给出友好重试提示；
/// 5. 支持 forceUpdate / minSupportedBuild / minSupportedVersion 强制热更新：即使收在托盘或关闭自动检查也会主动拉起不可关闭遮罩。
/// </summary>
public sealed partial class WindowsUpdater : ObservableObject, IDisposable
{
    public static string VelopackChannel =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";

    private const string RegistryInstallSubKey = @"Software\YongboTech\YongboOA";
    private const string TempUpdateDirName = "YongboOA-Update";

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
    public bool IsForceUpdate => Manifest != null && UpdateVerifier.IsForceRequired(Manifest, CurrentBuild, CurrentVersion);
    public bool CanDismissSheet => !IsForceUpdate && !IsBusy;
    public bool CanCancelDownload => !IsForceUpdate;
    public bool IsBusy => Phase is UpdatePhaseKind.Checking or UpdatePhaseKind.Downloading or UpdatePhaseKind.Verifying or UpdatePhaseKind.Installing;

    public event Action<UpdateManifest>? ForceUpdateDetected;

    /// <summary>在拉起安装器并退出旧进程前触发，用于提前销毁托盘图标与释放单实例互斥锁。</summary>
    public event Action? PreparingForRestart;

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
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(20) };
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
        _ = Task.Run(CleanupStaleUpdateFiles);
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
        // 即便之前已缓存 Available，手动检查仍应强制重拉线上最新签名清单，防止遗漏刚刚推送的强制更新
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
            if (UpdateVerifier.IsUpdateAvailable(fresh, CurrentBuild, CurrentVersion))
            {
                var forced = UpdateVerifier.IsForceRequired(fresh, CurrentBuild, CurrentVersion);
                // 若用户关闭了自动检查，仅在命中强制更新时静默介入；普通更新保持静默不打扰
                if (!userInitiated && !AutoCheck && !forced)
                {
                    SetState(phase: Manifest == null ? UpdatePhaseKind.Idle : UpdatePhaseKind.Available, lastChecked: now);
                    return;
                }

                WriteLog($"CheckAsync: found v{fresh.Version} (build {fresh.Build}, type={fresh.InstallerType ?? "auto"}, force={forced}, minSupportedBuild={fresh.MinSupportedBuild}), current={CurrentVersion} (build {CurrentBuild})");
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
                WriteLog($"CheckAsync: up to date (remote v{fresh.Version} build={fresh.Build}, current v{CurrentVersion} build={CurrentBuild})");
                SetState(phase: UpdatePhaseKind.UpToDate, manifest: null, updateManifest: true, lastChecked: now, clearError: true);
            }
        }
        catch (OperationCanceledException)
        {
            if (userInitiated)
                SetState(phase: Manifest == null ? UpdatePhaseKind.Idle : UpdatePhaseKind.Available, clearStatus: true);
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
        var bodyTask = DownloadBytesWithRetryAsync(manifestUrl, ct);
        var sigTask = DownloadBytesWithRetryAsync(sigUrl, ct);
        await Task.WhenAll(bodyTask, sigTask);

        var sigText = Encoding.UTF8.GetString(sigTask.Result);
        return UpdateVerifier.VerifyAndParseManifest(bodyTask.Result, sigText, pubKey);
    }

    private async Task<byte[]> DownloadBytesWithRetryAsync(Uri url, CancellationToken ct)
    {
        Exception? lastError = null;
        for (int attempt = 1; attempt <= 3; attempt++)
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
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                lastError = ex is UpdateException ? ex : UpdateException.Network($"无法连接更新服务器：{ex.Message}");
                if (attempt < 3)
                    await Task.Delay(TimeSpan.FromMilliseconds(450 * attempt), ct);
            }
        }
        throw lastError ?? UpdateException.Network("无法连接更新服务器");
    }

    private async Task PerformInstallAsync(UpdateManifest manifest, CancellationToken ct)
    {
        try
        {
            var manifestUrl = OtaConfig.ManifestUrl ?? throw UpdateException.NotConfigured();
            var baseUrl = new Uri(manifestUrl, ".");

            var isInno = DetectInnoInstallation(out var innoInstallDir);
            var velopackRoot = TryDetectVelopackInstallRoot();
            var preferInnoSetup = UpdateVerifier.IsInnoManifest(manifest) || isInno;

            WriteLog($"Install start: target=v{manifest.Version} (build {manifest.Build}, type={manifest.InstallerType ?? "auto"}, force={manifest.ForceUpdate}), file={manifest.File}, isInno={isInno}, innoDir={innoInstallDir ?? "<none>"}, vpkRoot={velopackRoot ?? "<none>"}");
            SetState(phase: UpdatePhaseKind.Downloading, progress: 0, status: "正在准备更新…", clearError: true);

            // 1. 若当前为老版 Velopack 安装且新清单未要求切换 Inno Setup，优先走 Velopack 增量差量热更新
            if (!preferInnoSetup && !string.IsNullOrEmpty(velopackRoot))
            {
                if (await TryInstallWithVelopackAsync(baseUrl, manifest, ct))
                    return;
                ct.ThrowIfCancellationRequested();
            }

            // 2. 标准 Inno Setup 精装安装器静默原地升级（或 Velopack 异常回退 / 便携态升级）
            await DownloadAndLaunchSetupAsync(baseUrl, manifest, isInno, innoInstallDir, velopackRoot, ct);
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

            SetState(status: "正在获取增量更新信息…");
            var info = await mgr.CheckForUpdatesAsync();
            ct.ThrowIfCancellationRequested();

            if (info == null)
            {
                WriteLog("Velopack CheckForUpdatesAsync returned null; falling back to verified Setup installer.");
                SetState(progress: 0, status: "正在下载更新…");
                return false;
            }

            WriteLog($"Velopack found target={info.TargetFullRelease.Version}, deltas={info.DeltasToTarget.Length}");
            var lastReportedPercent = -1;
            var lastReportTicks = 0L;
            SetState(progress: 0, status: "正在下载增量更新…");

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
            SetState(phase: UpdatePhaseKind.Verifying, progress: 1.0, status: "正在校验更新文件…");
            SetState(phase: UpdatePhaseKind.Installing, status: "正在安装并重启永箔工作台…");
            WriteLog("Calling Velopack ApplyUpdatesAndRestart...");
            SafeNotifyPrepareForRestart();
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
            SetState(phase: UpdatePhaseKind.Downloading, progress: 0, status: "正在下载完整安装包…");
            return false;
        }
    }

    private async Task DownloadAndLaunchSetupAsync(
        Uri baseUrl,
        UpdateManifest manifest,
        bool isInno,
        string? innoInstallDir,
        string? velopackRoot,
        CancellationToken ct)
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
        var updateTempDir = Path.Combine(Path.GetTempPath(), TempUpdateDirName);
        Directory.CreateDirectory(updateTempDir);
        var tempPath = Path.Combine(updateTempDir, $"yongbooa-{manifest.Version}-b{manifest.Build}-{Guid.NewGuid():N}-{manifest.File}");

        try
        {
            long downloaded = 0;
            var lastReportedPercent = -1;
            var lastReportTicks = Environment.TickCount64;
            var startTicks = lastReportTicks;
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
                        if ((pct != lastReportedPercent && now - lastReportTicks >= 100) || pct == 100)
                        {
                            lastReportedPercent = pct;
                            lastReportTicks = now;
                            var elapsedSec = Math.Max(0.2, (now - startTicks) / 1000.0);
                            var speedMb = downloaded / 1048576.0 / elapsedSec;
                            SetState(
                                progress: ratio,
                                status: $"正在下载安装包… {downloaded / 1048576.0:F1} / {total / 1048576.0:F1} MB（{speedMb:F1} MB/s）");
                        }
                    }
                }
            }

            ct.ThrowIfCancellationRequested();
            SetState(phase: UpdatePhaseKind.Verifying, progress: 1.0, status: "正在校验安装包完整性和安全签名…");

            if (manifest.Size > 0 && downloaded != manifest.Size)
                throw UpdateException.BadPackage("更新文件大小不完整，请重试");

            if (!string.IsNullOrEmpty(manifest.Sha256))
            {
                var actualHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actualHash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw UpdateException.BadPackage("更新文件 SHA-256 校验未通过，已停止安装");
            }

            SetState(phase: UpdatePhaseKind.Installing, status: "正在启动安装程序并准备重启…");

            var detectedDir = innoInstallDir ?? velopackRoot;
            var installerArgs = UpdateVerifier.BuildInstallerArguments(
                manifest,
                detectedDir,
                isInnoInstalled: isInno,
                isVelopackInstalled: !string.IsNullOrEmpty(velopackRoot));

            var needsElevation = !string.IsNullOrEmpty(detectedDir) && !CanWriteDirectory(detectedDir);
            if (needsElevation && installerArgs.Contains("/CURRENTUSER", StringComparison.OrdinalIgnoreCase))
                installerArgs = installerArgs.Replace("/CURRENTUSER", "/ALLUSERS", StringComparison.OrdinalIgnoreCase);

            var psi = new ProcessStartInfo(tempPath)
            {
                Arguments = installerArgs,
                UseShellExecute = true,
                Verb = needsElevation ? "runas" : ""
            };

            WriteLog($"Launching verified Setup.exe: args=[{installerArgs}], elevate={needsElevation}, dir={detectedDir ?? "<default>"}");

            // 启动安装器前先通知宿主释放托盘与单实例互斥锁，避免安装器覆盖文件时被占用
            SafeNotifyPrepareForRestart();

            try
            {
                Process.Start(psi);
            }
            catch (Win32Exception wex) when (wex.NativeErrorCode == 1223)
            {
                throw new InvalidOperationException("已取消管理员权限授权，无法写入安装目录。请点击「重试更新」并允许安装程序运行。");
            }

            await Task.Delay(500, ct);
            Environment.Exit(0);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    private void SafeNotifyPrepareForRestart()
    {
        try { Program.ReleaseSingleInstanceMutex(); } catch { }
        try { PreparingForRestart?.Invoke(); } catch { }
    }

    private static bool DetectInnoInstallation(out string? installDir)
    {
        installDir = null;
        try
        {
            var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (File.Exists(Path.Combine(baseDir, "unins000.exe")))
            {
                installDir = baseDir;
                return true;
            }

            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var key = root.OpenSubKey(RegistryInstallSubKey);
                var regDir = key?.GetValue("InstallDir") as string;
                var installerType = key?.GetValue("InstallerType") as string;
                if (!string.IsNullOrWhiteSpace(regDir)
                    && string.Equals(installerType, "inno", StringComparison.OrdinalIgnoreCase)
                    && Directory.Exists(regDir))
                {
                    installDir = regDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    return true;
                }
            }
        }
        catch { }
        return false;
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

    private static bool CanWriteDirectory(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return true;
            var probe = Path.Combine(dir, $".yongbo-write-probe-{Guid.NewGuid():N}");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CleanupStaleUpdateFiles()
    {
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), TempUpdateDirName);
            if (!Directory.Exists(dir)) return;
            var cutoff = DateTime.UtcNow.AddHours(-1);
            foreach (var file in Directory.GetFiles(dir))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
                catch { }
            }
        }
        catch { }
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
