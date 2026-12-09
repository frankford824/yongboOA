using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;
public sealed record RosterQuery(string Search = "", long? Department = null, long? Team = null, string HrStatus = "", string Missing = "", string Employment = "", string Sort = "", string Direction = "", int Page = 1, int Size = 25, string AccountStatus = "");
public sealed partial class OaPersonDto
{
    [JsonPropertyName("department_id")]
    public long DepartmentId { get; set; }

    [JsonPropertyName("team_id")]
    public long TeamId { get; set; }

    [JsonPropertyName("cost_center")]
    public string? CostCenter { get; set; }

    [JsonPropertyName("manager_id")]
    public long ManagerId { get; set; }

    [JsonPropertyName("manager_override_id")]
    public long ManagerOverrideId { get; set; }

    [JsonPropertyName("manager_source")]
    public string? ManagerSource { get; set; }

    [JsonPropertyName("confirmed")]
    public string? Confirmed { get; set; }

    [JsonPropertyName("left")]
    public string? Left { get; set; }

    [JsonPropertyName("mobile")]
    public string? Mobile { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("management")]
    public string? Management { get; set; }

    [JsonPropertyName("version")]
    public int Version { get; set; }

    [JsonPropertyName("events")]
    public List<PersonChange>? Events { get; set; }

    [JsonPropertyName("emergency_contact")]
    public EmergencyContact? EmergencyContact { get; set; }
    public string PickerLabel => $"{Name} · {EmployeeNo?.ToString() ?? $"ID {Id}"} · {Department} {Team}";
}

public sealed record EmergencyContact(string Name, string Relationship, string Phone);
public sealed record PersonChange(string Kind, [property: JsonPropertyName("effective_date")] string Day, [property: JsonPropertyName("recorded_at")] string? RecordedAt, [property: JsonPropertyName("actor_id")] long ActorId, [property: JsonPropertyName("org_from")] string? OrgFrom, [property: JsonPropertyName("org_to")] string? OrgTo, [property: JsonPropertyName("shop_ids")] string[]? Shops, [property: JsonPropertyName("from_shop_ids")] string[]? FromShops, [property: JsonPropertyName("target_id")] long TargetId, string? Note, [property: JsonPropertyName("previous_job_title")] string? OldJob, [property: JsonPropertyName("job_title")] string? Job, [property: JsonPropertyName("previous_job_level")] string? OldLevel, [property: JsonPropertyName("job_level")] string? Level);
public sealed record TeamOption(long Id, string Name, bool Enabled);
public sealed record OrgNode(string Kind, long Id, string Name, [property: JsonPropertyName("department_id")] long DepartmentId, [property: JsonPropertyName("manager_id")] long ManagerId, [property: JsonPropertyName("manager_name")] string? ManagerName, long Version);
public sealed record ShopOption([property: JsonPropertyName("shop_id")] string Id, [property: JsonPropertyName("shop_name")] string Name, string? Platform, bool Bound, bool Selectable, bool Visible, bool Handover)
{
    public string Label => $"{Name} · {Platform} · {Id}";
}

public sealed record TermShops(List<ShopOption> Bound, List<ShopOption> Items);
public sealed record BindingView(int Version, bool Editable, string Match, List<ShopOption> Shops);
public sealed record ImpactTask(long Id, [property: JsonPropertyName("task_no")] string Number, string Title, string Status);
public sealed record ImpactApproval(string? Id, [property: JsonPropertyName("template_name")] string? Template, bool Current);
public sealed record ImpactTemplate(string? Id, string? Name);
public sealed record ReportPerson(long Id, string Name);
public sealed record FinanceImpact([property: JsonPropertyName("pending_approval_count")] int Pending, [property: JsonPropertyName("future_approval_count")] int Future, [property: JsonPropertyName("pending_payments")] int Payments, [property: JsonPropertyName("payment_covered")] bool PaymentCovered, [property: JsonPropertyName("bound_template_count")] int TemplateCount, [property: JsonPropertyName("pending_approvals")] List<ImpactApproval> Approvals, [property: JsonPropertyName("bound_templates")] List<ImpactTemplate> Templates, List<ReportPerson> Subordinates, [property: JsonPropertyName("out_of_scope_subordinates")] int Outside, [property: JsonPropertyName("can_transfer_approvals")] bool CanTransfer, bool Ready);
public sealed record PersonnelImpact(List<ImpactTask> Items, List<string> Shops, [property: JsonPropertyName("finance_handover")] FinanceImpact Finance);
public sealed record ImportRow(int Row, string? Sheet, string? Name, string? Change, string? Status, string? Error, string? Failure, string? Result)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Changes { get; set; }
    public bool Eligible => string.IsNullOrWhiteSpace(Error) && (string.IsNullOrWhiteSpace(Result) || !string.IsNullOrWhiteSpace(Failure));
}

