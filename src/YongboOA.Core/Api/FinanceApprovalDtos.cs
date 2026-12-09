using System.Text.Json;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

// =========================================================================
// 飞书 / 企微风格审批中心 — 完整财务审批 DTO 契约（直连 /oa-api/finance/*）
// =========================================================================

public sealed partial class OaFinanceTemplateDto
{
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("published")] public bool? Published { get; set; }
    [JsonPropertyName("evidence")] public string? Evidence { get; set; }
    [JsonPropertyName("channels")] public List<string>? Channels { get; set; }
    [JsonPropertyName("fields")] public List<string>? Fields { get; set; }
    [JsonPropertyName("required")] public List<string>? Required { get; set; }
    [JsonPropertyName("field_definitions")] public List<OaFinanceFieldDefDto>? FieldDefinitions { get; set; }
    [JsonPropertyName("nodes")] public List<string>? Nodes { get; set; }
    [JsonPropertyName("approval_nodes")] public List<OaFinanceApprovalNodeDefDto>? ApprovalNodes { get; set; }
    [JsonPropertyName("amount_rules")] public List<OaFinanceAmountRuleDto>? AmountRules { get; set; }
    [JsonPropertyName("threshold_cents")] public long ThresholdCents { get; set; }
    [JsonPropertyName("extra")] public string? Extra { get; set; }
    [JsonPropertyName("cc_after_approval")] public List<long>? CcAfterApproval { get; set; }
    [JsonPropertyName("cc_after_payment")] public List<long>? CcAfterPayment { get; set; }
    [JsonPropertyName("order_link_mode")] public string? OrderLinkMode { get; set; } // "none" | "optional" | "required"
    [JsonPropertyName("default_l1_category")] public string? DefaultL1Category { get; set; }
    [JsonPropertyName("default_l2_category")] public string? DefaultL2Category { get; set; }
    [JsonPropertyName("updated_at")] public string? UpdatedAt { get; set; }

    /// <summary>获取该模板绑定的默认财务核算科目（业务场景 → 财务科目映射）。</summary>
    public (string Level1, string Level2) ResolveDefaultCategory() =>
        FinanceTaxonomy.ResolveTemplateDefault(Name, DefaultL1Category, DefaultL2Category);

    [JsonIgnore]
    public string EffectiveOrderLinkMode
    {
        get
        {
            var raw = (OrderLinkMode ?? "").Trim().ToLowerInvariant();
            if (raw is "none" or "optional" or "required") return raw;

            // 兼容尚未新增 order_link_mode 列的后端：若表单字段包含「关联订单号 / 订单号」则自动识别
            var defs = GetEffectiveFieldDefinitions();
            var orderField = defs.FirstOrDefault(f =>
                string.Equals(f.Name, "关联订单号", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(f.Name, "订单号", StringComparison.OrdinalIgnoreCase));
            if (orderField != null)
                return orderField.Required ? "required" : "optional";

            // 对运营补单、代发、售后类模板默认提供可选订单号匹配
            var n = Name ?? "";
            if (n.Contains("运营", StringComparison.Ordinal) ||
                n.Contains("补单", StringComparison.Ordinal) ||
                n.Contains("刷单", StringComparison.Ordinal) ||
                n.Contains("代发", StringComparison.Ordinal) ||
                n.Contains("售后", StringComparison.Ordinal) ||
                n.Contains("退赔", StringComparison.Ordinal))
                return "optional";

            return "none";
        }
    }

    [JsonIgnore]
    public bool IsReimbursement =>
        string.Equals(Type, "报销", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Type, "reimbursement", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string NormalizedType => IsReimbursement ? "报销" : "付款";

    [JsonIgnore]
    public bool IsPublished =>
        Published == true ||
        string.Equals(Status, "published", StringComparison.OrdinalIgnoreCase) ||
        (Published == null && string.IsNullOrWhiteSpace(Status) && Version > 0);

    /// <summary>统一返回表单字段定义列表（兼容旧版 fields + required 与新版 field_definitions）。</summary>
    public List<OaFinanceFieldDefDto> GetEffectiveFieldDefinitions()
    {
        if (FieldDefinitions is { Count: > 0 })
            return FieldDefinitions;

        var reqSet = new HashSet<string>(Required ?? [], StringComparer.OrdinalIgnoreCase);
        return (Fields ?? [])
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => new OaFinanceFieldDefDto { Name = f, Type = "text", Required = reqSet.Contains(f) })
            .ToList();
    }

    /// <summary>统一返回审批节点定义列表（兼容旧版 nodes 与新版 approval_nodes）。</summary>
    public List<OaFinanceApprovalNodeDefDto> GetEffectiveApprovalNodes()
    {
        if (ApprovalNodes is { Count: > 0 })
            return ApprovalNodes;

        return (Nodes ?? [])
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select((n, idx) => new OaFinanceApprovalNodeDefDto
            {
                Name = n == "manager" ? "直属主管审批" : $"第 {idx + 1} 级审批",
                Mode = "AND",
                Approvers = [n]
            })
            .ToList();
    }
}

