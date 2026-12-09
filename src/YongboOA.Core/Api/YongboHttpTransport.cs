using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

/// <summary>
/// 业务 API 统一 HTTP 传输层：
/// - 统一 OA 模式：同一 CookieContainer + Origin + X-OA-Error-Format: v2
/// - 主站 Bearer 模式：Authorization: Bearer &lt;token&gt;（不发送 OA Cookie）
/// - 严格校验 application/json 媒体类型，防止静态站点 HTML 200 误解析
/// - 支持会话切换/登出时统一取消所有在途业务请求，绝不记录密码或敏感凭证
/// </summary>
public sealed class YongboHttpTransport : IDisposable
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly Func<HttpMessageHandler>? _customHandlerFactory;
    private readonly Action<string>? _traceLogger;
    private readonly object _sync = new();

    private SocketsHttpHandler? _defaultHandler;
    private HttpClient _client;
    private CancellationTokenSource _sessionCts = new();

    public Uri BaseAddress { get; private set; }
    public ApiAuthMode AuthMode { get; private set; }
    public CookieContainer CookieContainer { get; private set; }
    public string? BearerToken { get; private set; }
    public bool IsAuthenticated => AuthMode switch
    {
        ApiAuthMode.UnifiedOaCookie => CookieContainer.GetCookies(BaseAddress).Count > 0 || _oaSessionEstablished,
        ApiAuthMode.MainBearer => !string.IsNullOrWhiteSpace(BearerToken),
        _ => false
    };

    private bool _oaSessionEstablished;

    public event Action<YongboApiException>? UnauthorizedObserved;

    public YongboHttpTransport(
        string baseUrl = "https://oa.yongbo.cloud",
        ApiAuthMode authMode = ApiAuthMode.UnifiedOaCookie,
        Func<HttpMessageHandler>? customHandlerFactory = null,
        Action<string>? traceLogger = null)
    {
        _customHandlerFactory = customHandlerFactory;
        _traceLogger = traceLogger;
        BaseAddress = NormalizeBaseUri(baseUrl);
        AuthMode = authMode;
        CookieContainer = new CookieContainer();
        _client = BuildClient(BaseAddress, authMode, CookieContainer);
    }

    public static Uri NormalizeBaseUri(string rawUrl)
    {
        var trimmed = (rawUrl ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed))
            trimmed = "https://oa.yongbo.cloud";
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }
        var uri = new Uri(trimmed);
        return new Uri($"{uri.Scheme}://{uri.Authority}");
    }

    public string OriginHeaderValue => $"{BaseAddress.Scheme}://{BaseAddress.Authority}";

    public void Reconfigure(string baseUrl, ApiAuthMode authMode)
    {
        lock (_sync)
        {
            CancelAndResetSessionCtsNoLock();
            BearerToken = null;
            _oaSessionEstablished = false;
            BaseAddress = NormalizeBaseUri(baseUrl);
            AuthMode = authMode;
            CookieContainer = new CookieContainer();
            var oldClient = _client;
            _client = BuildClient(BaseAddress, authMode, CookieContainer);
            oldClient.Dispose();
        }
    }

    public void SetBearerToken(string? token)
    {
        lock (_sync)
        {
            BearerToken = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
            if (AuthMode == ApiAuthMode.MainBearer)
            {
                _client.DefaultRequestHeaders.Authorization = BearerToken is null
                    ? null
                    : new AuthenticationHeaderValue("Bearer", BearerToken);
            }
        }
    }

    public void MarkOaSessionEstablished(bool established)
    {
        lock (_sync)
        {
            _oaSessionEstablished = established;
        }
    }

    public void ClearSession()
    {
        lock (_sync)
        {
            CancelAndResetSessionCtsNoLock();
            BearerToken = null;
            _oaSessionEstablished = false;
            CookieContainer = new CookieContainer();
            var oldClient = _client;
            _client = BuildClient(BaseAddress, AuthMode, CookieContainer);
            oldClient.Dispose();
        }
    }

    private void CancelAndResetSessionCtsNoLock()
    {
        try { _sessionCts.Cancel(); } catch { }
        _sessionCts.Dispose();
        _sessionCts = new CancellationTokenSource();
    }

    private HttpClient BuildClient(Uri baseAddress, ApiAuthMode authMode, CookieContainer cookies)
    {
        HttpMessageHandler handler;
        if (_customHandlerFactory != null)
        {
            handler = _customHandlerFactory();
            _defaultHandler = null;
        }
        else
        {
            _defaultHandler = new SocketsHttpHandler
            {
                UseCookies = authMode == ApiAuthMode.UnifiedOaCookie,
                CookieContainer = cookies,
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                ConnectTimeout = TimeSpan.FromSeconds(8),
                PooledConnectionLifetime = TimeSpan.FromMinutes(3),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
                MaxConnectionsPerServer = 16,
                EnableMultipleHttp2Connections = true
            };
            handler = _defaultHandler;
        }

        var client = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = baseAddress,
            Timeout = Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.Add("X-OA-Error-Format", "v2");
        if (authMode == ApiAuthMode.UnifiedOaCookie)
            client.DefaultRequestHeaders.Add("Origin", $"{baseAddress.Scheme}://{baseAddress.Authority}");
        return client;
    }

    public CancellationToken LinkSessionCancellation(CancellationToken ct)
    {
        lock (_sync)
        {
            return ct.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(_sessionCts.Token, ct).Token
                : _sessionCts.Token;
        }
    }

    public async Task<T> SendJsonAsync<T>(
        HttpMethod method,
        string pathAndQuery,
        string pathTemplate,
        object? body = null,
        IDictionary<string, string>? extraHeaders = null,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        using var resp = await SendRawAsync(method, pathAndQuery, pathTemplate, body, extraHeaders, cancellationToken, timeout).ConfigureAwait(false);
        return await DeserializeJsonResponseAsync<T>(resp, method.Method, pathTemplate, cancellationToken).ConfigureAwait(false);
    }

    public async Task SendNoContentAsync(
        HttpMethod method,
        string pathAndQuery,
        string pathTemplate,
        object? body = null,
        IDictionary<string, string>? extraHeaders = null,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        using var resp = await SendRawAsync(method, pathAndQuery, pathTemplate, body, extraHeaders, cancellationToken, timeout).ConfigureAwait(false);
        // 200 or 204 both accepted for void mutations
        if (resp.StatusCode == HttpStatusCode.NoContent)
            return;
        // Consume body safely if any
        if (resp.Content != null)
            _ = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<(byte[] Bytes, string ContentType, string? FileName)> SendBytesAsync(
        HttpMethod method,
        string pathAndQuery,
        string pathTemplate,
        object? body = null,
        IDictionary<string, string>? extraHeaders = null,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        using var resp = await SendRawAsync(method, pathAndQuery, pathTemplate, body, extraHeaders, cancellationToken, timeout ?? TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        var bytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var mediaType = resp.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var fileName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return (bytes, mediaType, fileName);
    }

    public async Task<HttpResponseMessage> SendRawAsync(
        HttpMethod method,
        string pathAndQuery,
        string pathTemplate,
        object? body = null,
        IDictionary<string, string>? extraHeaders = null,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        HttpClient client;
        CancellationToken sessionToken;
        lock (_sync)
        {
            client = _client;
            sessionToken = _sessionCts.Token;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(sessionToken, cancellationToken);
        linked.CancelAfter(timeout ?? TimeSpan.FromSeconds(15));
        using var req = new HttpRequestMessage(method, pathAndQuery);

        if (extraHeaders != null)
        {
            foreach (var kv in extraHeaders)
                req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        }

        if (body is HttpContent content)
        {
            req.Content = content;
        }
        else if (body != null)
        {
            var json = JsonSerializer.Serialize(body, JsonOptions);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
        var traceId = GetHeaderValue(resp, "X-Trace-ID");
        _traceLogger?.Invoke($"{method.Method} {pathTemplate} -> {(int)resp.StatusCode}" +
                             (string.IsNullOrWhiteSpace(traceId) ? "" : $" [trace={traceId}]"));

        if (!resp.IsSuccessStatusCode)
        {
            var rawBody = resp.Content != null
                ? await resp.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false)
                : null;
            var retryAfter = resp.Headers.RetryAfter?.Delta;
            var errInfo = YongboApiException.ParseError(resp.StatusCode, method.Method, pathTemplate, rawBody, traceId, retryAfter);
            resp.Dispose();
            var ex = new YongboApiException(errInfo);
            if (ex.IsUnauthorized)
                UnauthorizedObserved?.Invoke(ex);
            throw ex;
        }

        return resp;
    }

    private static async Task<T> DeserializeJsonResponseAsync<T>(
        HttpResponseMessage resp,
        string method,
        string pathTemplate,
        CancellationToken ct)
    {
        var mediaType = resp.Content.Headers.ContentType?.MediaType ?? "";
        var isJson = mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
                  || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase);

        var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!isJson)
        {
            var traceId = GetHeaderValue(resp, "X-Trace-ID") ?? "";
            throw new YongboApiException(new ApiErrorInfo(
                resp.StatusCode,
                "UNEXPECTED_MEDIA_TYPE",
                $"服务端返回了非 JSON 内容类型（{(string.IsNullOrWhiteSpace(mediaType) ? "未知" : mediaType)}），请确认接口地址与会话配置是否正确。",
                traceId,
                method,
                pathTemplate,
                []));
        }

        if (string.IsNullOrWhiteSpace(raw))
            throw new YongboApiException(new ApiErrorInfo(
                resp.StatusCode, "EMPTY_RESPONSE", "服务端返回了空响应正文。", GetHeaderValue(resp, "X-Trace-ID") ?? "", method, pathTemplate, []));

        var result = JsonSerializer.Deserialize<T>(raw, JsonOptions);
        if (result is null)
            throw new YongboApiException(new ApiErrorInfo(
                resp.StatusCode, "DESERIALIZE_FAILED", "响应数据结构解析失败。", GetHeaderValue(resp, "X-Trace-ID") ?? "", method, pathTemplate, []));

        return result;
    }

    private static string? GetHeaderValue(HttpResponseMessage resp, string name)
        => resp.Headers.TryGetValues(name, out var vals) ? vals.FirstOrDefault() : null;

    public static string BuildQuery(string path, params (string Key, string? Value)[] parameters)
    {
        var pairs = new List<string>();
        foreach (var (k, v) in parameters)
        {
            if (string.IsNullOrWhiteSpace(v)) continue;
            pairs.Add($"{Uri.EscapeDataString(k)}={Uri.EscapeDataString(v)}");
        }
        return pairs.Count == 0 ? path : $"{path}?{string.Join("&", pairs)}";
    }

    public void Dispose()
    {
        lock (_sync)
        {
            try { _sessionCts.Cancel(); } catch { }
            _sessionCts.Dispose();
            _client.Dispose();
        }
    }
}
