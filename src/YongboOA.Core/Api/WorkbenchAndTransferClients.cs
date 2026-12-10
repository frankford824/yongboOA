using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace YongboOA.Core.Api;

public sealed record CompletedPartInfo(int PartNumber, string ETag);

public sealed record UploadedSessionItem(
    string? Id,
    string RelativePath,
    string? SessionId,
    string? UploadBatchId,
    string? FolderSelectionId,
    string? DifficultyClass = null) : IPieceworkGroupSource;

/// <summary>
/// 独立的文件传输客户端（不携带业务 Cookie / Bearer 凭证）：
/// - 执行服务端签发的 OSS 直传（single_part / multipart），记录 ETag 与进度
/// - 下载签名预览图或受控文件时校验 HTTPS 来源白名单与重定向目标（最多 4 跳），避免凭证泄露
/// - 同源二进制流（/v1/assets/{ext-id}/content、archive/entry 等）自动走 _businessTransport 携带 OA 会话 Cookie，
///   跨源（OSS / media-cache.yongbo.cloud）自动走无凭证 _externalClient
/// </summary>
public sealed class TransferClient : IDisposable
{
    private readonly HttpClient _externalClient;
    private readonly YongboHttpTransport _businessTransport;
    private readonly ConcurrentDictionary<string, byte[]> _previewMemoryCache = new(StringComparer.Ordinal);
    private long _previewMemoryCacheBytes;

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
            Timeout = TimeSpan.FromMinutes(15)
        };
    }

    public void ClearPreviewCache() => _previewMemoryCache.Clear();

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

            using var req = new HttpRequestMessage(method, plan.UploadUrl);
            if (totalBytes <= 64 * 1024 * 1024)
            {
                using var mem = new MemoryStream((int)Math.Max(0, totalBytes));
                await sourceStream.CopyToAsync(mem, ct).ConfigureAwait(false);
                var content = new ByteArrayContent(mem.ToArray());
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
                req.Content = content;
                using var resp = await _externalClient.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"单文件直传失败（HTTP {(int)resp.StatusCode}）");
            }
            else
            {
                var streamContent = new StreamContent(sourceStream, 131072);
                streamContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
                streamContent.Headers.ContentLength = totalBytes;
                req.Content = streamContent;
                using var resp = await _externalClient.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"大文件直传失败（HTTP {(int)resp.StatusCode}）");
            }

            progress?.Report(100);
        }

        return completedParts;
    }

    /// <summary>安全拉取预览图片字节（带内存 LRU 缓存，遵循受信域与 OSS 白名单校验，绝不将业务凭证发往外部 OSS）。</summary>
    public async Task<byte[]> DownloadPreviewImageBytesAsync(string rawUrl, int maxBytes = 16 * 1024 * 1024, CancellationToken ct = default)
    {
        if (_previewMemoryCache.TryGetValue(rawUrl, out var cached))
            return cached;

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
                    HttpMethod.Get, current.PathAndQuery, "/media/preview", cancellationToken: ct, timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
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

                var result = mem.ToArray();
                // 严格限制底层传输层内存缓存总量（<= 24 MB / 48 条，单条 <= 1 MB），避免与 LocalMediaCache 双重驻留内存
                if (_previewMemoryCache.Count >= 48 || _previewMemoryCacheBytes > 24L * 1024 * 1024)
                {
                    _previewMemoryCache.Clear();
                    Interlocked.Exchange(ref _previewMemoryCacheBytes, 0);
                }
                if (result.Length <= 1024 * 1024 && _previewMemoryCache.TryAdd(rawUrl, result))
                    Interlocked.Add(ref _previewMemoryCacheBytes, result.Length);
                return result;
            }
        }

        throw new InvalidDataException("预览地址重定向次数过多。");
    }

    /// <summary>安全流式下载原件到本地文件（同源带 Cookie，跨源 OSS/内网无业务凭证，支持进度回调）。</summary>
    public async Task<long> DownloadToFileAsync(
        string rawUrl,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(_businessTransport.BaseAddress, rawUrl, out var current))
            throw new InvalidDataException("下载地址无效。");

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
                    HttpMethod.Get, current.PathAndQuery, "/media/download", cancellationToken: ct, timeout: TimeSpan.FromMinutes(15)).ConfigureAwait(false);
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
                    throw new InvalidOperationException($"文件下载失败（HTTP {status}）");

                var dir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var totalBytes = resp.Content.Headers.ContentLength ?? -1;
                var tmpPath = destinationPath + ".downloading";
                long written = 0;

                try
                {
                    await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                    await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true))
                    {
                        var buf = new byte[65536];
                        int n;
                        while ((n = await remoteStream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                        {
                            await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                            written += n;
                            if (totalBytes > 0)
                                progress?.Report(Math.Clamp((double)written / totalBytes * 100.0, 0, 99.5));
                        }
                    }

                    File.Move(tmpPath, destinationPath, overwrite: true);
                    progress?.Report(100);
                    return written;
                }
                catch
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                    throw;
                }
            }
        }

        throw new InvalidDataException("下载地址重定向次数过多。");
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