public sealed record ImportResult(string? Token, int Count, List<ImportRow> Items);
public sealed record ItemsPage<T>(List<T> Items);
public sealed partial class PeopleClient
{
    private const string Root = "/oa-api/people";
    private static string Person(long id) => id > 0 ? $"{Root}/{id}" : throw new ArgumentOutOfRangeException(nameof(id));
    private async Task<T> GetData<T>(HttpMethod method, string url, string template, object? body, CancellationToken ct)
        where T : class
    {
        var response = await _transport.SendJsonAsync<ApiDataEnvelope<T>>(method, url, template, body, cancellationToken: ct).ConfigureAwait(false);
        return response.Data ?? throw new InvalidDataException("人事接口未返回 data。请重新读取。");
    }

    public Task<OaPeopleRosterPageDto> GetRosterAsync(int page = 1, int pageSize = 25, string? q = null, CancellationToken ct = default) => GetRosterAsync(new RosterQuery(Search: q ?? "", Page: page, Size: pageSize), ct);
    public Task<OaPeopleRosterPageDto> GetRosterAsync(RosterQuery q, CancellationToken ct = default) => GetData<OaPeopleRosterPageDto>(HttpMethod.Get, YongboHttpTransport.BuildQuery(Root + "/roster", ("page", q.Page.ToString()), ("page_size", q.Size.ToString()), ("q", q.Search.Trim()), ("department_id", q.Department?.ToString()), ("team_id", q.Team?.ToString()), ("hr_status", q.HrStatus), ("missing", q.Missing), ("employment_type", q.Employment), ("sort", q.Sort), ("direction", q.Direction), ("status", q.AccountStatus)), Root + "/roster", null, ct);
    public Task<OaPersonDto> GetPersonAsync(long id, CancellationToken ct = default) => GetData<OaPersonDto>(HttpMethod.Get, Person(id), Root + "/{id}", null, ct);
    public async Task<List<OrgNode>> Organizations(CancellationToken ct) => (await GetData<ItemsPage<OrgNode>>(HttpMethod.Get, Root + "/org-managers", Root + "/org-managers", null, ct)).Items;
    public Task<OrgNode> SetOrgManager(OrgNode node, long manager, CancellationToken ct) => GetData<OrgNode>(HttpMethod.Put, $"{Root}/org-managers/{node.Kind}/{node.Id}", Root + "/org-managers/{kind}/{id}", new { manager_id = manager, version = node.Version }, ct);
    public Task<OaPersonDto> Profile(OaPersonDto seen, long manager, string joined, string title, string level, string center, string employment, string? effective, EmergencyContact? contact, CancellationToken ct) => GetData<OaPersonDto>(HttpMethod.Put, Person(seen.Id) + "/profile", Root + "/{id}/profile", new { version = seen.ProfileVersion, manager_id = manager, joined, job_title = title, job_level = level, cost_center = center, employment_type = employment == (seen.EmploymentType ?? "") ? null : employment, effective_date = effective, emergency_contact = contact == null ? null : new { name = contact.Name, relationship = contact.Relationship, phone = contact.Phone } }, ct);
    public Task Membership(long id, string department, string team, CancellationToken ct) => _transport.SendNoContentAsync(HttpMethod.Post, Person(id) + "/membership", Root + "/{id}/membership", new { department, team }, cancellationToken: ct);
    public Task<OaPersonDto> Change(OaPersonDto seen, string kind, string day, string note, long target, IEnumerable<string> shops, IEnumerable<string> from, CancellationToken ct) => GetData<OaPersonDto>(HttpMethod.Post, Person(seen.Id) + "/change", Root + "/{id}/change", new { kind, version = seen.Version, effective_date = day, note, target_id = target, shop_ids = shops, from_shop_ids = from }, ct);
    public Task<TermShops> TermShops(long id, string day, string search, CancellationToken ct) => GetData<TermShops>(HttpMethod.Get, YongboHttpTransport.BuildQuery(Person(id) + "/term-shops", ("effective_date", day), ("q", search)), Root + "/{id}/term-shops", null, ct);
    public Task<BindingView> Bindings(long id, CancellationToken ct) => GetData<BindingView>(HttpMethod.Get, Person(id) + "/shop-bindings", Root + "/{id}/shop-bindings", null, ct);
    public Task<BindingView> SetBinding(long id, int version, string kind, string? from, string? to, CancellationToken ct) => GetData<BindingView>(HttpMethod.Post, Person(id) + "/shop-bindings", Root + "/{id}/shop-bindings", new { kind, version, from_shop_id = from, shop_id = to }, ct);
    public Task<PersonnelImpact> Handover(long id, CancellationToken ct) => GetData<PersonnelImpact>(HttpMethod.Get, Person(id) + "/handover", Root + "/{id}/handover", null, ct);
    public async Task<int> Transfer(long id, string kind, long target, CancellationToken ct) => (await GetData<Dictionary<string, int>>(HttpMethod.Post, Person(id) + "/handover", Root + "/{id}/handover", new { kind, target_id = target }, ct))["count"];
    public Task<WorkflowUserDto> CreateAccount(string username, int number, string displayName, string password, string mobile, string? email, DepartmentOptionDto department, TeamOption team, CancellationToken ct) => GetData<WorkflowUserDto>(HttpMethod.Post, "/v1/users", "/v1/users", new { username, employee_no = number, display_name = displayName, password, mobile, email, department = department.Name, team = team.Name, department_id = department.Id, team_id = team.Id }, ct);
    public Task Activate(long id, CancellationToken ct) => _transport.SendNoContentAsync(HttpMethod.Post, $"/v1/users/{id}/activate", "/v1/users/{id}/activate", new { }, cancellationToken: ct);
    public Task CreateOrg(string name, long? parent, CancellationToken ct)
    {
        var url = parent.HasValue ? "/v1/org/teams" : "/v1/org/departments";
        return _transport.SendNoContentAsync(HttpMethod.Post, url, url, new { name, department_id = parent }, cancellationToken: ct);
    }

