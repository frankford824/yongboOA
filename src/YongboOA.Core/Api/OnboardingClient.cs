using System.Net.Http;

namespace YongboOA.Core.Api;

/// <summary>
/// 员工入职流程、扩展档案、劳动/劳务合同、薪酬台账与账号装配 API 客户端。
/// 严格对齐 OA 后端 /oa-api/onboarding/*、/oa-api/people/{id}/*、/oa-api/hr/* 的字段白名单（hrAllowed）与类型约束（validateHRBody）。
/// </summary>
public sealed class OnboardingClient
{
    private const string OnboardingRoot = "/oa-api/onboarding";
    private const string PeopleRoot = "/oa-api/people";
    private const string HrRoot = "/oa-api/hr";

    private readonly YongboHttpTransport _transport;

    public OnboardingClient(YongboHttpTransport transport) => _transport = transport;

    private async Task<T> SendDataAsync<T>(HttpMethod method, string url, string template, object? body, CancellationToken ct)
        where T : class
    {
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<T>>(method, url, template, body, cancellationToken: ct).ConfigureAwait(false);
        return resp.Data ?? throw new InvalidDataException("入职接口未返回 data，请稍后重试。");
    }

    // ==================== 严格契约白名单投影（对齐 oaback hr_cases.go / hr_employee.go / hr_validation.go） ====================

    internal static Dictionary<string, object?> BuildOfferSalaryPayload(OnboardingOfferSalaryDto? s)
    {
        s ??= new OnboardingOfferSalaryDto();
        return new Dictionary<string, object?>
        {
            ["pay_mode"] = string.IsNullOrWhiteSpace(s.PayMode) ? "monthly" : s.PayMode.Trim(),
            ["probation_base_cents"] = Math.Max(0, s.ProbationBaseCents),
            ["regular_base_cents"] = Math.Max(0, s.RegularBaseCents),
            ["position_allowance_cents"] = Math.Max(0, s.PositionAllowanceCents),
            ["performance_target_cents"] = Math.Max(0, s.PerformanceTargetCents),
            ["meal_transport_cents"] = Math.Max(0, s.MealTransportCents),
            ["social_security_base_cents"] = Math.Max(0, s.SocialSecurityBaseCents),
            ["housing_fund_base_cents"] = Math.Max(0, s.HousingFundBaseCents),
            ["housing_fund_rate_bp"] = Math.Clamp(s.HousingFundRateBp, 0, 10000),
            ["variable_rule"] = (s.VariableRule ?? "").Trim()
        };
    }

    internal static Dictionary<string, object?> BuildArchivePayload(EmployeeArchiveDto a)
    {
        var body = new Dictionary<string, object?>
        {
            ["gender"] = (a.Gender ?? "").Trim(),
            ["id_type"] = string.IsNullOrWhiteSpace(a.IdType) ? "身份证" : a.IdType.Trim(),
            ["hukou_type"] = (a.HukouType ?? "").Trim(),
            ["native_place"] = (a.NativePlace ?? "").Trim(),
            ["current_address"] = (a.CurrentAddress ?? "").Trim(),
            ["education"] = (a.Education ?? "").Trim(),
            ["school"] = (a.School ?? "").Trim(),
            ["major"] = (a.Major ?? "").Trim(),
            ["previous_company"] = (a.PreviousCompany ?? "").Trim(),
            ["bank_name"] = (a.BankName ?? "").Trim(),
            ["bank_branch"] = (a.BankBranch ?? "").Trim(),
            ["social_security_city"] = (a.SocialSecurityCity ?? "").Trim(),
            ["housing_fund_city"] = (a.HousingFundCity ?? "").Trim(),
            ["emergency_name"] = (a.EmergencyName ?? "").Trim(),
            ["emergency_relation"] = (a.EmergencyRelation ?? "").Trim(),
            ["emergency_phone"] = (a.EmergencyPhone ?? "").Trim(),
            ["documents"] = a.Documents ?? [],
            ["version"] = Math.Max(0, a.Version)
        };

        if (!string.IsNullOrWhiteSpace(a.BirthDate)) body["birth_date"] = a.BirthDate.Trim();
        if (!string.IsNullOrWhiteSpace(a.GraduationDate)) body["graduation_date"] = a.GraduationDate.Trim();
        if (!string.IsNullOrWhiteSpace(a.IdNumber)) body["id_number"] = a.IdNumber.Trim();
        if (!string.IsNullOrWhiteSpace(a.IdNumberMasked)) body["id_number_masked"] = a.IdNumberMasked.Trim();
        if (!string.IsNullOrWhiteSpace(a.BankAccount)) body["bank_account"] = a.BankAccount.Trim();
        if (!string.IsNullOrWhiteSpace(a.BankAccountMasked)) body["bank_account_masked"] = a.BankAccountMasked.Trim();
        return body;
    }