/// <summary>
/// 资产工作台网盘、上传目录、全站检索、压缩包在线浏览、直传会话与提交单完整客户端。
/// </summary>
public sealed class WorkbenchDriveClient
{
    private readonly YongboHttpTransport _transport;
    private readonly TransferClient _transfer;
    private readonly UploadRateLimiter _uploadRateLimiter;

    public WorkbenchDriveClient(
        YongboHttpTransport transport,
        TransferClient transfer,
        UploadRateLimiter? uploadRateLimiter = null)
    {
        _transport = transport;
        _transfer = transfer;
        _uploadRateLimiter = uploadRateLimiter ?? new UploadRateLimiter();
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

    public async Task<List<WorkbenchDriveOrderDto>> ListDriveOrdersAsync(long? dirId = null, bool unassigned = false, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/drive/orders",
            ("unassigned", unassigned ? "1" : null),
            ("dir_id", !unassigned && dirId.HasValue ? dirId.Value.ToString() : null));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<WorkbenchDriveOrderDto>>>(
            HttpMethod.Get, url, "/v1/asset-workbench/drive/orders", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? [];
    }

    public async Task<List<string>> ListDriveUploadDaysAsync(
        string month,
        long? dirId = null,
        IReadOnlyList<long>? dirIds = null,
        string? workerType = null,
        string? supplementDate = null,
        string? operationSource = null,
        string? q = null,
        string? owner = null,
        CancellationToken ct = default)
    {
        var dirIdsParam = dirIds is { Count: > 0 } ? string.Join(",", dirIds.Where(x => x > 0).Distinct()) : null;
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/drive/upload-days",
            ("month", month),
            ("dir_id", string.IsNullOrEmpty(dirIdsParam) ? dirId?.ToString() : null),
            ("dir_ids", dirIdsParam),
            ("worker_type", workerType),
            ("supplement_date", supplementDate),
            ("operation_source", operationSource),
            ("q", q),
            ("owner", owner));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<string>>>(
            HttpMethod.Get, url, "/v1/asset-workbench/drive/upload-days", cancellationToken: ct).ConfigureAwait(false);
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

    public async Task<ApiPagedEnvelope<WorkbenchDriveFileFullDto>> ListDriveFilesFullAsync(
        long? dirId = null,
        bool unassigned = false,
        string? q = null,
        string? orderNo = null,
        string? owner = null,
        long? ownerUserId = null,
        string? workerType = null,
        string? operationSource = null,
        string? createdFrom = null,
        string? createdTo = null,
        int page = 1,
        int pageSize = 50,
        IReadOnlyList<long>? dirIds = null,
        string? supplementDate = null,
        CancellationToken ct = default)
    {
        var dirIdsParam = !unassigned && dirIds is { Count: > 0 } ? string.Join(",", dirIds.Where(x => x > 0).Distinct()) : null;
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/drive/files",
            ("unassigned", unassigned ? "1" : null),
            ("dir_id", !unassigned && string.IsNullOrEmpty(dirIdsParam) && dirId.HasValue ? dirId.Value.ToString() : null),
            ("dir_ids", dirIdsParam),
            ("q", q),
            ("order_no", orderNo),
            ("owner", owner),
            ("owner_user_id", ownerUserId?.ToString()),
            ("worker_type", workerType),
            ("supplement_date", supplementDate),
            ("operation_source", operationSource),
            ("created_from", createdFrom),
            ("created_to", createdTo),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<WorkbenchDriveFileFullDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/drive/files", cancellationToken: ct, timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
    }

    public async Task<List<WorkbenchDriveFileFullDto>> ExportDriveFilesAsync(
        long? dirId = null,
        string? q = null,
        string? workerType = null,
        string? operationSource = null,
        string? createdFrom = null,
        string? createdTo = null,
        IReadOnlyList<long>? dirIds = null,
        string? supplementDate = null,
        string? owner = null,
        CancellationToken ct = default)
    {
        var dirIdsParam = dirIds is { Count: > 0 } ? string.Join(",", dirIds.Where(x => x > 0).Distinct()) : null;
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/drive/files/export",
            ("dir_id", string.IsNullOrEmpty(dirIdsParam) ? dirId?.ToString() : null),
            ("dir_ids", dirIdsParam),
            ("q", q),
            ("owner", owner),
            ("worker_type", workerType),
            ("supplement_date", supplementDate),
            ("operation_source", operationSource),
            ("created_from", createdFrom),
            ("created_to", createdTo));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<WorkbenchDriveFileFullDto>>>(
            HttpMethod.Get, url, "/v1/asset-workbench/drive/files/export", cancellationToken: ct, timeout: TimeSpan.FromSeconds(120)).ConfigureAwait(false);
        return resp.Data ?? [];
    }

