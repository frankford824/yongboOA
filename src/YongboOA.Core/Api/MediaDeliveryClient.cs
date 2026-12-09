using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace YongboOA.Core.Api;

/// <summary>
/// 资产内网加速媒体分发客户端（精确对齐 vue/src/services/mediaDelivery.ts）：
/// - GET /v1/assets/media/capabilities -> GET https://media-cache.yongbo.cloud/edge/v1/ping
/// - POST /v1/assets/media/delivery -> 若命中内网通道先做 2 秒 HEAD 校验
/// - 409/410/403 严格报错（不静默降级），仅网络超时或 5xx 时降级 cloud
/// - 预览元数据内存缓存（60s TTL，最多 512 项）与并发去重
/// </summary>
public sealed class MediaDeliveryClient : IDisposable
{
    public const string ExpectedGatewayOrigin = "https://media-cache.yongbo.cloud";
    public const string ExpectedGatewayId = "company-nas";

    private readonly YongboHttpTransport _transport;
    private readonly HttpClient _probeClient;
    private readonly object _probeLock = new();
    private readonly ConcurrentDictionary<string, (MediaDeliveryInfoDto Info, DateTimeOffset ExpiresAt)> _previewCache = new();

    private bool _lanEnabled;
    private bool _probeAvailable;
    private DateTimeOffset _probeExpiresAt = DateTimeOffset.MinValue;
    private int _sessionGeneration;

    public bool LanEnabled
    {
        get => _lanEnabled;
        set
        {
            if (_lanEnabled == value) return;
            _lanEnabled = value;
            ResetProbe();
        }
    }

    public bool LastProbeAvailable => _probeAvailable;

    public MediaDeliveryClient(YongboHttpTransport transport, HttpMessageHandler? customProbeHandler = null)
    {
        _transport = transport;
        var handler = customProbeHandler ?? new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false
        };
        _probeClient = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public void ResetSession()
    {
        Interlocked.Increment(ref _sessionGeneration);
        ResetProbe();
        _previewCache.Clear();
    }

    public void ResetProbe()
    {
        lock (_probeLock)
        {
            _probeAvailable = false;
            _probeExpiresAt = DateTimeOffset.MinValue;
        }
    }

    public async Task<bool> ProbeLanMediaAsync(bool forceCheck = false, CancellationToken ct = default)
    {
        if (!forceCheck && !_lanEnabled) return false;
        lock (_probeLock)
        {
            if (!forceCheck && DateTimeOffset.UtcNow < _probeExpiresAt)
                return _probeAvailable;
        }

        var gen = _sessionGeneration;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(forceCheck ? 5 : 2));

        try
        {
            var capResp = await _transport.SendJsonAsync<ApiDataEnvelope<MediaCapabilitiesDto>>(
                HttpMethod.Get,
                "/v1/assets/media/capabilities",
                "/v1/assets/media/capabilities",
                cancellationToken: cts.Token,
                timeout: TimeSpan.FromSeconds(forceCheck ? 5 : 2)).ConfigureAwait(false);

            var cap = capResp.Data;
            var gatewayUrl = (cap?.GatewayUrl ?? "").TrimEnd('/');
            if (cap == null || !cap.LanAvailable ||
                !string.Equals(cap.GatewayId, ExpectedGatewayId, StringComparison.Ordinal) ||
                !string.Equals(gatewayUrl, ExpectedGatewayOrigin, StringComparison.OrdinalIgnoreCase))
            {
                SetProbeState(gen, available: false, ttlSeconds: 30);
                return false;
            }

            using var pingReq = new HttpRequestMessage(HttpMethod.Get, $"{ExpectedGatewayOrigin}/edge/v1/ping");
            using var pingResp = await _probeClient.SendAsync(pingReq, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (!pingResp.IsSuccessStatusCode)
            {
                SetProbeState(gen, available: false, ttlSeconds: 30);
                return false;
            }

            var json = await pingResp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var gwId = root.TryGetProperty("gateway_id", out var g) ? g.GetString() : null;
            var status = root.TryGetProperty("status", out var s) ? s.GetString() : null;
            var ready = string.Equals(gwId, ExpectedGatewayId, StringComparison.Ordinal)
                     && string.Equals(status, "ready", StringComparison.Ordinal);

            SetProbeState(gen, available: ready, ttlSeconds: ready ? 300 : 30);
            return ready;
        }
        catch
        {
            SetProbeState(gen, available: false, ttlSeconds: 30);
            return false;
        }
    }