    public Task RenameOrg(OrgNode node, string name, CancellationToken ct)
    {
        var path = node.Kind == "department" ? "/v1/org/departments" : "/v1/org/teams";
        return _transport.SendNoContentAsync(HttpMethod.Put, path + "/" + node.Id, path + "/{id}", new { name }, cancellationToken: ct);
    }

    public Task Deactivate(long id, CancellationToken ct) => _transport.SendNoContentAsync(HttpMethod.Post, Person(id) + "/deactivate", Root + "/{id}/deactivate", new { }, cancellationToken: ct);
    public async Task<byte[]> Export(CancellationToken ct)
    {
        using var response = await _transport.SendRawAsync(HttpMethod.Get, Root + "/export", Root + "/export", cancellationToken: ct);
        if (response.Content.Headers.ContentType?.MediaType != "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")
            throw new InvalidDataException("导出响应不是 Excel 工作簿。");
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<ImportResult> Preview(Stream file, string filename, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var part = new StreamContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(part, "file", Path.GetFileName(filename));
        return await GetData<ImportResult>(HttpMethod.Post, Root + "/preview", Root + "/preview", form, ct);
    }

    public Task<ImportResult> ConfirmImport(string token, CancellationToken ct) => GetData<ImportResult>(HttpMethod.Post, Root + "/confirm", Root + "/confirm", new { token }, ct);
}