public sealed class OaFinanceFieldDefDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "text"; // text | textarea | number | date | select
    [JsonPropertyName("required")] public bool Required { get; set; }
    [JsonPropertyName("options")] public List<string>? Options { get; set; }
    [JsonPropertyName("placeholder")] public string? Placeholder { get; set; }
}

public sealed class OaFinanceApprovalNodeDefDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("mode")] public string Mode { get; set; } = "AND"; // AND (会签) | OR (或签)
    [JsonPropertyName("approvers")] public List<string> Approvers { get; set; } = []; // "manager" or "fixed:<userId>"
}

public sealed class OaFinanceAmountRuleDto
{
    [JsonPropertyName("min_cents")] public long MinCents { get; set; }
    [JsonPropertyName("max_cents")] public long? MaxCents { get; set; }
    [JsonPropertyName("approvers")] public List<string> Approvers { get; set; } = [];
    [JsonPropertyName("mode")] public string? Mode { get; set; }
}

public sealed class OaFinanceSaveTemplateRequestDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "报销"; // "报销" | "付款"
    [JsonPropertyName("channels")] public List<string> Channels { get; set; } = [];
    [JsonPropertyName("evidence")] public string Evidence { get; set; } = "";
    [JsonPropertyName("fields")] public List<string> Fields { get; set; } = [];
    [JsonPropertyName("required")] public List<string> Required { get; set; } = [];
    [JsonPropertyName("field_definitions")] public List<OaFinanceFieldDefDto> FieldDefinitions { get; set; } = [];
    [JsonPropertyName("nodes")] public List<string> Nodes { get; set; } = [];
    [JsonPropertyName("approval_nodes")] public List<OaFinanceApprovalNodeDefDto>? ApprovalNodes { get; set; }
    [JsonPropertyName("amount_rules")] public List<OaFinanceAmountRuleDto>? AmountRules { get; set; }
    [JsonPropertyName("threshold_cents")] public long ThresholdCents { get; set; }
    [JsonPropertyName("extra")] public string Extra { get; set; } = "";
    [JsonPropertyName("cc_after_approval")] public List<long>? CcAfterApproval { get; set; }
    [JsonPropertyName("cc_after_payment")] public List<long>? CcAfterPayment { get; set; }
    [JsonPropertyName("order_link_mode")] public string? OrderLinkMode { get; set; }
    [JsonPropertyName("default_l1_category")] public string? DefaultL1Category { get; set; }
    [JsonPropertyName("default_l2_category")] public string? DefaultL2Category { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("publish")] public bool Publish { get; set; }
}

