using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

/// <summary>兼容后端 JSON_OBJECT 返回数字 ID（如 completed_by / provisioned_by / operator_id）或字符串的宽松字符串转换器。</summary>
public sealed class FlexibleNullableStringConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Number => reader.TryGetInt64(out var i) ? i.ToString(CultureInfo.InvariantCulture) : reader.GetDouble().ToString(CultureInfo.InvariantCulture),
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        _ => JsonDocument.ParseValue(ref reader).RootElement.ToString()
    };

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value == null) writer.WriteNullValue();
        else writer.WriteStringValue(value);
    }
}

/// <summary>兼容后端 JSON 数组内元素为数字（如 im_groups / shop_ids）或字符串，统一读入 List&lt;string&gt;。</summary>
public sealed class FlexibleStringListConverter : JsonConverter<List<string>>
{
    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var list = new List<string>();
        if (reader.TokenType == JsonTokenType.Null) return list;
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return list;
        }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    var s = reader.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
                    break;
                case JsonTokenType.Number:
                    list.Add(reader.TryGetInt64(out var i) ? i.ToString(CultureInfo.InvariantCulture) : reader.GetDouble().ToString(CultureInfo.InvariantCulture));
                    break;
                case JsonTokenType.Null:
                    break;
                default:
                    list.Add(JsonDocument.ParseValue(ref reader).RootElement.ToString());
                    break;
            }
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        if (value != null)
        {
            foreach (var item in value)
                writer.WriteStringValue(item);
        }
        writer.WriteEndArray();
    }
}

// =========================================================================
// 员工入职办理体系、扩展档案、劳动/劳务合同、薪酬台账与账号装配契约
// 严格对齐 OA 后端 /oa-api/onboarding/*、/oa-api/people/{id}/*、/oa-api/hr/*
// =========================================================================

public static class OnboardingStatus
{
    public const string Draft = "draft";
    public const string PendingApproval = "pending_approval";
    public const string PreOnboarding = "pre_onboarding";
    public const string Provisioning = "provisioning";
    public const string Completed = "completed";
    public const string Rejected = "rejected";
    public const string Cancelled = "cancelled";

    public static string Label(string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        Draft => "草稿",
        PendingApproval => "审批中",
        PreOnboarding => "待报到",
        Provisioning => "办理中",
        Completed => "已入职",
        Rejected => "已拒绝",
        Cancelled => "已取消",
        _ => string.IsNullOrWhiteSpace(status) ? "未知" : status
    };
}

public static class OnboardingCatalog
{
    public static readonly IReadOnlyList<(string Key, string Label)> EmploymentTypes =
    [
        ("full_time", "全职"),
        ("internship", "实习"),
        ("labor_service", "劳务"),
        ("part_time", "兼职"),
        ("outsourced", "外包")
    ];

    public static readonly IReadOnlyList<(string Key, string Label)> ContractTypes =
    [
        ("fixed_term", "固定期限劳动合同"),
        ("open_ended", "无固定期限劳动合同"),
        ("labor_service", "劳务协议"),
        ("internship", "实习协议"),
        ("part_time", "非全日制用工协议")
    ];

    public static readonly IReadOnlyList<(string Key, string Label)> PayModes =
    [
        ("monthly", "固定月薪制"),
        ("commission_plus_base", "运营底薪 + 店铺提成"),
        ("piece_plus_base", "设计底薪 + 计件结算"),
        ("daily", "实习 / 日薪制"),
        ("hourly", "劳务按次 / 时薪制")
    ];

    public static readonly IReadOnlyList<(string Key, string Label)> StandardDocuments =
    [
        ("id_card_front", "身份证正面"),
        ("id_card_back", "身份证反面"),
        ("diploma", "学历 / 学位证明"),
        ("resignation_cert", "离职证明"),
        ("medical_report", "入职体检报告"),
        ("bank_card", "工资卡复印件")
    ];

