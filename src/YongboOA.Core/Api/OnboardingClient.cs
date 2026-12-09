using System.Net.Http;

namespace YongboOA.Core.Api;

/// <summary>
/// 员工入职流程、扩展档案、劳动/劳务合同、薪酬台账与账号装配 API 客户端。
/// 直连 OA 后端 /oa-api/onboarding/*、/oa-api/people/{id}/*、/oa-api/hr/*。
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
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, OnboardingRoot + "/cases", OnboardingRoot + "/cases", request, ct);

    public Task<OnboardingCaseDto> UpdateCaseAsync(string caseId, OnboardingCaseDto payload, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Put, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}", OnboardingRoot + "/cases/{id}", payload, ct);

    public Task<OnboardingCaseDto> SubmitCaseAsync(string caseId, int version, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/submit", OnboardingRoot + "/cases/{id}/submit", new { version }, ct);

    public Task<OnboardingCaseDto> DecideCaseAsync(string caseId, OnboardingDecisionRequestDto request, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/decision", OnboardingRoot + "/cases/{id}/decision", request, ct);

    public Task<OnboardingCaseDto> ConfirmArrivalAsync(string caseId, string actualJoinDate, int version, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/arrive", OnboardingRoot + "/cases/{id}/arrive", new { actual_join_date = actualJoinDate, version }, ct);

    public Task<OnboardingCaseDto> CancelCaseAsync(string caseId, string reason, int version, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/cancel", OnboardingRoot + "/cases/{id}/cancel", new { reason, version }, ct);

    public Task<AccountProvisionPreviewDto> PreviewAccountProvisionAsync(string caseId, CancellationToken ct = default)
        => SendDataAsync<AccountProvisionPreviewDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/provision-preview", OnboardingRoot + "/cases/{id}/provision-preview", new { }, ct);

    public Task<AccountProvisionResultDto> ProvisionAccountAsync(string caseId, AccountProvisionRequestDto request, CancellationToken ct = default)
        => SendDataAsync<AccountProvisionResultDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/provision-account", OnboardingRoot + "/cases/{id}/provision-account", request, ct);

    public Task<OnboardingCaseDto> CompleteCaseAsync(string caseId, int version, CancellationToken ct = default)
        => SendDataAsync<OnboardingCaseDto>(HttpMethod.Post, $"{OnboardingRoot}/cases/{Uri.EscapeDataString(caseId)}/complete", OnboardingRoot + "/cases/{id}/complete", new { version }, ct);

    // ==================== 员工扩展档案、劳动/劳务合同、薪酬台账 ====================

    public Task<EmployeeArchiveDto> GetEmployeeArchiveAsync(long userId, bool reveal = false, CancellationToken ct = default)
    {
        var url = YongboHttpTransport.BuildQuery($"{PeopleRoot}/{userId}/archive", ("reveal", reveal ? "1" : null));
        return SendDataAsync<EmployeeArchiveDto>(HttpMethod.Get, url, PeopleRoot + "/{id}/archive", null, ct);
    }

    public Task<EmployeeArchiveDto> SaveEmployeeArchiveAsync(long userId, EmployeeArchiveDto archive, CancellationToken ct = default)
        => SendDataAsync<EmployeeArchiveDto>(HttpMethod.Put, $"{PeopleRoot}/{userId}/archive", PeopleRoot + "/{id}/archive", archive, ct);

    public async Task<List<EmployeeContractDto>> ListEmployeeContractsAsync(long userId, CancellationToken ct = default)
        => (await SendDataAsync<ItemsPage<EmployeeContractDto>>(HttpMethod.Get, $"{PeopleRoot}/{userId}/contracts", PeopleRoot + "/{id}/contracts", null, ct).ConfigureAwait(false)).Items;

    public Task<EmployeeContractDto> SaveEmployeeContractAsync(long userId, EmployeeContractDto contract, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(contract.Id)
            ? SendDataAsync<EmployeeContractDto>(HttpMethod.Post, $"{PeopleRoot}/{userId}/contracts", PeopleRoot + "/{id}/contracts", contract, ct)
            : SendDataAsync<EmployeeContractDto>(HttpMethod.Put, $"{HrRoot}/contracts/{Uri.EscapeDataString(contract.Id)}", HrRoot + "/contracts/{id}", contract, ct);

    public async Task<List<EmployeeCompensationDto>> ListEmployeeCompensationsAsync(long userId, CancellationToken ct = default)
        => (await SendDataAsync<ItemsPage<EmployeeCompensationDto>>(HttpMethod.Get, $"{PeopleRoot}/{userId}/compensations", PeopleRoot + "/{id}/compensations", null, ct).ConfigureAwait(false)).Items;

    public Task<EmployeeCompensationDto> SaveEmployeeCompensationAsync(long userId, EmployeeCompensationDto compensation, CancellationToken ct = default)
        => SendDataAsync<EmployeeCompensationDto>(HttpMethod.Post, $"{PeopleRoot}/{userId}/compensations", PeopleRoot + "/{id}/compensations", compensation, ct);

    // ==================== 岗位权限装配包 ====================

    public async Task<List<AccountProvisionPresetDto>> ListProvisionPresetsAsync(CancellationToken ct = default)
        => (await SendDataAsync<ItemsPage<AccountProvisionPresetDto>>(HttpMethod.Get, HrRoot + "/provision-presets", HrRoot + "/provision-presets", null, ct).ConfigureAwait(false)).Items;

    public Task<AccountProvisionPresetDto> SaveProvisionPresetAsync(AccountProvisionPresetDto preset, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(preset.Id)
            ? SendDataAsync<AccountProvisionPresetDto>(HttpMethod.Post, HrRoot + "/provision-presets", HrRoot + "/provision-presets", preset, ct)
            : SendDataAsync<AccountProvisionPresetDto>(HttpMethod.Put, $"{HrRoot}/provision-presets/{Uri.EscapeDataString(preset.Id)}", HrRoot + "/provision-presets/{id}", preset, ct);
}
