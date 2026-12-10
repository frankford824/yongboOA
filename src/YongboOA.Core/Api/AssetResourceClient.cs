using System.Net.Http;

namespace YongboOA.Core.Api;

/// <summary>
/// 统一设计资产资源客户端：
/// 覆盖主站 SKU 资源组（/v1/resource-groups*）、运营素材目录/检索（/v1/asset-workbench/materials/*、system-search、system-assets/*）、
/// 客户端发布素材库（/v1/asset-workbench/client-materials*）与异步批量任务（/v1/asset-workbench/batch-jobs*）。
/// </summary>
public sealed class AssetResourceClient
{
    private readonly YongboHttpTransport _transport;
    private readonly MediaDeliveryClient _mediaDelivery;

    public AssetResourceClient(YongboHttpTransport transport, MediaDeliveryClient mediaDelivery)
    {
        _transport = transport;
        _mediaDelivery = mediaDelivery;
    }

    // ---- 运营素材目录与检索 ----

    public async Task<MaterialBrowseResultDto> BrowseMaterialsAsync(
        string? path = null,
        string? source = null,
        string? formatCategory = null,
        string? businessLane = null,
        int page = 1,
        int pageSize = 40,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/materials/browse",
            ("path", path),
            ("source", source is null or "all" ? null : source),
            ("format_category", formatCategory is null or "all" ? null : formatCategory),
            ("business_lane", businessLane is null or "all" ? null : businessLane),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<MaterialBrowseResultDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/materials/browse", cancellationToken: ct, timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return resp.Data ?? new MaterialBrowseResultDto();
    }

    public async Task<SystemSearchResultDto> SearchSystemAssetsAsync(
        string? q = null,
        string? source = null,
        string? formatCategory = null,
        string? businessLane = null,
        int page = 1,
        int pageSize = 40,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/system-search",
            ("q", q),
            ("source", source is null or "all" ? null : source),
            ("format_category", formatCategory is null or "all" ? null : formatCategory),
            ("business_lane", businessLane is null or "all" ? null : businessLane),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<SystemSearchResultDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/system-search", cancellationToken: ct, timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return resp.Data ?? new SystemSearchResultDto();
    }