    public static readonly IReadOnlyList<string> DefaultLegalEntities =
    [
        "永箔科技有限公司",
        "永箔电子商务有限公司",
        "永箔设计传媒有限公司"
    ];

    public static string EmploymentLabel(string? key)
        => EmploymentTypes.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)).Label ?? (string.IsNullOrWhiteSpace(key) ? "全职" : key);

    public static string ContractTypeLabel(string? key)
        => ContractTypes.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)).Label ?? (string.IsNullOrWhiteSpace(key) ? "劳动合同" : key);

    public static string PayModeLabel(string? key)
        => PayModes.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)).Label ?? (string.IsNullOrWhiteSpace(key) ? "固定月薪制" : key);

    public static string ContractStatusLabel(string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        "draft" => "待签署",
        "active" => "生效中",
        "expiring" => "即将到期",
        "expired" => "已到期",
        "terminated" => "已解除",
        "renewed" => "已续签",
        _ => string.IsNullOrWhiteSpace(status) ? "生效中" : status
    };

    public static string FormatCentsShort(long cents, bool masked = false)
    {
        if (masked) return "¥ *,***";
        if (cents <= 0) return "¥0";
        return cents % 100 == 0
            ? $"¥{cents / 100:N0}"
            : $"¥{cents / 100m:N2}";
    }

    public static string MaskIdCard(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length < 8) return string.IsNullOrEmpty(s) ? "—" : s;
        return $"{s[..4]}**********{s[^4..]}";
    }

    public static string MaskBankAccount(string? raw)
    {
        var s = (raw ?? "").Replace(" ", "").Trim();
        if (s.Length < 8) return string.IsNullOrEmpty(s) ? "—" : s;
        return $"{s[..4]} **** **** {s[^4..]}";
    }
}

public sealed class OnboardingChecklistItemDto
{
    [JsonPropertyName("item_key")] public string ItemKey { get; set; } = ""; // profile | materials | contract | compensation | account
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "pending"; // pending | done | waived
    [JsonPropertyName("owner_role")] public string OwnerRole { get; set; } = "HR";
    [JsonPropertyName("completed_by"), JsonConverter(typeof(FlexibleNullableStringConverter))] public string? CompletedBy { get; set; }
    [JsonPropertyName("completed_at")] public string? CompletedAt { get; set; }
    [JsonPropertyName("note")] public string? Note { get; set; }
}

public sealed class OnboardingApprovalStepDto
{
    [JsonPropertyName("step_no")] public int StepNo { get; set; }
    [JsonPropertyName("node_name")] public string NodeName { get; set; } = "";
    [JsonPropertyName("approver_id")] public long ApproverId { get; set; }
    [JsonPropertyName("approver_name")] public string ApproverName { get; set; } = "";
    [JsonPropertyName("approver_role")] public string? ApproverRole { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "waiting"; // waiting | pending | approved | rejected | returned
    [JsonPropertyName("comment")] public string? Comment { get; set; }
    [JsonPropertyName("decided_at")] public string? DecidedAt { get; set; }
}

public sealed class OnboardingOfferSalaryDto
{
    [JsonPropertyName("pay_mode")] public string PayMode { get; set; } = "monthly";
    [JsonPropertyName("probation_base_cents")] public long ProbationBaseCents { get; set; }
    [JsonPropertyName("regular_base_cents")] public long RegularBaseCents { get; set; }
    [JsonPropertyName("position_allowance_cents")] public long PositionAllowanceCents { get; set; }
    [JsonPropertyName("performance_target_cents")] public long PerformanceTargetCents { get; set; }
    [JsonPropertyName("meal_transport_cents")] public long MealTransportCents { get; set; }
    [JsonPropertyName("social_security_base_cents")] public long SocialSecurityBaseCents { get; set; }
    [JsonPropertyName("housing_fund_base_cents")] public long HousingFundBaseCents { get; set; }
    [JsonPropertyName("housing_fund_rate_bp")] public int HousingFundRateBp { get; set; } = 500; // 5.00%
    [JsonPropertyName("variable_rule")] public string? VariableRule { get; set; }
    [JsonPropertyName("currency")] public string Currency { get; set; } = "CNY";