    public async Task<WorkbenchDriveFolderBrowseDto> BrowseDriveFolderAsync(
        long? dirId = null,
        bool unassigned = false,
        string? path = null,
        int page = 1,
        int pageSize = 60,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/drive/folder",
            ("unassigned", unassigned ? "1" : null),
            ("dir_id", !unassigned && dirId.HasValue ? dirId.Value.ToString() : null),
            ("path", path),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchDriveFolderBrowseDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/drive/folder", cancellationToken: ct, timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return resp.Data ?? new WorkbenchDriveFolderBrowseDto();
    }

    public async Task<ApiPagedEnvelope<WorkbenchDriveFileFullDto>> SearchDriveAsync(string q, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/drive/search", ("q", q), ("page", page.ToString()), ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<WorkbenchDriveFileFullDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/drive/search", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<OverviewSearchResultDto> OverviewSearchAsync(string q, string scope = "all", int page = 1, int pageSize = 30, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/overview-search",
            ("q", q),
            ("scope", scope == "all" ? null : scope),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OverviewSearchResultDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/overview-search", cancellationToken: ct, timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return resp.Data ?? new OverviewSearchResultDto();
    }

    public async Task<WorkbenchFilePreviewDto?> GetFilePreviewAsync(long fileId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchFilePreviewDto>>(
            HttpMethod.Get, $"/v1/asset-workbench/files/{fileId}/preview", "/v1/asset-workbench/files/{file_id}/preview", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<FileDownloadMetaDto?> GetFileDownloadAsync(long fileId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<FileDownloadMetaDto>>(
            HttpMethod.Get, $"/v1/asset-workbench/files/{fileId}/download", "/v1/asset-workbench/files/{file_id}/download", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<FileBatchDownloadManifestDto> BatchDownloadFilesAsync(List<long> fileIds, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<FileBatchDownloadManifestDto>>(
            HttpMethod.Post, "/v1/asset-workbench/files/batch-download", "/v1/asset-workbench/files/batch-download",
            new { file_ids = fileIds }, cancellationToken: ct, timeout: TimeSpan.FromSeconds(45)).ConfigureAwait(false);
        return resp.Data ?? new FileBatchDownloadManifestDto();
    }

    public async Task<BatchFileMutationResultDto> BatchMoveFilesAsync(List<long> fileIds, long targetDirectoryId, string reason = "", CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<BatchFileMutationResultDto>>(
            HttpMethod.Post, "/v1/asset-workbench/files/batch-move", "/v1/asset-workbench/files/batch-move",
            new { file_ids = fileIds, upload_directory_id = targetDirectoryId, reason }, cancellationToken: ct, timeout: TimeSpan.FromSeconds(45)).ConfigureAwait(false);
        return resp.Data ?? new BatchFileMutationResultDto();
    }

    public async Task<BatchFileMutationResultDto> BatchDeleteFilesAsync(List<long> fileIds, string reason, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<BatchFileMutationResultDto>>(
            HttpMethod.Post, "/v1/asset-workbench/files/batch-delete", "/v1/asset-workbench/files/batch-delete",
            new { file_ids = fileIds, reason }, cancellationToken: ct, timeout: TimeSpan.FromSeconds(45)).ConfigureAwait(false);
        return resp.Data ?? new BatchFileMutationResultDto();
    }

    public async Task RenameFileAsync(long fileId, string displayName, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Patch, $"/v1/asset-workbench/files/{fileId}", "/v1/asset-workbench/files/{file_id}",
            new { display_name = displayName }, cancellationToken: ct).ConfigureAwait(false);
    }

    // ---- 压缩包在线浏览与单文件预览/下载 ----

    public async Task<ArchiveBrowseResultDto> BrowseArchiveFileAsync(long fileId, string path = "", CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            $"/v1/asset-workbench/files/{fileId}/archive",
            ("path", string.IsNullOrWhiteSpace(path) ? null : path));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ArchiveBrowseResultDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/files/{file_id}/archive", cancellationToken: ct, timeout: TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return resp.Data ?? new ArchiveBrowseResultDto { FileId = fileId };
    }

    public async Task<(byte[] Bytes, string ContentType, string? FileName)> DownloadArchiveEntryAsync(
        long fileId,
        string entryPath,
        string disposition = "inline",
        string? rendition = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            $"/v1/asset-workbench/files/{fileId}/archive/entry",
            ("path", entryPath),
            ("disposition", disposition),
            ("rendition", rendition));
        return await _transport.SendBytesAsync(
            HttpMethod.Get, url, "/v1/asset-workbench/files/{file_id}/archive/entry",
            cancellationToken: ct, timeout: TimeSpan.FromSeconds(90)).ConfigureAwait(false);
    }

    // ---- 提交单与上传台账 ----

    public async Task<ApiPagedEnvelope<WorkbenchSubmissionRowDto>> ListSubmissionsAsync(
        string? businessMonth = null,
        string? status = null,
        int page = 1,
        int pageSize = 30,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/submissions",
            ("business_month", businessMonth),
            ("status", status),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<WorkbenchSubmissionRowDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/submissions", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task VoidSubmissionAsync(long submissionId, string reason, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post, $"/v1/asset-workbench/submissions/{submissionId}/void", "/v1/asset-workbench/submissions/{id}/void",
            new { reason }, cancellationToken: ct).ConfigureAwait(false);
    }

    // ---- 上传会话与完整提交单闭环（带 429 指数退避） ----

    public async Task<WorkbenchCreateUploadSessionDataDto> CreateUploadSessionAsync(
        string originalFilename,
        long fileSize,
        string mimeType,
        long? uploadDirectoryId = null,
        string? relativePath = null,
        bool isFolderUpload = false,
        string? expectedBusinessMonth = null,
        string? uploadBatchId = null,
        CancellationToken ct = default)
    {
        var payload = new
        {
            original_filename = originalFilename,
            file_size = fileSize,
            mime_type = string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType,
            upload_directory_id = uploadDirectoryId,
            upload_batch_id = uploadBatchId,
            relative_path = relativePath,
            is_folder_upload = isFolderUpload,
            expected_business_month = expectedBusinessMonth
        };
        var resp = await _uploadRateLimiter.ExecuteAsync(token =>
            _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchCreateUploadSessionDataDto>>(
                HttpMethod.Post, "/v1/asset-workbench/upload-sessions", "/v1/asset-workbench/upload-sessions", payload, cancellationToken: token),
            ct).ConfigureAwait(false);
        return resp.Data ?? throw new InvalidOperationException("上传会话创建响应为空。");
    }

    public async Task<WorkbenchUploadSessionDto?> CompleteUploadSessionAsync(
        string sessionId,
        List<CompletedPartInfo>? parts = null,
        CancellationToken ct = default)
    {
        object body = parts is { Count: > 0 }
            ? new { parts = parts.Select(p => new { part_number = p.PartNumber, etag = p.ETag }).ToList() }
            : new { parts = Array.Empty<object>() };

        var resp = await _uploadRateLimiter.ExecuteAsync(token =>
            _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchUploadSessionDto>>(
                HttpMethod.Post,
                $"/v1/asset-workbench/upload-sessions/{Uri.EscapeDataString(sessionId)}/complete",
                "/v1/asset-workbench/upload-sessions/{session_id}/complete",
                body,
                cancellationToken: token),
            ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task CancelUploadSessionAsync(string sessionId, CancellationToken ct = default)
    {
        await _uploadRateLimiter.ExecuteAsync(async token =>
        {
            await _transport.SendNoContentAsync(
                HttpMethod.Post,
                $"/v1/asset-workbench/upload-sessions/{Uri.EscapeDataString(sessionId)}/cancel",
                "/v1/asset-workbench/upload-sessions/{session_id}/cancel",
                new { },
                cancellationToken: token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    public async Task<WorkbenchSubmissionDetailDto?> CreateSubmissionAsync(
        WorkbenchCreateSubmissionRequestDto request,
        CancellationToken ct = default)
    {
        var resp = await _uploadRateLimiter.ExecuteAsync(token =>
            _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchSubmissionDetailDto>>(
                HttpMethod.Post, "/v1/asset-workbench/submissions", "/v1/asset-workbench/submissions", request, cancellationToken: token, timeout: TimeSpan.FromSeconds(45)),
            ct).ConfigureAwait(false);
        return resp.Data;
    }

    /// <summary>上传单个本地文件到 OSS 并完成会话（完整携带 relative_path / is_folder_upload / upload_batch_id / expected_business_month）。</summary>
    public async Task<WorkbenchUploadSessionDto> UploadLocalFileAsync(
        string filePath,
        long? uploadDirectoryId,
        IProgress<double>? progress = null,
        CancellationToken ct = default,
        string? relativePath = null,
        bool isFolderUpload = false,
        string? uploadBatchId = null,
        string? expectedBusinessMonth = null)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists) throw new FileNotFoundException("找不到待上传的本地文件。", filePath);

        var mime = GuessMimeType(fi.Extension);
        var bizMonth = string.IsNullOrWhiteSpace(expectedBusinessMonth) ? DriveUploadPlanner.CurrentBusinessMonth() : expectedBusinessMonth!;
        var rel = string.IsNullOrWhiteSpace(relativePath) ? fi.Name : DriveUploadPlanner.NormalizeRelativePath(relativePath);

        var created = await CreateUploadSessionAsync(
            fi.Name, fi.Length, mime, uploadDirectoryId, rel, isFolderUpload || rel.Contains('/'),
            bizMonth, uploadBatchId, ct).ConfigureAwait(false);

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

    /// <summary>
    /// 将一组已完成直传的会话按顶层作品目录分组并提交为正式计件提交单（修复原客户端从未调用 POST /submissions 的 P0 断链 BUG）。
    /// </summary>
    public async Task<WorkbenchSubmissionDetailDto?> SubmitUploadedSessionsAsync(
        IReadOnlyList<UploadedSessionItem> uploadedItems,
        string? difficultyClass = null,
        string? orderNo = null,
        string? notes = null,
        string? expectedBusinessMonth = null,
        bool monthRolloverAck = false,
        CancellationToken ct = default)
    {
        var valid = uploadedItems.Where(x => !string.IsNullOrWhiteSpace(x.SessionId)).ToList();
        if (valid.Count == 0)
            throw new InvalidOperationException("没有可提交的已上传会话。");

        var groups = DriveUploadPlanner.GroupPieceworkItems(valid);
        var req = new WorkbenchCreateSubmissionRequestDto
        {
            Notes = notes ?? "",
            ExpectedBusinessMonth = string.IsNullOrWhiteSpace(expectedBusinessMonth)
                ? DriveUploadPlanner.CurrentBusinessMonth()
                : expectedBusinessMonth,
            MonthRolloverAck = monthRolloverAck,
            Items = groups.Select(g =>
            {
                var itemDiff = g.Items.Select(x => x.DifficultyClass).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d))
                    ?? difficultyClass;
                return new WorkbenchSubmissionItemRequestDto
                {
                    OrderNo = string.IsNullOrWhiteSpace(orderNo) ? null : orderNo.Trim(),
                    DifficultyClass = string.IsNullOrWhiteSpace(itemDiff) ? null : itemDiff!.Trim(),
                    Finalized = true,
                    PageCount = 1,
                    ItemCount = 1,
                    UploadSessionIds = g.Items.Select(x => x.SessionId!).ToList()
                };
            }).ToList()
        };

        return await CreateSubmissionAsync(req, ct).ConfigureAwait(false);
    }

    public static string GuessMimeType(string ext) => ext.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".tif" or ".tiff" => "image/tiff",
        ".pdf" => "application/pdf",
        ".zip" => "application/zip",
        ".7z" => "application/x-7z-compressed",
        ".rar" => "application/vnd.rar",
        ".tar" => "application/x-tar",
        ".psd" or ".psb" => "image/vnd.adobe.photoshop",
        ".ai" or ".eps" => "application/postscript",
        ".mp4" => "video/mp4",
        ".mov" => "video/quicktime",
        _ => "application/octet-stream"
    };
}