    internal static Dictionary<string, object?> BuildContractPayload(EmployeeContractDto c)
    {
        var body = new Dictionary<string, object?>
        {
            ["contract_no"] = (c.ContractNo ?? "").Trim(),
            ["legal_entity"] = (c.LegalEntity ?? "").Trim(),
            ["contract_type"] = string.IsNullOrWhiteSpace(c.ContractType) ? "fixed_term" : c.ContractType.Trim(),
            ["status"] = string.IsNullOrWhiteSpace(c.Status) ? "draft" : c.Status.Trim(),
            ["start_date"] = (c.StartDate ?? "").Trim(),
            ["attachments"] = c.AttachmentNames ?? [],
            ["remark"] = (c.Remark ?? "").Trim(),
            ["version"] = Math.Max(0, c.Version)
        };
        if (!string.IsNullOrWhiteSpace(c.EndDate)) body["end_date"] = c.EndDate.Trim();
        if (!string.IsNullOrWhiteSpace(c.ProbationEndDate)) body["probation_end_date"] = c.ProbationEndDate.Trim();
        if (!string.IsNullOrWhiteSpace(c.SignedDate)) body["signed_date"] = c.SignedDate.Trim();
        return body;
    }

    internal static Dictionary<string, object?> BuildCompensationPayload(EmployeeCompensationDto c)
    {
        var body = new Dictionary<string, object?>
        {
            ["effective_date"] = (c.EffectiveDate ?? "").Trim(),
            ["source_type"] = string.IsNullOrWhiteSpace(c.SourceType) ? "adjustment" : c.SourceType.Trim(),
            ["pay_mode"] = string.IsNullOrWhiteSpace(c.PayMode) ? "monthly" : c.PayMode.Trim(),
            ["probation_base_cents"] = Math.Max(0, c.ProbationBaseCents),
            ["regular_base_cents"] = Math.Max(0, c.RegularBaseCents),
            ["position_allowance_cents"] = Math.Max(0, c.PositionAllowanceCents),
            ["performance_target_cents"] = Math.Max(0, c.PerformanceTargetCents),
            ["meal_transport_cents"] = Math.Max(0, c.MealTransportCents),
            ["social_security_base_cents"] = Math.Max(0, c.SocialSecurityBaseCents),
            ["housing_fund_base_cents"] = Math.Max(0, c.HousingFundBaseCents),
            ["housing_fund_rate_bp"] = Math.Clamp(c.HousingFundRateBp, 0, 10000),
            ["variable_rule"] = (c.VariableRule ?? "").Trim(),
            ["note"] = (c.Note ?? "").Trim()
        };
        if (!string.IsNullOrWhiteSpace(c.SourceRefId)) body["source_ref_id"] = c.SourceRefId.Trim();
        return body;
    }

    private static List<long> ParsePositiveLongList(IEnumerable<string>? values)
    {
        var list = new List<long>();
        if (values == null) return list;
        var seen = new HashSet<long>();
        foreach (var raw in values)
        {
            if (long.TryParse(raw?.Trim(), out var id) && id > 0 && seen.Add(id))
                list.Add(id);
        }
        return list;
    }