    [JsonIgnore] public long ProbationTotalCents => ProbationBaseCents + PositionAllowanceCents + PerformanceTargetCents + MealTransportCents;
    [JsonIgnore] public long RegularTotalCents => RegularBaseCents + PositionAllowanceCents + PerformanceTargetCents + MealTransportCents;
}

public sealed class EmployeeDocumentDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("doc_type")] public string DocType { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("file_name")] public string? FileName { get; set; }
    [JsonPropertyName("file_key")] public string? FileKey { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "pending"; // pending | verified | waived
    [JsonPropertyName("verified_by")] public string? VerifiedBy { get; set; }
    [JsonPropertyName("verified_at")] public string? VerifiedAt { get; set; }
}

public sealed class EmployeeArchiveDto
{
    [JsonPropertyName("user_id")] public long? UserId { get; set; }
    [JsonPropertyName("onboarding_case_id")] public string? OnboardingCaseId { get; set; }
    [JsonPropertyName("gender")] public string? Gender { get; set; }
    [JsonPropertyName("birth_date")] public string? BirthDate { get; set; }
    [JsonPropertyName("id_type")] public string IdType { get; set; } = "身份证";
    [JsonPropertyName("id_number")] public string? IdNumber { get; set; }
    [JsonPropertyName("id_number_masked")] public string? IdNumberMasked { get; set; }
    [JsonPropertyName("hukou_type")] public string? HukouType { get; set; }
    [JsonPropertyName("native_place")] public string? NativePlace { get; set; }
    [JsonPropertyName("current_address")] public string? CurrentAddress { get; set; }
    [JsonPropertyName("education")] public string? Education { get; set; }
    [JsonPropertyName("school")] public string? School { get; set; }
    [JsonPropertyName("major")] public string? Major { get; set; }
    [JsonPropertyName("graduation_date")] public string? GraduationDate { get; set; }
    [JsonPropertyName("previous_company")] public string? PreviousCompany { get; set; }
    [JsonPropertyName("bank_name")] public string? BankName { get; set; }
    [JsonPropertyName("bank_branch")] public string? BankBranch { get; set; }
    [JsonPropertyName("bank_account")] public string? BankAccount { get; set; }
    [JsonPropertyName("bank_account_masked")] public string? BankAccountMasked { get; set; }
    [JsonPropertyName("social_security_city")] public string? SocialSecurityCity { get; set; }
    [JsonPropertyName("housing_fund_city")] public string? HousingFundCity { get; set; }
    [JsonPropertyName("emergency_name")] public string? EmergencyName { get; set; }
    [JsonPropertyName("emergency_relation")] public string? EmergencyRelation { get; set; }
    [JsonPropertyName("emergency_phone")] public string? EmergencyPhone { get; set; }
    [JsonPropertyName("documents")] public List<EmployeeDocumentDto> Documents { get; set; } = [];
    [JsonPropertyName("version")] public int Version { get; set; }
}

public sealed class EmployeeContractDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("user_id")] public long? UserId { get; set; }
    [JsonPropertyName("onboarding_case_id")] public string? OnboardingCaseId { get; set; }
    [JsonPropertyName("contract_no")] public string ContractNo { get; set; } = "";
    [JsonPropertyName("seq_no")] public int SeqNo { get; set; } = 1;
    [JsonPropertyName("legal_entity")] public string LegalEntity { get; set; } = "";
    [JsonPropertyName("contract_type")] public string ContractType { get; set; } = "fixed_term";
    [JsonPropertyName("status")] public string Status { get; set; } = "draft";
    [JsonPropertyName("start_date")] public string StartDate { get; set; } = "";
    [JsonPropertyName("end_date")] public string? EndDate { get; set; }
    [JsonPropertyName("probation_end_date")] public string? ProbationEndDate { get; set; }
    [JsonPropertyName("signed_date")] public string? SignedDate { get; set; }
    [JsonPropertyName("attachments"), JsonConverter(typeof(FlexibleStringListConverter))] public List<string> AttachmentNames { get; set; } = [];
    [JsonPropertyName("remark")] public string? Remark { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
}

