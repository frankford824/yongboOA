using System.Net.Http;

namespace YongboOA.Core.Api;

/// <summary>OA 费用申请、审批、流程预览、模板管理与财务授权客户端（/oa-api/finance/*）。</summary>
public sealed class FinanceClient
{
    private readonly YongboHttpTransport _transport;

    public FinanceClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<OaFinanceTemplatesResponseDto?> ListTemplatesAsync(bool includeDrafts = false, CancellationToken ct = default)
    {
        var url = includeDrafts ? "/oa-api/finance/templates?draft=1" : "/oa-api/finance/templates";
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceTemplatesResponseDto>>(
            HttpMethod.Get, url, "/oa-api/finance/templates", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceTemplateDto?> SaveTemplateAsync(
        OaFinanceSaveTemplateRequestDto request,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrWhiteSpace(request.Id) ? Guid.NewGuid().ToString() : request.Id;
        request.Id = id;
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceTemplateDto>>(
            HttpMethod.Put,
            $"/oa-api/finance/templates/{Uri.EscapeDataString(id)}",
            "/oa-api/finance/templates/{id}",
            request,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceDocumentsPageDto> ListDocumentsAsync(
        string queue = "todo",
        int page = 1,
        int size = 20,
        string? q = null,
        string? state = null,
        string? type = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/finance/documents",
            ("queue", queue),
            ("page", page.ToString()),
            ("size", size.ToString()),
            ("q", q),
            ("state", state),
            ("type", type));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentsPageDto>>(
            HttpMethod.Get, url, "/oa-api/finance/documents", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaFinanceDocumentsPageDto();
    }

    public async Task<OaFinanceDocumentDto?> GetDocumentAsync(string documentId, bool reveal = false, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            $"/oa-api/finance/documents/{Uri.EscapeDataString(documentId)}",
            ("reveal", reveal ? "1" : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentDto>>(
            HttpMethod.Get, url, "/oa-api/finance/documents/{id}", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinancePreviewRouteResponseDto?> PreviewRouteAsync(
        string templateId,
        long amountCents,
        string? documentId = null,
        CancellationToken ct = default)
    {
        var body = new OaFinancePreviewRouteRequestDto
        {
            TemplateId = templateId,
            AmountCents = amountCents,
            DocumentId = documentId
        };
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinancePreviewRouteResponseDto>>(
            HttpMethod.Post,
            "/oa-api/finance/documents/preview-route",
            "/oa-api/finance/documents/preview-route",
            body,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceDocumentDto?> SubmitDocumentAsync(
        OaFinanceSubmitDocumentRequestDto request,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentDto>>(
            HttpMethod.Post,
            "/oa-api/finance/documents",
            "/oa-api/finance/documents",
            request,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceDocumentDto?> ResubmitDocumentAsync(
        string documentId,
        OaFinanceSubmitDocumentRequestDto request,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentDto>>(
            HttpMethod.Post,
            $"/oa-api/finance/documents/{Uri.EscapeDataString(documentId)}/resubmit",
            "/oa-api/finance/documents/{id}/resubmit",
            request,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceDocumentDto?> DecideDocumentAsync(
        string documentId,
        OaFinanceDecisionRequestDto request,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentDto>>(
            HttpMethod.Post,
            $"/oa-api/finance/documents/{Uri.EscapeDataString(documentId)}/decision",
            "/oa-api/finance/documents/{id}/{operation}",
            request,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceDocumentDto?> WithdrawDocumentAsync(
        string documentId,
        int version,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentDto>>(
            HttpMethod.Post,
            $"/oa-api/finance/documents/{Uri.EscapeDataString(documentId)}/withdraw",
            "/oa-api/finance/documents/{id}/withdraw",
            new { version },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceDocumentDto?> VoidDocumentAsync(
        string documentId,
        int version,
        string reason,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentDto>>(
            HttpMethod.Post,
            $"/oa-api/finance/documents/{Uri.EscapeDataString(documentId)}/void",
            "/oa-api/finance/documents/{id}/void",
            new { version, reason },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<List<OaFinanceLinkedOrderDto>> LookupOrdersAsync(IEnumerable<string> numbers, CancellationToken ct = default)
    {
        const string path = "/oa-api/orders/lookup-batch";
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderLookupResult>>(
            HttpMethod.Post, path, path, new { online_order_nos = numbers.ToArray() }, cancellationToken: ct).ConfigureAwait(false);
        return response.Data?.Items ?? [];
    }

    public async Task<List<OaFinanceCategoryGroupDto>> GetCategoriesAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceCategoriesResponseDto>>(
            HttpMethod.Get,
            "/oa-api/finance/categories",
            "/oa-api/finance/categories",
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data?.Groups ?? [];
    }

    public async Task<OaFinanceDocumentCountsDto> GetDocumentCountsAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentCountsDto>>(
            HttpMethod.Get,
            "/oa-api/finance/documents/counts",
            "/oa-api/finance/documents/counts",
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaFinanceDocumentCountsDto();
    }

    public async Task<System.Text.Json.JsonElement?> GetReportSummaryAsync(
        string fromDate,
        string toDate,
        string? state = null,
        string? shopId = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/finance/reports/summary",
            ("from", fromDate),
            ("to", toDate),
            ("state", state),
            ("shop_id", shopId));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<System.Text.Json.JsonElement>>(
            HttpMethod.Get, url, "/oa-api/finance/reports/summary", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceDownloadedFile> ExportReportXlsxAsync(
        string fromDate,
        string toDate,
        string? state = null,
        string? shopId = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/finance/reports/export",
            ("from", fromDate),
            ("to", toDate),
            ("state", state),
            ("shop_id", shopId),
            ("format", "xlsx"));
        using var resp = await _transport.SendRawAsync(
            HttpMethod.Get,
            url,
            "/oa-api/finance/reports/export",
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(45)).ConfigureAwait(false);
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var ctHeader = resp.Content.Headers.ContentType?.MediaType ?? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        var cdName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        var fileName = string.IsNullOrWhiteSpace(cdName) ? $"财务审批汇总_{fromDate}_{toDate}.xlsx" : cdName!;
        return new OaFinanceDownloadedFile(bytes, ctHeader, fileName);
    }

    public async Task<OaFinanceDocumentDto?> RecordPaymentAsync(
        string documentId,
        OaFinancePaymentRequestDto request,
        CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceDocumentDto>>(
            HttpMethod.Post,
            $"/oa-api/finance/documents/{Uri.EscapeDataString(documentId)}/payment",
            "/oa-api/finance/documents/{id}/payment",
            request,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceFileUploadDto?> UploadFileAsync(
        string fileName,
        byte[] content,
        string? contentType = null,
        CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        if (!string.IsNullOrWhiteSpace(contentType))
            fileContent.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        form.Add(fileContent, "file", string.IsNullOrWhiteSpace(fileName) ? "attachment.bin" : fileName);

        using var resp = await _transport.SendRawAsync(
            HttpMethod.Post,
            "/oa-api/finance/files",
            "/oa-api/finance/files",
            form,
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(45)).ConfigureAwait(false);
        var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var env = System.Text.Json.JsonSerializer.Deserialize<ApiDataEnvelope<OaFinanceFileUploadDto>>(raw, YongboHttpTransport.JsonOptions);
        return env?.Data;
    }

    public async Task<OaFinanceDownloadedFile> DownloadFileAsync(
        string fileId,
        bool inline = false,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            $"/oa-api/finance/files/{Uri.EscapeDataString(fileId)}",
            ("inline", inline ? "1" : null));

        using var resp = await _transport.SendRawAsync(
            HttpMethod.Get,
            url,
            "/oa-api/finance/files/{id}",
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(45)).ConfigureAwait(false);

        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var ctHeader = resp.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var cdName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        var fileName = string.IsNullOrWhiteSpace(cdName) ? fileId : cdName!;
        return new OaFinanceDownloadedFile(bytes, ctHeader, fileName);
    }

    public async Task<OaFinanceApproverSearchResponseDto> SearchApproversAsync(
        string? q = null,
        List<long>? ids = null,
        long? afterId = null,
        CancellationToken ct = default)
    {
        var body = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(q)) body["q"] = q.Trim();
        if (ids is { Count: > 0 }) body["ids"] = ids;
        if (afterId.HasValue && afterId.Value > 0) body["after_id"] = afterId.Value;

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceApproverSearchResponseDto>>(
            HttpMethod.Post,
            "/oa-api/finance/approvers/search",
            "/oa-api/finance/approvers/search",
            body,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaFinanceApproverSearchResponseDto();
    }

    public async Task<OaFinanceAccountsPageDto> ListAccountsAsync(
        string scope = "self",
        int page = 1,
        string? q = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/finance/accounts",
            ("scope", scope),
            ("page", page.ToString()),
            ("q", q));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceAccountsPageDto>>(
            HttpMethod.Get, url, "/oa-api/finance/accounts", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaFinanceAccountsPageDto();
    }

    public async Task<OaFinanceAccountDto?> SaveAccountAsync(
        OaFinanceSaveAccountRequestDto request,
        string? existingId = null,
        CancellationToken ct = default)
    {
        var isUpdate = !string.IsNullOrWhiteSpace(existingId);
        var url = isUpdate
            ? $"/oa-api/finance/accounts/{Uri.EscapeDataString(existingId!)}"
            : "/oa-api/finance/accounts";
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceAccountDto>>(
            isUpdate ? HttpMethod.Put : HttpMethod.Post,
            url,
            isUpdate ? "/oa-api/finance/accounts/{id}" : "/oa-api/finance/accounts",
            request,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<OaFinanceAccountDto?> UseAccountAsync(string accountId, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceAccountDto>>(
            HttpMethod.Post,
            $"/oa-api/finance/accounts/{Uri.EscapeDataString(accountId)}/use",
            "/oa-api/finance/accounts/{id}/use",
            new { },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task RetireAccountAsync(string accountId, int version, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            $"/oa-api/finance/accounts/{Uri.EscapeDataString(accountId)}/retire",
            "/oa-api/finance/accounts/{id}/retire",
            new { version },
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<OaFinanceGrantsPageDto> ListGrantsAsync(
        int page = 1,
        int pageSize = 30,
        string? q = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/finance/grants",
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()),
            ("q", q));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceGrantsPageDto>>(
            HttpMethod.Get, url, "/oa-api/finance/grants", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaFinanceGrantsPageDto();
    }

    public async Task SaveFinanceActionGrantAsync(long userId, bool pay, bool report, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Put,
            $"/oa-api/finance/actions/{userId}",
            "/oa-api/finance/actions/{userId}",
            new { pay, report },
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task SaveTemplateDelegateAsync(long userId, string level, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Put,
            $"/oa-api/finance/delegates/{userId}",
            "/oa-api/finance/delegates/{userId}",
            new { level },
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<OaFinanceNotificationsDto?> GetNotificationsAsync(int limit = 20, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/oa-api/finance/notifications", ("limit", limit.ToString()));
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaFinanceNotificationsDto>>(
            HttpMethod.Get, url, "/oa-api/finance/notifications", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task MarkNotificationReadAsync(long notificationId, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            $"/oa-api/finance/notifications/{notificationId}/read",
            "/oa-api/finance/notifications/{id}/read",
            cancellationToken: ct).ConfigureAwait(false);
    }
}

/// <summary>OA 人员花名册与组织架构客户端（/oa-api/people/* + /v1/org/options）。</summary>
public sealed partial class PeopleClient
{
    private readonly YongboHttpTransport _transport;

    public PeopleClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<OrgOptionsDto?> GetOrgOptionsAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OrgOptionsDto>>(
            HttpMethod.Get, "/v1/org/options", "/v1/org/options", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }


}

/// <summary>SKU 成本维护与工作台计件结算客户端。</summary>
public sealed class CostAndSettlementClient
{
    private readonly YongboHttpTransport _transport;

    public CostAndSettlementClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<SkuCostMaintenancePageDto> ListSkuCostsAsync(
        string reviewState = "pending",
        string? keyword = null,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/cost-management/sku-costs",
            ("review_state", reviewState),
            ("keyword", keyword),
            ("page_size", pageSize.ToString()));

        return await _transport.SendJsonAsync<SkuCostMaintenancePageDto>(
            HttpMethod.Get, url, "/v1/cost-management/sku-costs", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<WorkbenchMySettlementDto?> GetMySettlementAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchMySettlementDto>>(
            HttpMethod.Get, "/v1/asset-workbench/settlement/my", "/v1/asset-workbench/settlement/my", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<ApiPagedEnvelope<WorkbenchSettlementBatchDto>> ListSettlementBatchesAsync(
        string? businessMonth = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/asset-workbench/settlement/batches",
            ("business_month", businessMonth),
            ("page", page.ToString()),
            ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<WorkbenchSettlementBatchDto>>(
            HttpMethod.Get, url, "/v1/asset-workbench/settlement/batches", cancellationToken: ct).ConfigureAwait(false);
    }
}

/// <summary>经营看板与 OA 订单分析客户端（/oa-api/orders/*）。</summary>
public sealed class DashboardClient
{
    private readonly YongboHttpTransport _transport;

    public DashboardClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<OaOrderResultDto<OaShopDto>> ListShopsAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<OaShopDto>>>(
            HttpMethod.Get, "/oa-api/orders/shops", "/oa-api/orders/shops", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<OaShopDto>();
    }

    public async Task<OaOrderResultDto<OaOrderSummaryRowDto>> GetOrderSummaryAsync(
        string fromDate,
        string toDate,
        string? shopId = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/orders/summary",
            ("from", fromDate),
            ("to", toDate),
            ("shop_id", shopId));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<OaOrderSummaryRowDto>>>(
            HttpMethod.Get, url, "/oa-api/orders/summary", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<OaOrderSummaryRowDto>();
    }

    public async Task<OaOrderResultDto<OaOrderDetailRowDto>> ListOrderDetailsAsync(
        string fromDate,
        string toDate,
        string? shopId = null,
        string? onlineOrderNo = null,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/orders/detail",
            ("from", fromDate),
            ("to", toDate),
            ("shop_id", shopId),
            ("online_order_no", onlineOrderNo),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<OaOrderDetailRowDto>>>(
            HttpMethod.Get, url, "/oa-api/orders/detail", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<OaOrderDetailRowDto>();
    }

    public async Task<OaOrderResultDto<OaOrderHistoricalLine>> ListOrderLines(
        string from, string to, string shop, string onlineOrderNo, int offset, CancellationToken ct)
    {
        var url = YongboHttpTransport.BuildQuery("/oa-api/orders/order-lines",
            ("from", from), ("to", to), ("shop_id", shop), ("online_order_no", onlineOrderNo), ("offset", offset.ToString()));
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<OaOrderHistoricalLine>>>(
            HttpMethod.Get, url, "/oa-api/orders/order-lines", cancellationToken: ct).ConfigureAwait(false);
        return response.Data ?? new();
    }

    public async Task<OaOrderResultDto<OaOrderLedgerRowDto>> ListOrderLedgerAsync(
        string fromDate,
        string toDate,
        string? shopId = null,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/orders/ledger",
            ("from", fromDate),
            ("to", toDate),
            ("shop_id", shopId),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<OaOrderLedgerRowDto>>>(
            HttpMethod.Get, url, "/oa-api/orders/ledger", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<OaOrderLedgerRowDto>();
    }

    public async Task<OaOrderResultDto<OaOrderProductRowDto>> ListOrderProductsAsync(
        string fromDate,
        string toDate,
        string? shopId = null,
        string? sku = null,
        string? product = null,
        int offset = 0,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/orders/products",
            ("from", fromDate),
            ("to", toDate),
            ("shop_id", shopId),
            ("sku", sku),
            ("product", product),
            ("offset", offset > 0 ? offset.ToString() : null));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<OaOrderProductRowDto>>>(
            HttpMethod.Get, url, "/oa-api/orders/products", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<OaOrderProductRowDto>();
    }

    public async Task<OaOrderResultDto<OaOrderRankingRowDto>> ListOrderRankingsAsync(
        string fromDate,
        string toDate,
        string? shopId = null,
        string group = "shop",
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/oa-api/orders/rankings",
            ("from", fromDate),
            ("to", toDate),
            ("shop_id", shopId),
            ("group", group));

        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<OaOrderResultDto<OaOrderRankingRowDto>>>(
            HttpMethod.Get, url, "/oa-api/orders/rankings", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? new OaOrderResultDto<OaOrderRankingRowDto>();
    }

    public async Task<System.Text.Json.JsonElement?> GetDataAlertsRawAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<System.Text.Json.JsonElement>>(
            HttpMethod.Get, "/oa-api/data-alerts", "/oa-api/data-alerts", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }
}

/// <summary>主站通知、资产工作台通知与全局搜索客户端。</summary>
public sealed class NotificationAndSearchClient
{
    private readonly YongboHttpTransport _transport;

    public NotificationAndSearchClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<ApiCursorEnvelope<MainNotificationDto>> ListMainNotificationsAsync(
        int limit = 20,
        string? cursor = null,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/me/notifications",
            ("limit", limit.ToString()),
            ("cursor", cursor));

        return await _transport.SendJsonAsync<ApiCursorEnvelope<MainNotificationDto>>(
            HttpMethod.Get, url, "/v1/me/notifications", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<int> GetUnreadCountAsync(CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<UnreadCountDto>>(
            HttpMethod.Get, "/v1/me/notifications/unread-count", "/v1/me/notifications/unread-count", cancellationToken: ct).ConfigureAwait(false);
        return resp.Data?.UnreadCount ?? 0;
    }

    public async Task MarkMainNotificationReadAsync(long notificationId, CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            $"/v1/me/notifications/{notificationId}/read",
            "/v1/me/notifications/{id}/read",
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task MarkAllMainNotificationsReadAsync(CancellationToken ct = default)
    {
        await _transport.SendNoContentAsync(
            HttpMethod.Post,
            "/v1/me/notifications/read-all",
            "/v1/me/notifications/read-all",
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<GlobalSearchResponseDto> GlobalSearchAsync(
        string query,
        string scope = "all",
        int limit = 15,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            "/v1/search",
            ("q", query),
            ("scope", scope),
            ("limit", limit.ToString()));

        return await _transport.SendJsonAsync<GlobalSearchResponseDto>(
            HttpMethod.Get, url, "/v1/search", cancellationToken: ct).ConfigureAwait(false);
    }
}