public sealed class OaFinanceLinkedOrderDupDocDto
{
    [JsonPropertyName("document_id")] public string? DocumentId { get; set; }
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("amount_cents")] public long AmountCents { get; set; }
    [JsonPropertyName("creator_name")] public string? CreatorName { get; set; }
    [JsonPropertyName("created_at")] public string? CreatedAt { get; set; }

    [JsonIgnore]
    public string? EffectiveId => !string.IsNullOrWhiteSpace(DocumentId) ? DocumentId : (string.IsNullOrWhiteSpace(Id) ? null : Id);
}

public sealed class OaFinanceLinkedOrderDto
{
    [JsonPropertyName("online_order_no")] public string OnlineOrderNo { get; set; } = "";
    [JsonPropertyName("order_id")] public string? OrderId { get; set; }
    [JsonPropertyName("shop_id")] public string? ShopId { get; set; }
    [JsonPropertyName("shop_name")] public string? ShopName { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("order_time")] public string? OrderTime { get; set; }
    [JsonPropertyName("order_amount_cents")] public long? OrderAmountCents { get; set; }
    [JsonPropertyName("is_brush")] public bool IsBrush { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("matched")] public bool Matched { get; set; }
    [JsonPropertyName("duplicate_risk")] public bool DuplicateRisk { get; set; }
    [JsonPropertyName("ambiguous")] public bool Ambiguous { get; set; }
    [JsonPropertyName("duplicate_doc_no")] public string? DuplicateDocNo { get; set; }
    [JsonPropertyName("already_linked_documents")] public List<OaFinanceLinkedOrderDupDocDto>? AlreadyLinkedDocuments { get; set; }

    [JsonIgnore]
    public string? EffectiveDuplicateDocNo =>
        AlreadyLinkedDocuments?.Select(x => x.EffectiveId).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
        ?? (string.IsNullOrWhiteSpace(DuplicateDocNo) ? null : DuplicateDocNo);
}

public sealed partial class OaFinanceDocumentDto
{
    [JsonPropertyName("holder")] public string? Holder { get; set; }
    [JsonPropertyName("account")] public string? Account { get; set; }
    [JsonPropertyName("bank")] public string? Bank { get; set; }
    [JsonPropertyName("approved_at")] public string? ApprovedAt { get; set; }
    [JsonPropertyName("files")] public List<string>? Files { get; set; }
    [JsonPropertyName("items")] public List<OaFinanceExpenseItemDto>? Items { get; set; }
    [JsonPropertyName("extra")] public Dictionary<string, JsonElement>? Extra { get; set; }
    [JsonPropertyName("route")] public List<long>? Route { get; set; }
    [JsonPropertyName("route_nodes")] public List<string>? RouteNodes { get; set; }
    [JsonPropertyName("approval_steps")] public List<OaFinanceApprovalStepDto>? ApprovalSteps { get; set; }
    [JsonPropertyName("history")] public List<OaFinanceHistoryEntryDto>? History { get; set; }
    [JsonPropertyName("payment")] public OaFinancePaymentInfoDto? Payment { get; set; }
    [JsonPropertyName("source_reference")] public OaFinanceSourceReferenceDto? SourceReference { get; set; }
    [JsonPropertyName("linked_orders")] public List<OaFinanceLinkedOrderDto>? LinkedOrders { get; set; }
    [JsonPropertyName("l1_category")] public string? L1Category { get; set; }
    [JsonPropertyName("l2_category")] public string? L2Category { get; set; }
    [JsonPropertyName("shop_id")] public string? ShopId { get; set; }
    [JsonPropertyName("site_warehouse")] public string? SiteWarehouse { get; set; }