public sealed class EmployeeCompensationDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("user_id")] public long? UserId { get; set; }
    [JsonPropertyName("effective_date")] public string EffectiveDate { get; set; } = "";
    [JsonPropertyName("end_date")] public string? EndDate { get; set; }
    [JsonPropertyName("source_type")] public string SourceType { get; set; } = "onboarding"; // onboarding | confirm | adjustment | correction
    [JsonPropertyName("source_ref_id")] public string? SourceRefId { get; set; }
    [JsonPropertyName("pay_mode")] public string PayMode { get; set; } = "monthly";
    [JsonPropertyName("probation_base_cents")] public long ProbationBaseCents { get; set; }
    [JsonPropertyName("regular_base_cents")] public long RegularBaseCents { get; set; }
    [JsonPropertyName("position_allowance_cents")] public long PositionAllowanceCents { get; set; }
    [JsonPropertyName("performance_target_cents")] public long PerformanceTargetCents { get; set; }
    [JsonPropertyName("meal_transport_cents")] public long MealTransportCents { get; set; }
    [JsonPropertyName("social_security_base_cents")] public long SocialSecurityBaseCents { get; set; }
    [JsonPropertyName("housing_fund_base_cents")] public long HousingFundBaseCents { get; set; }
    [JsonPropertyName("housing_fund_rate_bp")] public int HousingFundRateBp { get; set; } = 500;
    [JsonPropertyName("variable_rule")] public string? VariableRule { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "active"; // active | superseded
    [JsonPropertyName("note")] public string? Note { get; set; }
    [JsonPropertyName("operator_name"), JsonConverter(typeof(FlexibleNullableStringConverter))] public string? OperatorName { get; set; }
    [JsonPropertyName("operator_id"), JsonConverter(typeof(FlexibleNullableStringConverter))] public string? OperatorId { get; set; }

    [JsonIgnore] public long ProbationTotalCents => ProbationBaseCents + PositionAllowanceCents + PerformanceTargetCents + MealTransportCents;
    [JsonIgnore] public long RegularTotalCents => RegularBaseCents + PositionAllowanceCents + PerformanceTargetCents + MealTransportCents;
}

public sealed class AccountProvisionPresetDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("department_name")] public string DepartmentName { get; set; } = "";
    [JsonPropertyName("job_title_pattern")] public string JobTitlePattern { get; set; } = "";
    [JsonPropertyName("default_roles")] public List<string> DefaultRoles { get; set; } = [];
    [JsonPropertyName("default_modules")] public List<string> DefaultModules { get; set; } = [];
    [JsonPropertyName("default_im_groups"), JsonConverter(typeof(FlexibleStringListConverter))] public List<string> DefaultImGroups { get; set; } = [];
    [JsonPropertyName("username_rule")] public string UsernameRule { get; set; } = "pinyin"; // pinyin | pinyin_empno | prefix_empno
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
}

public sealed class AccountProvisionPreviewDto
{
    [JsonPropertyName("suggested_username")] public string SuggestedUsername { get; set; } = "";
    [JsonPropertyName("suggested_employee_no")] public int SuggestedEmployeeNo { get; set; }
    [JsonPropertyName("suggested_password")] public string SuggestedPassword { get; set; } = "";
    [JsonPropertyName("matched_preset_id")] public string? MatchedPresetId { get; set; }
    [JsonPropertyName("matched_preset_name")] public string? MatchedPresetName { get; set; }
    [JsonPropertyName("recommended_roles")] public List<string> RecommendedRoles { get; set; } = [];
    [JsonPropertyName("recommended_im_groups"), JsonConverter(typeof(FlexibleStringListConverter))] public List<string> RecommendedImGroups { get; set; } = [];
    [JsonPropertyName("existing_disabled_user_id")] public long? ExistingDisabledUserId { get; set; }
    [JsonPropertyName("existing_disabled_username")] public string? ExistingDisabledUsername { get; set; }
}

