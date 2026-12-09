using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace YongboOA.Core.Api;

public sealed record CompletedPartInfo(int PartNumber, string ETag);

/// <summary>
/// 独立的文件传输客户端（不携带业务 Cookie / Bearer 凭证）：
/// - 执行服务端签发的 OSS 直传（single_part / multipart），记录 ETag 与进度
/// - 下载签名预览图或受控文件时校验 HTTPS 来源白名单与重定向目标（最多 4 跳），避免凭证泄露
/// </summary>
public sealed class TransferClient : IDisposable
{
    private readonly HttpClient _externalClient;
    private readonly YongboHttpTransport _businessTransport;

    public TransferClient(YongboHttpTransport businessTransport, HttpMessageHandler? customExternalHandler = null)
    {
        _businessTransport = businessTransport;
        var handler = customExternalHandler ?? new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false
        };
        _externalClient = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
    }

    public async Task<List<CompletedPartInfo>> ExecuteOssDirectUploadAsync(
        OssDirectUploadPlanDto plan,
        Stream sourceStream,
        long totalBytes,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var completedParts = new List<CompletedPartInfo>();
        var contentType = string.IsNullOrWhiteSpace(plan.RequiredUploadContentType)
            ? "application/octet-stream"
            : plan.RequiredUploadContentType!;
        var method = new HttpMethod(string.IsNullOrWhiteSpace(plan.Method) ? "PUT" : plan.Method);

        if (string.Equals(plan.Mode, "multipart", StringComparison.OrdinalIgnoreCase) && plan.Parts.Count > 0)
        {
            var partSize = plan.PartSize > 0 ? plan.PartSize : 8L * 1024 * 1024;
            long uploadedSoFar = 0;

            foreach (var part in plan.Parts.OrderBy(p => p.PartNumber))
            {
                ct.ThrowIfCancellationRequested();
                ValidateExternalUploadUrl(part.UploadUrl);

                var offset = (long)(part.PartNumber - 1) * partSize;
                var length = (int)Math.Min(partSize, Math.Max(0, totalBytes - offset));
                if (length <= 0) break;

                if (sourceStream.CanSeek)
                    sourceStream.Seek(offset, SeekOrigin.Begin);

                var buffer = new byte[length];
                var readTotal = 0;
                while (readTotal < length)
                {
                    var n = await sourceStream.ReadAsync(buffer.AsMemory(readTotal, length - readTotal), ct).ConfigureAwait(false);
                    if (n == 0) break;
                    readTotal += n;
                }

                using var req = new HttpRequestMessage(new HttpMethod(part.Method ?? method.Method), part.UploadUrl);
                var content = new ByteArrayContent(buffer, 0, readTotal);
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
                req.Content = content;

                using var resp = await _externalClient.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"分片 #{part.PartNumber} 上传失败（HTTP {(int)resp.StatusCode}）");

                var etag = resp.Headers.ETag?.Tag ??
                           (resp.Headers.TryGetValues("ETag", out var vals) ? vals.FirstOrDefault() : null) ?? "";
                completedParts.Add(new CompletedPartInfo(part.PartNumber, etag.Trim('"')));

                uploadedSoFar += readTotal;
                progress?.Report(totalBytes > 0 ? Math.Clamp((double)uploadedSoFar / totalBytes * 100.0, 0, 100) : 100);
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(plan.UploadUrl))
                throw new InvalidOperationException("上传计划缺少 upload_url。");
            ValidateExternalUploadUrl(plan.UploadUrl);

            if (sourceStream.CanSeek)
                sourceStream.Seek(0, SeekOrigin.Begin);

            using var mem = new MemoryStream((int)Math.Min(totalBytes, 64 * 1024 * 1024));
            await sourceStream.CopyToAsync(mem, ct).ConfigureAwait(false);
            var bytes = mem.ToArray();

            using var req = new HttpRequestMessage(method, plan.UploadUrl);
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            req.Content = content;

            using var resp = await _externalClient.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"单文件直传失败（HTTP {(int)resp.StatusCode}）");

            progress?.Report(100);
        }

        return completedParts;
    }

    /// <summary>安全拉取预览图片字节（遵循受信域与 OSS 白名单校验，绝不将业务凭证发往外部 OSS）。</summary>
    public async Task<byte[]> DownloadPreviewImageBytesAsync(string rawUrl, int maxBytes = 12 * 1024 * 1024, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(_businessTransport.BaseAddress, rawUrl, out var current))
            throw new InvalidDataException("预览地址无效。");

        for (var hop = 0; hop < 4; hop++)
        {
            ValidateAllowedMediaHost(current, _businessTransport.BaseAddress);

            var isSameOrigin = string.Equals(
                current.GetLeftPart(UriPartial.Authority),
                _businessTransport.BaseAddress.GetLeftPart(UriPartial.Authority),
                StringComparison.OrdinalIgnoreCase);

            HttpResponseMessage resp;
            if (isSameOrigin)
            {
                resp = await _businessTransport.SendRawAsync(
                    HttpMethod.Get, current.PathAndQuery, "/media/preview", cancellationToken: ct).ConfigureAwait(false);
            }
            else
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, current);
                resp = await _externalClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }

            using (resp)
            {
                var status = (int)resp.StatusCode;
                if (status is >= 300 and < 400 && resp.Headers.Location != null)
                {
                    current = new Uri(current, resp.Headers.Location);
                    continue;
                }

                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"预览资源获取失败（HTTP {status}）");

                if (resp.Content.Headers.ContentLength is long cl && cl > maxBytes)
                    throw new InvalidDataException("预览图片超过大小上限。");

                await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var mem = new MemoryStream();
                var buf = new byte[32768];
                int n;
                while ((n = await stream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    if (mem.Length + n > maxBytes)
                        throw new InvalidDataException("预览图片超过大小上限。");
                    mem.Write(buf, 0, n);
                }
                return mem.ToArray();
            }
        }

        throw new InvalidDataException("预览地址重定向次数过多。");
    }

    private static void ValidateExternalUploadUrl(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
            throw new InvalidDataException("上传签名地址格式无效。");
        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidDataException("上传地址不允许内嵌凭据。");
        var isLocalTest = uri.IsLoopback;
        if (!isLocalTest && !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("上传签名地址必须使用 HTTPS。");
    }

    private static void ValidateAllowedMediaHost(Uri uri, Uri businessOrigin)
    {
        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidDataException("媒体地址不允许内嵌凭据。");
        if (uri.IsLoopback && businessOrigin.IsLoopback)
            return;

        var host = uri.Host;
        var isTrusted = host.Equals("yongbo.cloud", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".yongbo.cloud", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".aliyuncs.com", StringComparison.OrdinalIgnoreCase)
            || host.Equals(businessOrigin.Host, StringComparison.OrdinalIgnoreCase);

        if (!isTrusted || !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("文件服务地址不在允许的 HTTPS 来源范围内。");
    }

    public void Dispose() => _externalClient.Dispose();
}

/// <summary>资产工作台网盘、上传目录、直传会话与提交单客户端。</summary>
public sealed class WorkbenchDriveClient
{
    private readonly YongboHttpTransport _transport;
    private readonly TransferClient _transfer;

    public WorkbenchDriveClient(YongboHttpTransport transport, TransferClient transfer)
    {
        _transport = transport;
        _transfer = transfer;
    }

    public async Task<List<WorkbenchUploadDirectoryDto>> ListUploadDirectoriesAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<WorkbenchUploadDirectoryDto>>>(
            HttpMethod.Get, "/v1/asset-workbench/upload-directories", "/v1/asset-workbench/upload-directories", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? [];
    }

    public async Task<List<WorkbenchDriveDirectoryDto>> ListDriveDirectoriesAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<WorkbenchDriveDirectoryDto>>>(
            HttpMethod.Get, "/v1/asset-workbench/drive/directories", "/v1/asset-workbench/drive/directories", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? [];
    }

    public async Task<ApiPagedEnvelope<WorkbenchDriveFileDto>> ListDriveFilesAsync(
        long? dirId = null,
        string? q = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/drive/files",
            ("dir_id", dirId?.ToString()),
            ("q", q),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<WorkbenchDriveFileDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/drive/files", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<WorkbenchFilePreviewDto?> GetFilePreviewAsync(long fileId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchFilePreviewDto>>(
            HttpMethod.Get, $"/v1/asset-workbench/files/{fileId}/preview", "/v1/asset-workbench/files/{file_id}/preview", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<WorkbenchCreateUploadSessionDataDto> CreateUploadSessionAsync(
        string originalFilename,
        long fileSize,
        string mimeType,
        long? uploadDirectoryId = null,
        string? relativePath = null,
        bool isFolderUpload = false,
        string? expectedBusinessMonth = null,
        CancellationToken ct = default)
    {
        var payload = new
        {
            original_filename = originalFilename,
            file_size = fileSize,
            mime_type = string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType,
            upload_directory_id = uploadDirectoryId,
            relative_path = relativePath,
            is_folder_upload = isFolderUpload,
            expected_business_month = expectedBusinessMonth
        };
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchCreateUploadSessionDataDto>>(
            HttpMethod.Post, "/v1/asset-workbench/upload-sessions", "/v1/asset-workbench/upload-sessions", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? throw new InvalidOperationException("上传会话创建响应为空。");
    }

    public async Task<WorkbenchUploadSessionDto?> CompleteUploadSessionAsync(
        string sessionId,
        List<CompletedPartInfo>? parts = null,
        CancellationToken ct = default)
    {
        object body = parts is { Count: > 0 }
            ? new { parts = parts.Select(p => new { part_number = p.PartNumber, etag = p.ETag }).ToList() }
            : new { };

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchUploadSessionDto>>(
            HttpMethod.Post,
            $"/v1/asset-workbench/upload-sessions/{Uri.EscapeDataString(sessionId)}/complete",
            "/v1/asset-workbench/upload-sessions/{session_id}/complete",
            body,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task CancelUploadSessionAsync(string sessionId, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            $"/v1/asset-workbench/upload-sessions/{Uri.EscapeDataString(sessionId)}/cancel",
            "/v1/asset-workbench/upload-sessions/{session_id}/cancel",
            new { },
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<WorkbenchSubmissionDetailDto?> CreateSubmissionAsync(
        WorkbenchCreateSubmissionRequestDto request,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchSubmissionDetailDto>>(
            HttpMethod.Post, "/v1/asset-workbench/submissions", "/v1/asset-workbench/submissions", request, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    /// <summary>一站式上传本地文件：建会话 -> 独立 TransferClient 直传 OSS -> complete ->（可选）取消清理。</summary>
    public async Task<WorkbenchUploadSessionDto> UploadLocalFileAsync(
        string filePath,
        long? uploadDirectoryId,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists) throw new FileNotFoundException("找不到待上传的本地文件。", filePath);

        var mime = GuessMimeType(fi.Extension);
        var created = await CreateUploadSessionAsync(
            fi.Name, fi.Length, mime, uploadDirectoryId, null, false,
            DateTimeOffset.Now.ToString("yyyy-MM"), ct).ConfigureAwait(false);

        var session = created.Session ?? throw new InvalidOperationException("未返回 upload session。");
        var plan = created.Plan ?? throw new InvalidOperationException("未返回 OSS 直传计划。");

        try
        {
            await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
            var parts = await _transfer.ExecuteOssDirectUploadAsync(plan, fs, fi.Length, progress, ct).ConfigureAwait(false);
            var completed = await CompleteUploadSessionAsync(session.SessionId, parts, ct).ConfigureAwait(false);
            return completed ?? session;
        }
        catch (OperationCanceledException)
        {
            try { await CancelUploadSessionAsync(session.SessionId, CancellationToken.None).ConfigureAwait(false); } catch { }
            throw;
        }
    }

    public static string GuessMimeType(string ext) => ext.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".tif" or ".tiff" => "image/tiff",
        ".pdf" => "application/pdf",
        ".zip" => "application/zip",
        ".psd" or ".psb" => "image/vnd.adobe.photoshop",
        _ => "application/octet-stream"
    };
}