    /// <summary>解析该审批单最终对应的财务核算科目（优先结构化字段 → 报销明细首行 → extra["归属科目"] → 业务事由智能映射）。</summary>
    public (string Level1, string Level2, bool IsAutoInferred) ResolveAccountingCategory()
    {
        if (!string.IsNullOrWhiteSpace(L2Category) || !string.IsNullOrWhiteSpace(L1Category))
        {
            var (l1, l2) = FinanceTaxonomy.ParseCategoryPath(null, L1Category, L2Category);
            if (!string.IsNullOrWhiteSpace(l2)) return (l1, l2, false);
        }
        if (Items is { Count: > 0 })
        {
            var first = Items[0];
            var (l1, l2) = FinanceTaxonomy.ParseCategoryPath(first.Category, first.L1Category, first.L2Category);
            if (!string.IsNullOrWhiteSpace(l2)) return (l1, l2, false);
        }
        if (Extra != null && Extra.TryGetValue("归属科目", out var catEl))
        {
            var raw = catEl.ValueKind == JsonValueKind.String ? catEl.GetString() : catEl.GetRawText();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var (l1, l2) = FinanceTaxonomy.ParseCategoryPath(raw);
                if (!string.IsNullOrWhiteSpace(l2)) return (l1, l2, false);
            }
        }
        var inferred = FinanceTaxonomy.InferFromBusinessText($"{TemplateName} {Reason}");
        return (inferred.Level1, inferred.Level2, true);
    }

    /// <summary>统一读取单据关联订单（兼容后端独立 linked_orders 字段及 extra 序列化降级存储）。</summary>
    public List<OaFinanceLinkedOrderDto> GetEffectiveLinkedOrders()
    {
        if (LinkedOrders is { Count: > 0 })
            return LinkedOrders;

        if (Extra != null)
        {
            if (Extra.TryGetValue("关联订单明细", out var detailEl))
            {
                try
                {
                    var json = detailEl.ValueKind == JsonValueKind.String ? detailEl.GetString() : detailEl.GetRawText();
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var parsed = JsonSerializer.Deserialize<List<OaFinanceLinkedOrderDto>>(json);
                        if (parsed is { Count: > 0 }) return parsed;
                    }
                }
                catch { }
            }

            if (Extra.TryGetValue("关联订单号", out var nosEl))
            {
                var raw = nosEl.ValueKind == JsonValueKind.String ? (nosEl.GetString() ?? "") : nosEl.ToString();
                var nos = ApprovalTextParser.ExtractOrderNumbers(raw, allowPlainTokens: true);
                if (nos.Count > 0)
                    return nos.Select(no => new OaFinanceLinkedOrderDto { OnlineOrderNo = no, Matched = false }).ToList();
            }
        }

        return [];
    }

    public static string ChannelLabel(string? channel) => (channel ?? "").Trim().ToLowerInvariant() switch
    {
        "bank" => "对公银行转账",
        "person" => "对私银行卡",
        "wallet" => "对私收款平台",
        _ => string.IsNullOrWhiteSpace(channel) ? "未指定" : channel!
    };
}

public sealed class OaFinanceExpenseItemDto
{
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("l1_category")] public string? L1Category { get; set; }
    [JsonPropertyName("l2_category")] public string? L2Category { get; set; }
    [JsonPropertyName("occurred_on")] public string OccurredOn { get; set; } = "";
    [JsonPropertyName("amount_cents")] public long AmountCents { get; set; }
    [JsonPropertyName("tax_cents")] public long TaxCents { get; set; }
    [JsonPropertyName("invoice_no")] public string InvoiceNo { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
}

public sealed class OaFinanceSourceReferenceDto
{
    [JsonPropertyName("kind")] public string? Kind { get; set; }
    [JsonPropertyName("number")] public string? Number { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
}

public sealed class OaFinanceRouteNodeDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("user_id")] public long? UserId { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("department")] public string? Department { get; set; }
    [JsonPropertyName("employee_no")] public JsonElement? EmployeeNo { get; set; }
    [JsonPropertyName("role")] public string? Role { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }

    [JsonIgnore] public string EmployeeNoText => FormatJsonScalar(EmployeeNo);

    internal static string FormatJsonScalar(JsonElement? el)
    {
        if (!el.HasValue || el.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "";
        return el.Value.ValueKind == JsonValueKind.String ? (el.Value.GetString() ?? "") : el.Value.ToString();
    }
}