public sealed class AccountProvisionRequestDto
{
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("mode")] public string Mode { get; set; } = "auto"; // auto | manual | rehire_reactivate | skip
    [JsonPropertyName("username")] public string? Username { get; set; }
    [JsonPropertyName("employee_no")] public int? EmployeeNo { get; set; }
    [JsonPropertyName("initial_password")] public string? InitialPassword { get; set; }
    [JsonPropertyName("reactivate_user_id")] public long? ReactivateUserId { get; set; }
    [JsonPropertyName("roles")] public List<string> Roles { get; set; } = [];
    [JsonPropertyName("shop_ids")] public List<string> ShopIds { get; set; } = [];
    [JsonPropertyName("im_groups")] public List<string> ImGroups { get; set; } = [];
    [JsonPropertyName("must_change_password")] public bool MustChangePassword { get; set; } = true;
    [JsonPropertyName("send_welcome_notice")] public bool SendWelcomeNotice { get; set; } = true;
}

public sealed class AccountProvisionResultDto
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "auto";
    [JsonPropertyName("user_id")] public long UserId { get; set; }
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("employee_no")] public int EmployeeNo { get; set; }
    [JsonPropertyName("one_time_password")] public string? OneTimePassword { get; set; }
    [JsonPropertyName("assigned_roles")] public List<string> AssignedRoles { get; set; } = [];
    [JsonPropertyName("assigned_shop_ids"), JsonConverter(typeof(FlexibleStringListConverter))] public List<string> AssignedShopIds { get; set; } = [];
    [JsonPropertyName("assigned_im_groups"), JsonConverter(typeof(FlexibleStringListConverter))] public List<string> AssignedImGroups { get; set; } = [];
    [JsonPropertyName("provisioned_by"), JsonConverter(typeof(FlexibleNullableStringConverter))] public string? ProvisionedBy { get; set; }
    [JsonPropertyName("provisioned_at")] public string? ProvisionedAt { get; set; }
}