    private void SetProbeState(int gen, bool available, int ttlSeconds)
    {
        if (gen != _sessionGeneration) return;
        lock (_probeLock)
        {
            _probeAvailable = available;
            _probeExpiresAt = DateTimeOffset.UtcNow.AddSeconds(ttlSeconds);
        }
    }

    public async Task<MediaDeliveryInfoDto> ResolveMediaAccessAsync(MediaAccessRequestDto request, CancellationToken ct = default)
    {
        var useLan = !string.Equals(request.Delivery, "cloud", StringComparison.OrdinalIgnoreCase)
                  && await ProbeLanMediaAsync(forceCheck: false, ct).ConfigureAwait(false);

        var chosen = new MediaAccessRequestDto
        {
            ResourceKind = request.ResourceKind,
            ResourceId = request.ResourceId,
            ItemId = request.ItemId,
            Purpose = request.Purpose,
            Rendition = request.Rendition,
            Delivery = useLan ? "lan" : "cloud",
            ExpectedSourceVersion = request.ExpectedSourceVersion
        };

        var info = await RequestDeliveryAsync(chosen, ct).ConfigureAwait(false);
        if (!useLan || string.IsNullOrWhiteSpace(info.LanDelivery?.Url) || !string.Equals(info.State, "ready", StringComparison.OrdinalIgnoreCase))
            return info;

        if (!Uri.TryCreate(info.LanDelivery.Url, UriKind.Absolute, out var localUri) ||
            !string.Equals(localUri.GetLeftPart(UriPartial.Authority), ExpectedGatewayOrigin, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(info.LanDelivery.GatewayId, ExpectedGatewayId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("公司内网文件服务地址校验失败。");
        }

        var fallbackToCloud = false;
        using var headCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        headCts.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var headReq = new HttpRequestMessage(HttpMethod.Head, localUri);
            using var headResp = await _probeClient.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, headCts.Token).ConfigureAwait(false);
            if (headResp.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Gone)
                throw new InvalidOperationException("文件版本已变化或已不可用，请刷新后重试。");
            if (headResp.StatusCode == HttpStatusCode.Forbidden)
                throw new UnauthorizedAccessException("没有权限访问该内网文件。");
            fallbackToCloud = !headResp.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }
        catch
        {
            fallbackToCloud = true;
        }

        if (fallbackToCloud)
        {
            SetProbeState(_sessionGeneration, available: false, ttlSeconds: 30);
            chosen.Delivery = "cloud";
            chosen.ExpectedSourceVersion = info.SourceVersion ?? request.ExpectedSourceVersion;
            info = await RequestDeliveryAsync(chosen, ct).ConfigureAwait(false);
        }

        return info;
    }

    public async Task<MediaDeliveryInfoDto> ResolveMediaPreviewAsync(
        string resourceKind,
        string resourceId,
        string rendition = "preview",
        long? itemId = null,
        CancellationToken ct = default)
    {
        var gen = _sessionGeneration;
        var key = $"{gen}|{resourceKind}|{resourceId}|{itemId ?? 0}|{rendition}|{_lanEnabled}";
        if (_previewCache.TryGetValue(key, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
            return cached.Info;

        var info = await ResolveMediaAccessAsync(new MediaAccessRequestDto
        {
            ResourceKind = resourceKind,
            ResourceId = resourceId,
            ItemId = itemId,
            Purpose = "preview",
            Rendition = rendition
        }, ct).ConfigureAwait(false);

        if (gen == _sessionGeneration &&
            string.Equals(info.State, "ready", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(info.DownloadUrl))
        {
            var ttlExpiry = DateTimeOffset.UtcNow.AddSeconds(60);
            if (!string.IsNullOrWhiteSpace(info.ExpiresAt) && DateTimeOffset.TryParse(info.ExpiresAt, out var signedExp))
            {
                var safeSigned = signedExp.AddSeconds(-30);
                if (safeSigned < ttlExpiry) ttlExpiry = safeSigned;
            }
            if (_previewCache.Count >= 512)
                _previewCache.Clear();
            _previewCache[key] = (info, ttlExpiry);
        }

        return info;
    }

    private async Task<MediaDeliveryInfoDto> RequestDeliveryAsync(MediaAccessRequestDto request, CancellationToken ct)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<MediaDeliveryInfoDto>>(
            HttpMethod.Post,
            "/v1/assets/media/delivery",
            "/v1/assets/media/delivery",
            request,
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(25)).ConfigureAwait(false);
        return resp.Data ?? throw new InvalidOperationException("媒体分发响应为空。");
    }

    public void Dispose() => _probeClient.Dispose();
}