    public async Task<MediaDeliveryInfoDto> DownloadSystemAssetAsync(long assetId, CancellationToken ct = default)
    {
        if (_mediaDelivery.LanEnabled)
        {
            return await _mediaDelivery.ResolveMediaAccessAsync(new MediaAccessRequestDto
            {
                ResourceKind = "asset",
                ResourceId = assetId.ToString(),
                Purpose = "download",
                Rendition = "original"
            }, ct).ConfigureAwait(false);
        }

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<MediaDeliveryInfoDto>>(
            HttpMethod.Get,
            $"/v1/asset-workbench/system-assets/{assetId}/download",
            "/v1/asset-workbench/system-assets/{asset_id}/download",
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return resp.Data ?? new MediaDeliveryInfoDto();
    }

    public async Task<MediaDeliveryInfoDto> PreviewSystemAssetAsync(long assetId, string rendition = "preview", CancellationToken ct = default)
    {
        if (_mediaDelivery.LanEnabled)
        {
            return await _mediaDelivery.ResolveMediaPreviewAsync("asset", assetId.ToString(), rendition, ct: ct).ConfigureAwait(false);
        }

        var url = YongboHttpTransport.BuildQuery(
            $"/v1/asset-workbench/system-assets/{assetId}/preview",
            ("rendition", rendition == "thumbnail" ? "thumbnail" : null));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<MediaDeliveryInfoDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/system-assets/{asset_id}/preview", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new MediaDeliveryInfoDto();
    }

    public async Task<MediaDeliveryInfoDto> DownloadExternalAssetAsync(string resourceId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<MediaDeliveryInfoDto>>(
            HttpMethod.Get,
            $"/v1/assets/{Uri.EscapeDataString(resourceId)}/download",
            "/v1/assets/{id}/download",
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return resp.Data ?? new MediaDeliveryInfoDto();
    }

    public async Task<MediaDeliveryInfoDto> PreviewExternalAssetAsync(string resourceId, string rendition = "thumbnail", CancellationToken ct = default)
    {
        if (_mediaDelivery.LanEnabled)
        {
            try
            {
                return await _mediaDelivery.ResolveMediaPreviewAsync("asset", resourceId, rendition, ct: ct).ConfigureAwait(false);
            }
            catch { }
        }

        var url = YongboHttpTransport.BuildQuery(
            $"/v1/assets/{Uri.EscapeDataString(resourceId)}/preview",
            ("rendition", rendition == "thumbnail" ? "thumbnail" : null));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<MediaDeliveryInfoDto>>(
            HttpMethod.Get, url, "/v1/assets/{id}/preview", cancellationToken: ct, timeout: TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        return resp.Data ?? new MediaDeliveryInfoDto();
    }

    // ---- 客户端发布素材库 ----

    public async Task<ClientMaterialSearchResultDto> SearchClientMaterialsAsync(
        string? q = null,
        string? sku = null,
        string? creator = null,
        bool admin = false,
        int page = 1,
        int pageSize = 40,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/client-materials/search",
            ("q", q),
            ("sku", sku),
            ("creator", creator),
            ("admin", admin ? "1" : null),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ClientMaterialSearchResultDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/client-materials/search", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new ClientMaterialSearchResultDto();
    }

    public async Task<ClientMaterialRowDto?> CreateClientMaterialAsync(object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ClientMaterialRowDto>>(
            HttpMethod.Post, "/v1/asset-workbench/client-materials", "/v1/asset-workbench/client-materials", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<ClientMaterialRowDto?> UpdateClientMaterialAsync(long materialId, object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ClientMaterialRowDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/client-materials/{materialId}", "/v1/asset-workbench/client-materials/{id}", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task DeleteClientMaterialAsync(long materialId, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Delete, $"/v1/asset-workbench/client-materials/{materialId}", "/v1/asset-workbench/client-materials/{id}", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<ClientMaterialBatchUpdateResultDto?> BatchUpdateClientMaterialsAsync(object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<ClientMaterialBatchUpdateResultDto>>(
            HttpMethod.Post, "/v1/asset-workbench/client-materials/batch-update", "/v1/asset-workbench/client-materials/batch-update",
            payload, cancellationToken: ct, timeout: TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<MediaDeliveryInfoDto> DownloadClientMaterialAsync(long materialId, CancellationToken ct = default)
    {
        if (_mediaDelivery.LanEnabled)
        {
            return await _mediaDelivery.ResolveMediaAccessAsync(new MediaAccessRequestDto
            {
                ResourceKind = "client_material",
                ResourceId = materialId.ToString(),
                Purpose = "download",
                Rendition = "original"
            }, ct).ConfigureAwait(false);
        }

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<MediaDeliveryInfoDto>>(
            HttpMethod.Get,
            $"/v1/asset-workbench/client-materials/{materialId}/download",
            "/v1/asset-workbench/client-materials/{id}/download",
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return resp.Data ?? new MediaDeliveryInfoDto();
    }

    public async Task<MediaDeliveryInfoDto> PreviewClientMaterialAsync(long materialId, string rendition = "thumbnail", CancellationToken ct = default)
    {
        if (_mediaDelivery.LanEnabled)
        {
            try
            {
                return await _mediaDelivery.ResolveMediaPreviewAsync("client_material", materialId.ToString(), rendition, ct: ct).ConfigureAwait(false);
            }
            catch { }
        }

        var url = YongboHttpTransport.BuildQuery(
            $"/v1/asset-workbench/client-materials/{materialId}/preview",
            ("rendition", rendition == "thumbnail" ? "thumbnail" : null));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<MediaDeliveryInfoDto>>(
            HttpMethod.Get,
            url,
            "/v1/asset-workbench/client-materials/{id}/preview",
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        return resp.Data ?? new MediaDeliveryInfoDto();
    }

    // ---- 异步批量任务 ----

    public async Task<WorkbenchBatchJobListDto> ListBatchJobsAsync(string? status = null, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/batch-jobs",
            ("status", status),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchBatchJobListDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/batch-jobs", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new WorkbenchBatchJobListDto();
    }

    public async Task<WorkbenchBatchJobDto?> GetBatchJobAsync(string jobId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchBatchJobDto>>(
            HttpMethod.Get, $"/v1/asset-workbench/batch-jobs/{Uri.EscapeDataString(jobId)}", "/v1/asset-workbench/batch-jobs/{job_id}", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }
}