public sealed class OaFinanceApprovalStepDto
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("mode")] public string? Mode { get; set; } // AND | OR
    [JsonPropertyName("status")] public string? Status { get; set; } // approved | waiting | pending | rejected | returned
    [JsonPropertyName("approver_ids")] public List<long>? ApproverIds { get; set; }
    [JsonPropertyName("approvers")] public List<OaFinanceApproverDto>? Approvers { get; set; }
    [JsonPropertyName("approved_ids")] public List<long>? ApprovedIds { get; set; }
    [JsonPropertyName("pending_ids")] public List<long>? PendingIds { get; set; }
}

public sealed class OaFinanceHistoryEntryDto
{
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("node_name")] public string? NodeName { get; set; }
    [JsonPropertyName("operator_id")] public long? OperatorId { get; set; }
    [JsonPropertyName("actor_id")] public long? ActorId { get; set; }
    [JsonPropertyName("operator_name")] public string? OperatorName { get; set; }
    [JsonPropertyName("operator_department")] public string? OperatorDepartment { get; set; }
    [JsonPropertyName("comment")] public string? Comment { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("approved_amount_cents")] public long? ApprovedAmountCents { get; set; }
    [JsonPropertyName("adjustment_reason")] public string? AdjustmentReason { get; set; }
    [JsonPropertyName("from_l1_category")] public string? FromL1Category { get; set; }
    [JsonPropertyName("from_l2_category")] public string? FromL2Category { get; set; }
    [JsonPropertyName("to_l1_category")] public string? ToL1Category { get; set; }
    [JsonPropertyName("to_l2_category")] public string? ToL2Category { get; set; }
    [JsonPropertyName("old_l1_category")] public string? OldL1Category { get; set; }
    [JsonPropertyName("old_l2_category")] public string? OldL2Category { get; set; }
    [JsonPropertyName("l1_category")] public string? L1Category { get; set; }
    [JsonPropertyName("l2_category")] public string? L2Category { get; set; }
    [JsonPropertyName("created_at")] public string? CreatedAt { get; set; }
    [JsonPropertyName("at")] public string? At { get; set; }

    [JsonIgnore]
    public string? CategoryChangeSummary
    {
        get
        {
            var fromL1 = FromL1Category ?? OldL1Category;
            var fromL2 = FromL2Category ?? OldL2Category;
            var toL1 = ToL1Category ?? L1Category;
            var toL2 = ToL2Category ?? L2Category;
            if (string.IsNullOrWhiteSpace(toL2) && string.IsNullOrWhiteSpace(toL1)) return null;
            var toText = !string.IsNullOrWhiteSpace(toL1) && !string.IsNullOrWhiteSpace(toL2) ? $"{toL1} · {toL2}" : (toL2 ?? toL1);
            if (!string.IsNullOrWhiteSpace(fromL2) || !string.IsNullOrWhiteSpace(fromL1))
            {
                var fromText = !string.IsNullOrWhiteSpace(fromL1) && !string.IsNullOrWhiteSpace(fromL2) ? $"{fromL1} · {fromL2}" : (fromL2 ?? fromL1);
                return $"分类调整：{fromText} → {toText}";
            }
            return $"核定分类：{toText}";
        }
    }

    [JsonIgnore]
    public string EffectiveTime => !string.IsNullOrWhiteSpace(CreatedAt) ? CreatedAt! : (At ?? "");

    [JsonIgnore]
    public string DisplayTime => ApiValueHelpers.FormatLocalDateTime(EffectiveTime);

    [JsonIgnore]
    public string ActionLabel => Action.Trim().ToLowerInvariant() switch
    {
        "submit" => "提交申请",
        "approve" => "审批同意",
        "return" => "退回修改",
        "reject" => "审批拒绝",
        "resubmit" => "重新提交",
        "payment" => "登记付款",
        "handover" or "transfer" => "交接审批",
        "cc" => "抄送通知",
        "withdraw" => "撤回申请",
        "void" => "财务作废",
        "recategorize" or "reclassify" or "category_change" or "update_category" => "调整费用分类",
        _ => Action
    };
}

