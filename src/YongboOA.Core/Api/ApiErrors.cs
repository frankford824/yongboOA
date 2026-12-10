using System.Net;
using System.Text.Json;

namespace YongboOA.Core.Api;

/// <summary>客户端连接与认证模式（遵循《永箔 Windows 客户端接口开发手册》）。</summary>
public enum ApiAuthMode
{
    /// <summary>统一 OA 工作台入口（https://oa.yongbo.cloud），同源 CookieContainer + Origin。</summary>
    UnifiedOaCookie,

    /// <summary>主站 / 资产工作台入口（https://yongbo.cloud），Bearer Token 认证。</summary>
    MainBearer,

    /// <summary>离线演示模式（不发起网络请求，使用本地演示数据）。</summary>
    DemoOffline
}

public sealed record ApiValidationViolation(string Field, string Code, string Message);

public sealed record ApiErrorInfo(
    HttpStatusCode StatusCode,
    string Code,
    string Message,
    string TraceId,
    string Method,
    string PathTemplate,
    IReadOnlyList<ApiValidationViolation> Violations,
    TimeSpan? RetryAfter = null,
    string? DetailsJson = null
)
{
    public long? TryGetDetailInt64(string propertyName)
    {
        if (string.IsNullOrWhiteSpace(DetailsJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(DetailsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(propertyName, out var prop))
            {
                if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var n)) return n;
                if (prop.ValueKind == JsonValueKind.String && long.TryParse(prop.GetString(), out var s)) return s;
            }
        }
        catch { }
        return null;
    }
}

/// <summary>统一的永箔后端 API 异常（兼容主站 ErrorResponse、OA v2 StandardError 与旧版字符串错误）。</summary>
public sealed class YongboApiException : Exception
{
    public ApiErrorInfo Info { get; }

    public HttpStatusCode StatusCode => Info.StatusCode;
    public string ErrorCode => Info.Code;
    public string TraceId => Info.TraceId;
    public bool IsUnauthorized => StatusCode == HttpStatusCode.Unauthorized;
    public bool IsForbidden => StatusCode == HttpStatusCode.Forbidden;
    public bool IsConflict => StatusCode == HttpStatusCode.Conflict;
    public bool IsRateLimited => StatusCode == (HttpStatusCode)429;
    public bool IsGone => StatusCode == HttpStatusCode.Gone;

    public YongboApiException(ApiErrorInfo info, Exception? inner = null)
        : base(FormatMessage(info), inner)
    {
        Info = info;
    }

    public string UserFriendlyMessage
    {
        get
        {
            var baseMsg = !string.IsNullOrWhiteSpace(Info.Message)
                ? Info.Message
                : StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "登录会话已失效，请重新登录",
                    HttpStatusCode.Forbidden => "当前账号无权执行该操作或超出数据范围",
                    HttpStatusCode.NotFound => "请求的资源不存在或不在可见范围内",
                    HttpStatusCode.Conflict => "数据版本已变化，请刷新后再试",
                    HttpStatusCode.Gone => "该文件或历史版本已不可用",
                    (HttpStatusCode)429 => "请求过于频繁，请稍后重试",
                    HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => "服务暂不可用或上游超时，请稍后重试",
                    _ => $"请求失败（HTTP {(int)StatusCode}）"
                };

            return string.IsNullOrWhiteSpace(Info.TraceId)
                ? baseMsg
                : $"{baseMsg}（追踪号 {Info.TraceId}）";
        }
    }

    private static string FormatMessage(ApiErrorInfo info)
        => $"[{info.Method} {info.PathTemplate}] HTTP {(int)info.StatusCode} {info.Code}: {info.Message}" +
           (string.IsNullOrWhiteSpace(info.TraceId) ? "" : $" (trace_id={info.TraceId})");

    public static ApiErrorInfo ParseError(
        HttpStatusCode statusCode,
        string method,
        string pathTemplate,
        string? rawBody,
        string? headerTraceId,
        TimeSpan? retryAfter = null)
    {
        var code = "";
        var message = "";
        var traceId = headerTraceId?.Trim() ?? "";
        var violations = new List<ApiValidationViolation>();
        string? detailsJson = null;

        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("error", out var errProp))
                    {
                        if (errProp.ValueKind == JsonValueKind.Object)
                        {
                            // Main ErrorResponse / OA StandardError (X-OA-Error-Format: v2)
                            if (errProp.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String)
                                code = c.GetString() ?? "";
                            if (errProp.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                                message = m.GetString() ?? "";
                            if (errProp.TryGetProperty("trace_id", out var t) && t.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(traceId))
                                traceId = t.GetString() ?? "";
                            if (errProp.TryGetProperty("details", out var det) && det.ValueKind != JsonValueKind.Null && det.ValueKind != JsonValueKind.Undefined)
                                detailsJson = det.GetRawText();

                            if (errProp.TryGetProperty("violations", out var vArr) && vArr.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var item in vArr.EnumerateArray())
                                {
                                    var field = item.TryGetProperty("field", out var f) ? f.GetString() ?? "" : "";
                                    var vCode = item.TryGetProperty("code", out var vc) ? vc.GetString() ?? "" : "";
                                    var vMsg = item.TryGetProperty("message", out var vm) ? vm.GetString() ?? "" : "";
                                    violations.Add(new ApiValidationViolation(field, vCode, vMsg));
                                }
                            }
                        }
                        else if (errProp.ValueKind == JsonValueKind.String)
                        {
                            // OA LegacyError: { "error": "...", "code": "...", "trace_id": "..." }
                            message = errProp.GetString() ?? "";
                        }
                    }

                    if (string.IsNullOrWhiteSpace(code) && root.TryGetProperty("code", out var rootCode) && rootCode.ValueKind == JsonValueKind.String)
                        code = rootCode.GetString() ?? "";
                    if (string.IsNullOrWhiteSpace(message) && root.TryGetProperty("message", out var rootMsg) && rootMsg.ValueKind == JsonValueKind.String)
                        message = rootMsg.GetString() ?? "";
                    if (string.IsNullOrWhiteSpace(traceId) && root.TryGetProperty("trace_id", out var rootTrace) && rootTrace.ValueKind == JsonValueKind.String)
                        traceId = rootTrace.GetString() ?? "";
                    if (string.IsNullOrWhiteSpace(detailsJson) && root.TryGetProperty("details", out var rootDet) && rootDet.ValueKind != JsonValueKind.Null && rootDet.ValueKind != JsonValueKind.Undefined)
                        detailsJson = rootDet.GetRawText();
                }
            }
            catch
            {
                // Non-JSON error body
                if (rawBody.Length <= 240 && !rawBody.TrimStart().StartsWith('<'))
                    message = rawBody.Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(code))
            code = $"HTTP_{(int)statusCode}";

        return new ApiErrorInfo(statusCode, code, message, traceId, method, pathTemplate, violations, retryAfter, detailsJson);
    }
}
