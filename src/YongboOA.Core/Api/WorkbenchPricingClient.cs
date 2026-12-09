using System.Net.Http;

namespace YongboOA.Core.Api;

/// <summary>
/// 计价规则与批量重算客户端：
/// 覆盖难度等级、单价矩阵、扣款规则、福利补贴、促销加价券 5 类规则的 CRUD + supersede 版本替代，
/// 以及 reprice-batch/preview + confirm 两步安全重算与单项质检/重算/作废。
/// </summary>
public sealed class WorkbenchPricingClient
{
    private readonly YongboHttpTransport _transport;

    public WorkbenchPricingClient(YongboHttpTransport transport) => _transport = transport;

    // ---- 难度等级 ----

    public async Task<List<DifficultyClassDto>> ListDifficultyClassesAsync(bool admin = false, CancellationToken ct = default)
    {
        var path = admin ? "/v1/asset-workbench/difficulty-classes/admin" : "/v1/asset-workbench/difficulty-classes";
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<List<DifficultyClassDto>>>(
            HttpMethod.Get, path, path, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? [];
    }

    public async Task<DifficultyClassDto?> CreateDifficultyClassAsync(
        string code, string name, decimal coefficient, string? description = null, int sortOrder = 0, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<DifficultyClassDto>>(
            HttpMethod.Post, "/v1/asset-workbench/difficulty-classes", "/v1/asset-workbench/difficulty-classes",
            new { code, name, difficulty_coefficient = coefficient, description, enabled = true, sort_order = sortOrder },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<DifficultyClassDto?> UpdateDifficultyClassAsync(
        string code, string? name = null, decimal? coefficient = null, bool? enabled = null, string? description = null, int? sortOrder = null, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<DifficultyClassDto>>(
            HttpMethod.Patch,
            $"/v1/asset-workbench/difficulty-classes/{Uri.EscapeDataString(code)}",
            "/v1/asset-workbench/difficulty-classes/{code}",
            new { name, difficulty_coefficient = coefficient, enabled, description, sort_order = sortOrder },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 单价矩阵 ----

    public async Task<ApiPagedEnvelope<PriceMatrixRowDto>> ListPriceMatrixAsync(int page = 1, int pageSize = 100, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/price-matrix", ("page", page.ToString()), ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<PriceMatrixRowDto>>(HttpMethod.Get, url, "/v1/asset-workbench/price-matrix", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<PriceMatrixRowDto?> CreatePriceMatrixAsync(object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<PriceMatrixRowDto>>(
            HttpMethod.Post, "/v1/asset-workbench/price-matrix", "/v1/asset-workbench/price-matrix", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<PriceMatrixRowDto?> SetPriceMatrixEnabledAsync(long ruleId, bool enabled, string? reason = null, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<PriceMatrixRowDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/price-matrix/{ruleId}", "/v1/asset-workbench/price-matrix/{id}",
            new { enabled, reason }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<PriceMatrixRowDto?> SupersedePriceMatrixAsync(long ruleId, object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<PriceMatrixRowDto>>(
            HttpMethod.Post, $"/v1/asset-workbench/price-matrix/{ruleId}/supersede", "/v1/asset-workbench/price-matrix/{id}/supersede",
            payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 扣款规则 ----

    public async Task<ApiPagedEnvelope<DeductionRuleRowDto>> ListDeductionRulesAsync(int page = 1, int pageSize = 100, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/deduction-rules", ("page", page.ToString()), ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<DeductionRuleRowDto>>(HttpMethod.Get, url, "/v1/asset-workbench/deduction-rules", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<DeductionRuleRowDto?> CreateDeductionRuleAsync(object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<DeductionRuleRowDto>>(
            HttpMethod.Post, "/v1/asset-workbench/deduction-rules", "/v1/asset-workbench/deduction-rules", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<DeductionRuleRowDto?> SetDeductionRuleEnabledAsync(long ruleId, bool enabled, string? reason = null, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<DeductionRuleRowDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/deduction-rules/{ruleId}", "/v1/asset-workbench/deduction-rules/{id}",
            new { enabled, reason }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<DeductionRuleRowDto?> SupersedeDeductionRuleAsync(long ruleId, object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<DeductionRuleRowDto>>(
            HttpMethod.Post, $"/v1/asset-workbench/deduction-rules/{ruleId}/supersede", "/v1/asset-workbench/deduction-rules/{id}/supersede",
            payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 福利补贴规则 ----

    public async Task<ApiPagedEnvelope<WelfareRuleRowDto>> ListWelfareRulesAsync(int page = 1, int pageSize = 100, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/welfare-rules", ("page", page.ToString()), ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<WelfareRuleRowDto>>(HttpMethod.Get, url, "/v1/asset-workbench/welfare-rules", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<WelfareRuleRowDto?> CreateWelfareRuleAsync(object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WelfareRuleRowDto>>(
            HttpMethod.Post, "/v1/asset-workbench/welfare-rules", "/v1/asset-workbench/welfare-rules", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<WelfareRuleRowDto?> SetWelfareRuleEnabledAsync(long ruleId, bool enabled, string? reason = null, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WelfareRuleRowDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/welfare-rules/{ruleId}", "/v1/asset-workbench/welfare-rules/{id}",
            new { enabled, reason }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<WelfareRuleRowDto?> SupersedeWelfareRuleAsync(long ruleId, object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WelfareRuleRowDto>>(
            HttpMethod.Post, $"/v1/asset-workbench/welfare-rules/{ruleId}/supersede", "/v1/asset-workbench/welfare-rules/{id}/supersede",
            payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 促销加价券 ----

    public async Task<ApiPagedEnvelope<PromoCouponRowDto>> ListPromoCouponsAsync(int page = 1, int pageSize = 100, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery("/v1/asset-workbench/promo-coupons", ("page", page.ToString()), ("page_size", pageSize.ToString()));
        return await _transport.SendJsonAsync<ApiPagedEnvelope<PromoCouponRowDto>>(HttpMethod.Get, url, "/v1/asset-workbench/promo-coupons", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<PromoCouponRowDto?> CreatePromoCouponAsync(object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<PromoCouponRowDto>>(
            HttpMethod.Post, "/v1/asset-workbench/promo-coupons", "/v1/asset-workbench/promo-coupons", payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<PromoCouponRowDto?> SetPromoCouponEnabledAsync(long ruleId, bool enabled, string? reason = null, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<PromoCouponRowDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/promo-coupons/{ruleId}", "/v1/asset-workbench/promo-coupons/{id}",
            new { enabled, reason }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<PromoCouponRowDto?> SupersedePromoCouponAsync(long ruleId, object payload, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<PromoCouponRowDto>>(
            HttpMethod.Post, $"/v1/asset-workbench/promo-coupons/{ruleId}/supersede", "/v1/asset-workbench/promo-coupons/{id}/supersede",
            payload, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    // ---- 批量重算（Preview + Confirm 两步安全流）与单项操作 ----

    public async Task<BatchRepricePreviewDto?> PreviewBatchRepriceAsync(BatchRepriceScopeDto scope, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<BatchRepricePreviewDto>>(
            HttpMethod.Post,
            "/v1/asset-workbench/items/reprice-batch/preview",
            "/v1/asset-workbench/items/reprice-batch/preview",
            scope,
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<BatchRepriceResultDto?> ConfirmBatchRepriceAsync(BatchRepriceScopeDto scope, string previewToken, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<BatchRepriceResultDto>>(
            HttpMethod.Post,
            "/v1/asset-workbench/items/reprice-batch/confirm",
            "/v1/asset-workbench/items/reprice-batch/confirm",
            new
            {
                rule_id = scope.RuleId,
                business_month = scope.BusinessMonth,
                payee_user_id = scope.PayeeUserId,
                submitted_from = scope.SubmittedFrom,
                submitted_to = scope.SubmittedTo,
                include_priced = scope.IncludePriced,
                preview_token = previewToken
            },
            cancellationToken: ct,
            timeout: TimeSpan.FromSeconds(120)).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<WorkbenchSubmissionItemRowDto?> RepriceItemAsync(long itemId, string reason = "", CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchSubmissionItemRowDto>>(
            HttpMethod.Post, $"/v1/asset-workbench/items/{itemId}/reprice", "/v1/asset-workbench/items/{id}/reprice",
            new { reason }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<WorkbenchSubmissionItemRowDto?> UpdateItemQcAsync(long itemId, string qcStatus, string? reason = null, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchSubmissionItemRowDto>>(
            HttpMethod.Patch, $"/v1/asset-workbench/items/{itemId}/qc", "/v1/asset-workbench/items/{id}/qc",
            new { qc_status = qcStatus, reason }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<WorkbenchSubmissionItemRowDto?> VoidItemAsync(long itemId, string reason, CancellationToken ct = default)
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<WorkbenchSubmissionItemRowDto>>(
            HttpMethod.Post, $"/v1/asset-workbench/items/{itemId}/void", "/v1/asset-workbench/items/{id}/void",
            new { reason }, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }
}