public sealed class OnboardingCaseDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("case_no")] public string CaseNo { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = OnboardingStatus.Draft;
    [JsonPropertyName("candidate_name")] public string CandidateName { get; set; } = "";
    [JsonPropertyName("mobile")] public string Mobile { get; set; } = "";
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("department_id")] public long DepartmentId { get; set; }
    [JsonPropertyName("department_name")] public string DepartmentName { get; set; } = "";
    [JsonPropertyName("team_id")] public long TeamId { get; set; }
    [JsonPropertyName("team_name")] public string TeamName { get; set; } = "";
    [JsonPropertyName("manager_id")] public long ManagerId { get; set; }
    [JsonPropertyName("manager_name")] public string ManagerName { get; set; } = "";
    [JsonPropertyName("job_title")] public string JobTitle { get; set; } = "";
    [JsonPropertyName("job_level")] public string? JobLevel { get; set; }
    [JsonPropertyName("employment_type")] public string EmploymentType { get; set; } = "full_time";
    [JsonPropertyName("cost_center")] public string? CostCenter { get; set; }
    [JsonPropertyName("planned_join_date")] public string PlannedJoinDate { get; set; } = "";
    [JsonPropertyName("actual_join_date")] public string? ActualJoinDate { get; set; }
    [JsonPropertyName("probation_months")] public int ProbationMonths { get; set; } = 3;
    [JsonPropertyName("account_provision_mode")] public string AccountProvisionMode { get; set; } = "auto";
    [JsonPropertyName("preset_roles")] public List<string> PresetRoles { get; set; } = [];
    [JsonPropertyName("preset_shop_ids"), JsonConverter(typeof(FlexibleStringListConverter))] public List<string> PresetShopIds { get; set; } = [];
    [JsonPropertyName("offer_salary")] public OnboardingOfferSalaryDto OfferSalary { get; set; } = new();
    [JsonPropertyName("archive")] public EmployeeArchiveDto Archive { get; set; } = new();
    [JsonPropertyName("contract")] public EmployeeContractDto? Contract { get; set; }
    [JsonPropertyName("checklists")] public List<OnboardingChecklistItemDto> Checklists { get; set; } = [];
    [JsonPropertyName("approval_steps")] public List<OnboardingApprovalStepDto> ApprovalSteps { get; set; } = [];
    [JsonPropertyName("provision_result")] public AccountProvisionResultDto? ProvisionResult { get; set; }
    [JsonPropertyName("created_user_id")] public long? CreatedUserId { get; set; }
    [JsonPropertyName("created_by_name")] public string? CreatedByName { get; set; }
    [JsonPropertyName("created_at")] public string? CreatedAt { get; set; }
    [JsonPropertyName("updated_at")] public string? UpdatedAt { get; set; }
    [JsonPropertyName("remark")] public string? Remark { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; } = 1;

    [JsonIgnore]
    public int CompletedChecklistCount => Checklists.Count(x => x.Status is "done" or "waived");

    [JsonIgnore]
    public int TotalChecklistCount => Checklists.Count;
}

public sealed class OnboardingCasesPageDto
{
    [JsonPropertyName("items")] public List<OnboardingCaseDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("counts")] public Dictionary<string, int> Counts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class CreateOnboardingCaseRequestDto
{
    [JsonPropertyName("candidate_name")] public string CandidateName { get; set; } = "";
    [JsonPropertyName("mobile")] public string Mobile { get; set; } = "";
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("department_id")] public long DepartmentId { get; set; }
    [JsonPropertyName("department_name")] public string DepartmentName { get; set; } = "";
    [JsonPropertyName("team_id")] public long TeamId { get; set; }
    [JsonPropertyName("team_name")] public string TeamName { get; set; } = "";
    [JsonPropertyName("manager_id")] public long ManagerId { get; set; }
    [JsonPropertyName("manager_name")] public string ManagerName { get; set; } = "";
    [JsonPropertyName("job_title")] public string JobTitle { get; set; } = "";
    [JsonPropertyName("job_level")] public string? JobLevel { get; set; }
    [JsonPropertyName("employment_type")] public string EmploymentType { get; set; } = "full_time";
    [JsonPropertyName("cost_center")] public string? CostCenter { get; set; }
    [JsonPropertyName("planned_join_date")] public string PlannedJoinDate { get; set; } = "";
    [JsonPropertyName("probation_months")] public int ProbationMonths { get; set; } = 3;
    [JsonPropertyName("account_provision_mode")] public string AccountProvisionMode { get; set; } = "auto";
    [JsonPropertyName("preset_roles")] public List<string> PresetRoles { get; set; } = [];
    [JsonPropertyName("preset_shop_ids"), JsonConverter(typeof(FlexibleStringListConverter))] public List<string> PresetShopIds { get; set; } = [];
    [JsonPropertyName("offer_salary")] public OnboardingOfferSalaryDto OfferSalary { get; set; } = new();
    [JsonPropertyName("remark")] public string? Remark { get; set; }
    [JsonPropertyName("submit_immediately")] public bool SubmitImmediately { get; set; } = true;
}

public sealed class OnboardingDecisionRequestDto
{
    [JsonPropertyName("action")] public string Action { get; set; } = "approve"; // approve | return | reject
    [JsonPropertyName("comment")] public string? Comment { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
}