public sealed class OaFinancePaymentInfoDto
{
    [JsonPropertyName("date")] public string? Date { get; set; }
    [JsonPropertyName("amount_cents")] public long AmountCents { get; set; }
    [JsonPropertyName("receipt")] public string? Receipt { get; set; }
    [JsonPropertyName("bank_reference")] public string? BankReference { get; set; }
}

public sealed class OaFinanceSubmitDocumentRequestDto
{
    [JsonPropertyName("request_id")] public string RequestId { get; set; } = Guid.NewGuid().ToString();
    [JsonPropertyName("template_id")] public string TemplateId { get; set; } = "";
    [JsonPropertyName("site")] public string Site { get; set; } = "main";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("channel")] public string Channel { get; set; } = "bank";
    [JsonPropertyName("holder")] public string Holder { get; set; } = "";
    [JsonPropertyName("account")] public string Account { get; set; } = "";
    [JsonPropertyName("bank")] public string Bank { get; set; } = "";
    [JsonPropertyName("amount_cents")] public long AmountCents { get; set; }
    [JsonPropertyName("files")] public List<string> Files { get; set; } = [];
    [JsonPropertyName("items")] public List<OaFinanceExpenseItemDto>? Items { get; set; }
    [JsonPropertyName("extra")] public Dictionary<string, string> Extra { get; set; } = [];
    [JsonPropertyName("source_reference")] public OaFinanceSourceReferenceDto? SourceReference { get; set; }
    [JsonPropertyName("linked_orders")] public List<OaFinanceLinkedOrderDto>? LinkedOrders { get; set; }
    [JsonPropertyName("l1_category")] public string? L1Category { get; set; }
    [JsonPropertyName("l2_category")] public string? L2Category { get; set; }
    [JsonPropertyName("shop_id")] public string? ShopId { get; set; }
    [JsonPropertyName("site_warehouse")] public string? SiteWarehouse { get; set; }
}

public sealed class OaFinanceCategoryGroupDto
{
    [JsonPropertyName("l1")] public string L1 { get; set; } = "";
    [JsonPropertyName("l2")] public List<string> L2 { get; set; } = [];
}

public sealed class OaFinanceCategoriesResponseDto
{
    [JsonPropertyName("groups")] public List<OaFinanceCategoryGroupDto> Groups { get; set; } = [];
}

public sealed class OaFinanceDocumentCountsDto
{
    [JsonPropertyName("todo")] public int Todo { get; set; }
    [JsonPropertyName("mine")] public int Mine { get; set; }
    [JsonPropertyName("done")] public int Done { get; set; }
    [JsonPropertyName("cc")] public int Cc { get; set; }
    [JsonPropertyName("pay")] public int Pay { get; set; }
    [JsonPropertyName("all")] public int All { get; set; }
}

public sealed class OaFinancePreviewRouteRequestDto
{
    [JsonPropertyName("template_id")] public string TemplateId { get; set; } = "";
    [JsonPropertyName("amount_cents")] public long AmountCents { get; set; }
    [JsonPropertyName("document_id")] public string? DocumentId { get; set; }
}

public sealed class OaFinancePreviewRouteResponseDto
{
    [JsonPropertyName("steps")] public List<OaFinanceApprovalStepDto>? Steps { get; set; }
    [JsonPropertyName("route")] public List<OaFinanceRouteNodeDto>? Route { get; set; }
    [JsonPropertyName("route_nodes")] public List<OaFinanceRouteNodeDto>? RouteNodes { get; set; }
    [JsonPropertyName("cc_after_approval")] public List<OaFinanceApproverDto>? CcAfterApproval { get; set; }
    [JsonPropertyName("cc_after_payment")] public List<OaFinanceApproverDto>? CcAfterPayment { get; set; }
}