    private static List<string> NormalizeDistinctStrings(IEnumerable<string>? values)
    {
        var list = new List<string>();
        if (values == null) return list;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in values)
        {
            var s = (raw ?? "").Trim();
            if (!string.IsNullOrEmpty(s) && seen.Add(s))
                list.Add(s);
        }
        return list;
    }

    // ==================== 入职办理单（Onboarding Cases） ====================

    public Task<OnboardingCasesPageDto> ListCasesAsync(
        string? status = null,
        long? departmentId = null,
        string? q = null,
        int page = 1,
        int size = 30,
        CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            OnboardingRoot + "/cases",
            ("status", status),
            ("department_id", departmentId?.ToString()),
            ("q", q?.Trim()),
            ("page", page.ToString()),
            ("size", size.ToString()));
        return SendDataAsync<OnboardingCasesPageDto>(HttpMethod.Get, url, OnboardingRoot + "/cases", null, ct);
    }

    public Task<OnboardingCaseDto> GetCaseAsync(string caseId, bool reveal = false, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery(
            $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}",
            ("reveal", reveal ? "1" : null));
        return SendDataAsync<OnboardingCaseDto>(HttpMethod.Get, url, OnboardingRoot + "/cases/{id}", null, ct);
    }

    public Task<OnboardingCaseDto> CreateCaseAsync(CreateOnboardingCaseRequestDto request, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object?>
        {
            ["candidate_name"] = request.CandidateName.Trim(),
            ["mobile"] = request.Mobile.Trim(),
            ["department_id"] = request.DepartmentId,
            ["team_id"] = Math.Max(0, request.TeamId),
            ["manager_id"] = Math.Max(0, request.ManagerId),
            ["job_title"] = request.JobTitle.Trim(),
            ["employment_type"] = string.IsNullOrWhiteSpace(request.EmploymentType) ? "full_time" : request.EmploymentType.Trim(),
            ["planned_join_date"] = request.PlannedJoinDate.Trim(),
            ["probation_months"] = Math.Clamp(request.ProbationMonths, 0, 127),
            ["account_provision_mode"] = string.IsNullOrWhiteSpace(request.AccountProvisionMode) ? "auto" : request.AccountProvisionMode.Trim(),
            ["preset_roles"] = NormalizeDistinctStrings(request.PresetRoles),
            ["preset_shop_ids"] = NormalizeDistinctStrings(request.PresetShopIds),
            ["offer_salary"] = BuildOfferSalaryPayload(request.OfferSalary),
            ["submit_immediately"] = request.SubmitImmediately
        };
        if (!string.IsNullOrWhiteSpace(request.Email)) body["email"] = request.Email.Trim();
        if (!string.IsNullOrWhiteSpace(request.JobLevel)) body["job_level"] = request.JobLevel.Trim();
        if (!string.IsNullOrWhiteSpace(request.CostCenter)) body["cost_center"] = request.CostCenter.Trim();
        if (!string.IsNullOrWhiteSpace(request.Remark)) body["remark"] = request.Remark.Trim();

        return SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, OnboardingRoot + "/cases", OnboardingRoot + "/cases", body, ct);
    }

    /// <summary>
    /// 更新入职办理单（按状态与编辑区块严格投影，杜绝传非法字段或非草稿态触碰锁定条件）。
    /// </summary>
    public Task<OnboardingCaseDto> UpdateCaseAsync(
        string caseId,
        OnboardingCaseDto payload,
        string? section = null,
        CancellationToken ct = default)
    {
        var body = new Dictionary<string, object?>
        {
            ["version"] = Math.Max(1, payload.Version)
        };

        var isDraft = string.Equals(payload.Status, OnboardingStatus.Draft, StringComparison.OrdinalIgnoreCase);
        var target = (section ?? "").Trim().ToLowerInvariant();

        if (target == "profile" || target == "archive")
        {
            body["archive"] = BuildArchivePayload(payload.Archive);
        }
        else if (target == "contract")
        {
            if (payload.Contract != null)
                body["contract"] = BuildContractPayload(payload.Contract);
        }
        else if (target == "compensation")
        {
            body["offer_salary"] = BuildOfferSalaryPayload(payload.OfferSalary);
        }
        else
        {
            if (isDraft)
            {
                body["candidate_name"] = payload.CandidateName.Trim();
                body["mobile"] = payload.Mobile.Trim();
                body["department_id"] = payload.DepartmentId;
                body["team_id"] = Math.Max(0, payload.TeamId);
                body["manager_id"] = Math.Max(0, payload.ManagerId);
                body["job_title"] = payload.JobTitle.Trim();
                body["employment_type"] = string.IsNullOrWhiteSpace(payload.EmploymentType) ? "full_time" : payload.EmploymentType.Trim();
                body["planned_join_date"] = payload.PlannedJoinDate.Trim();
                body["probation_months"] = Math.Clamp(payload.ProbationMonths, 0, 127);
                body["account_provision_mode"] = string.IsNullOrWhiteSpace(payload.AccountProvisionMode) ? "auto" : payload.AccountProvisionMode.Trim();
                body["preset_roles"] = NormalizeDistinctStrings(payload.PresetRoles);
                body["preset_shop_ids"] = NormalizeDistinctStrings(payload.PresetShopIds);
                body["offer_salary"] = BuildOfferSalaryPayload(payload.OfferSalary);
                if (!string.IsNullOrWhiteSpace(payload.Email)) body["email"] = payload.Email.Trim();
                if (!string.IsNullOrWhiteSpace(payload.JobLevel)) body["job_level"] = payload.JobLevel.Trim();
                if (!string.IsNullOrWhiteSpace(payload.CostCenter)) body["cost_center"] = payload.CostCenter.Trim();
            }
            if (!string.IsNullOrWhiteSpace(payload.Remark)) body["remark"] = payload.Remark.Trim();
            if (payload.Archive != null) body["archive"] = BuildArchivePayload(payload.Archive);
            if (payload.Contract != null) body["contract"] = BuildContractPayload(payload.Contract);
        }

        return SendDataAsync<OnboardingCaseDto>(HttpMethod.Put, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}", OnboardingRoot + "/cases/{id}", body, ct);
    }

    public Task<OnboardingCaseDto> SubmitCaseAsync(string caseId, int version, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/submit", OnboardingRoot + "/cases/{id}/submit", new { version }, ct);

    public Task<OnboardingCaseDto> DecideCaseAsync(string caseId, OnboardingDecisionRequestDto request, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/decision", OnboardingRoot + "/cases/{id}/decision", new
        {
            action = request.Action,
            comment = (request.Comment ?? "").Trim(),
            version = request.Version
        }, ct);

    public Task<OnboardingCaseDto> ConfirmArrivalAsync(string caseId, string actualJoinDate, int version, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/arrive", OnboardingRoot + "/cases/{id}/arrive", new { actual_join_date = actualJoinDate, version }, ct);

    public Task<OnboardingCaseDto> CancelCaseAsync(string caseId, string reason, int version, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/cancel", OnboardingRoot + "/cases/{id}/cancel", new { reason = reason.Trim(), version }, ct);

    public Task<AccountProvisionPreviewDto> PreviewAccountProvisionAsync(string caseId, CancellationToken ct = default)
        => SendDataAsync<AccountProvisionPreviewDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/provision-preview", OnboardingRoot + "/cases/{id}/provision-preview", new { }, ct);

    public Task<AccountProvisionResultDto> ProvisionAccountAsync(string caseId, AccountProvisionRequestDto request, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object?>
        {
            ["version"] = Math.Max(1, request.Version),
            ["mode"] = string.IsNullOrWhiteSpace(request.Mode) ? "auto" : request.Mode.Trim()
        };

        if (!string.Equals(request.Mode, "skip", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(request.Username)) body["username"] = request.Username.Trim();
            if (request.EmployeeNo is >= 0 and <= 9999) body["employee_no"] = request.EmployeeNo.Value;
            if (!string.IsNullOrWhiteSpace(request.InitialPassword)) body["initial_password"] = request.InitialPassword;
            if (request.ReactivateUserId is > 0) body["reactivate_user_id"] = request.ReactivateUserId.Value;
            var roles = NormalizeDistinctStrings(request.Roles);
            if (roles.Count > 0) body["roles"] = roles;
            var shops = NormalizeDistinctStrings(request.ShopIds);
            if (shops.Count > 0) body["shop_ids"] = shops;
            var imGroups = ParsePositiveLongList(request.ImGroups);
            if (imGroups.Count > 0) body["im_groups"] = imGroups;
            body["must_change_password"] = request.MustChangePassword;
            body["send_welcome_notice"] = request.SendWelcomeNotice;
        }

        return SendDataAsync<AccountProvisionResultDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/provision-account", OnboardingRoot + "/cases/{id}/provision-account", body, ct);
    }

    public Task<OnboardingCaseDto> CompleteCaseAsync(string caseId, int version, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/complete", OnboardingRoot + "/cases/{id}/complete", new { version }, ct);

    // ==================== 员工扩展档案、劳动/劳务合同、薪酬台账 ====================

    public Task<EmployeeArchiveDto> GetEmployeeArchiveAsync(long userId, bool reveal = false, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery($"{PeopleRoot}/{userId}/archive", ("reveal", reveal ? "1" : null));
        return SendDataAsync<EmployeeArchiveDto>(HttpMethod.Get, url, PeopleRoot + "/{id}/archive", null, ct);
    }

    public Task<EmployeeArchiveDto> SaveEmployeeArchiveAsync(long userId, EmployeeArchiveDto archive, CancellationToken ct = default)
        => SendDataAsync<EmployeeArchiveDto>(HttpMethod.Put, $"{PeopleRoot}/{userId}/archive", PeopleRoot + "/{id}/archive", BuildArchivePayload(archive), ct);

    public async Task<List<EmployeeContractDto>> ListEmployeeContractsAsync(long userId, CancellationToken ct = default)
        => (await SendDataAsync<ItemsPage<EmployeeContractDto>>(HttpMethod.Get, $"{PeopleRoot}/{userId}/contracts", PeopleRoot + "/{id}/contracts", null, ct).ConfigureAwait(false)).Items;

    public Task<EmployeeContractDto> SaveEmployeeContractAsync(long userId, EmployeeContractDto contract, CancellationToken ct = default)
    {
        var payload = BuildContractPayload(contract);
        return string.IsNullOrWhiteSpace(contract.Id)
            ? SendDataAsync<EmployeeContractDto>(HttpMethod.Post, $"{PeopleRoot}/{userId}/contracts", PeopleRoot + "/{id}/contracts", payload, ct)
            : SendDataAsync<EmployeeContractDto>(HttpMethod.Put, $"{HrRoot}/contracts/{Uri.EscapeDataString(contract.Id)}", HrRoot + "/contracts/{id}", payload, ct);
    }

    public async Task<List<EmployeeCompensationDto>> ListEmployeeCompensationsAsync(long userId, CancellationToken ct = default)
        => (await SendDataAsync<ItemsPage<EmployeeCompensationDto>>(HttpMethod.Get, $"{PeopleRoot}/{userId}/compensations", PeopleRoot + "/{id}/compensations", null, ct).ConfigureAwait(false)).Items;

    public Task<EmployeeCompensationDto> SaveEmployeeCompensationAsync(long userId, EmployeeCompensationDto compensation, CancellationToken ct = default)
        => SendDataAsync<EmployeeCompensationDto>(HttpMethod.Post, $"{PeopleRoot}/{userId}/compensations", PeopleRoot + "/{id}/compensations", BuildCompensationPayload(compensation), ct);

    // ==================== 岗位权限装配包 ====================

    public async Task<List<AccountProvisionPresetDto>> ListProvisionPresetsAsync(CancellationToken ct = default)
        => (await SendDataAsync<ItemsPage<AccountProvisionPresetDto>>(HttpMethod.Get, HrRoot + "/provision-presets", HrRoot + "/provision-presets", null, ct).ConfigureAwait(false)).Items;

    public Task<AccountProvisionPresetDto> SaveProvisionPresetAsync(AccountProvisionPresetDto preset, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = preset.Name.Trim(),
            ["department_name"] = (preset.DepartmentName ?? "").Trim(),
            ["job_title_pattern"] = (preset.JobTitlePattern ?? "").Trim(),
            ["default_roles"] = NormalizeDistinctStrings(preset.DefaultRoles),
            ["default_modules"] = NormalizeDistinctStrings(preset.DefaultModules),
            ["default_im_groups"] = ParsePositiveLongList(preset.DefaultImGroups),
            ["username_rule"] = string.IsNullOrWhiteSpace(preset.UsernameRule) ? "pinyin" : preset.UsernameRule.Trim(),
            ["enabled"] = preset.Enabled
        };

        return string.IsNullOrWhiteSpace(preset.Id)
            ? SendDataAsync<AccountProvisionPresetDto>(HttpMethod.Post, HrRoot + "/provision-presets", HrRoot + "/provision-presets", body, ct)
            : SendDataAsync<AccountProvisionPresetDto>(HttpMethod.Put, $"{HrRoot}/provision-presets/{Uri.EscapeDataString(preset.Id)}", HrRoot + "/provision-presets/{id}", body, ct);
    }
}