public sealed record OaOrderAllocationDto(
    [property: JsonPropertyName("online_order_no")] string Number,
    [property: JsonPropertyName("amount_cents")] long AmountCents);
public sealed record OaOrderLookupResult(
    [property: JsonPropertyName("items")] List<OaFinanceLinkedOrderDto> Items);

public sealed class OaFinancePaymentRequestDto
{
    [JsonPropertyName("order_allocations")] public List<OaOrderAllocationDto>? OrderAllocations { get; set; }
    [JsonPropertyName("date")] public string Date { get; set; } = "";
    [JsonPropertyName("receipt")] public string Receipt { get; set; } = "";
    [JsonPropertyName("amount_cents")] public long AmountCents { get; set; }
    [JsonPropertyName("bank_reference")] public string BankReference { get; set; } = "";
    [JsonPropertyName("l1_category")] public string? L1Category { get; set; }
    [JsonPropertyName("l2_category")] public string? L2Category { get; set; }
}

public sealed class OaFinanceFileUploadDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("size")] public long? Size { get; set; }
    [JsonPropertyName("content_type")] public string? ContentType { get; set; }
}

public sealed class OaFinanceApproverDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("department")] public string? Department { get; set; }
    [JsonPropertyName("employee_no")] public JsonElement? EmployeeNo { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }

    [JsonIgnore] public string EmployeeNoText => OaFinanceRouteNodeDto.FormatJsonScalar(EmployeeNo);
}

public sealed class OaFinanceApproverSearchResponseDto
{
    [JsonPropertyName("items")] public List<OaFinanceApproverDto> Items { get; set; } = [];
    [JsonPropertyName("next_after_id")] public long? NextAfterId { get; set; }
    [JsonPropertyName("selected")] public List<OaFinanceApproverDto>? Selected { get; set; }
}

public sealed class OaFinanceAccountDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("scope")] public string Scope { get; set; } = "self"; // self | supplier
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("holder")] public string Holder { get; set; } = "";
    [JsonPropertyName("bank")] public string Bank { get; set; } = "";
    [JsonPropertyName("account")] public string Account { get; set; } = "";
    [JsonPropertyName("masked_account")] public string? MaskedAccount { get; set; }
    [JsonPropertyName("retired")] public bool Retired { get; set; }
}

public sealed class OaFinanceAccountsPageDto
{
    [JsonPropertyName("items")] public List<OaFinanceAccountDto> Items { get; set; } = [];
    [JsonPropertyName("has_more")] public bool HasMore { get; set; }
}

public sealed class OaFinanceSaveAccountRequestDto
{
    [JsonPropertyName("scope")] public string Scope { get; set; } = "self";
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("holder")] public string Holder { get; set; } = "";
    [JsonPropertyName("bank")] public string Bank { get; set; } = "";
    [JsonPropertyName("account")] public string Account { get; set; } = "";
}

public sealed class OaFinanceGrantUserDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("department")] public string? Department { get; set; }
    [JsonPropertyName("employee_no")] public JsonElement? EmployeeNo { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("level")] public string Level { get; set; } = "none"; // none | edit | publish
    [JsonPropertyName("pay")] public bool Pay { get; set; }
    [JsonPropertyName("report")] public bool Report { get; set; }

    [JsonIgnore] public string EmployeeNoText => OaFinanceRouteNodeDto.FormatJsonScalar(EmployeeNo);
}

public sealed class OaFinanceGrantsPageDto
{
    [JsonPropertyName("items")] public List<OaFinanceGrantUserDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public long Total { get; set; }
    [JsonPropertyName("has_active_payer")] public bool HasActivePayer { get; set; }
    [JsonPropertyName("level")] public string Level { get; set; } = "";
}

public sealed record OaFinanceDownloadedFile(byte[] Bytes, string ContentType, string FileName);
