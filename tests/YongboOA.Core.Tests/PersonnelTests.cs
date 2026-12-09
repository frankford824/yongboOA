using System.Net;
using System.Text;
using System.Text.Json;
using YongboOA.Core.Api;
using Xunit;

namespace YongboOA.Core.Tests;
public sealed class PersonnelTests
{
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => respond(request);
    }

    private static YongboApiFacade Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) => new("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => new Handler(respond));
    private static HttpResponseMessage Data(object data) => new(HttpStatusCode.OK)
    {
        Content = JsonContent(data)
    };
    private static StringContent JsonContent(object data) => new(JsonSerializer.Serialize(new { data }), Encoding.UTF8, "application/json");
    private static async Task<JsonElement> Body(HttpRequestMessage request) => JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync());
    [Fact]
    public async Task Roster_UsesServerFiltersAndStableId_PreservesMissingNumberAndServerCounts()
    {
        using var api = Client(req =>
        {
            Assert.Equal("/oa-api/people/roster", req.RequestUri!.AbsolutePath);
            var query = System.Web.HttpUtility.ParseQueryString(req.RequestUri.Query);
            Assert.Equal("2", query["page"]);
            Assert.Equal("25", query["page_size"]);
            Assert.Equal("李 & 陈", query["q"]);
            Assert.Equal("3", query["department_id"]);
            Assert.Equal("8", query["team_id"]);
            Assert.Equal("employee_no", query["missing"]);
            return Task.FromResult(Data(new { items = new[] { new { id = 87, name = "同名人员", department_id = 3, team_id = 8 } }, total = 52, page = 2, page_size = 25, completeness = new { employee_no = 52, manager = 3, joined = 1 } }));
        });
        var result = await api.People.GetRosterAsync(new RosterQuery(Search: "李 & 陈", Department: 3, Team: 8, Missing: "employee_no", Page: 2));
        var row = Assert.Single(result.Items);
        Assert.Equal(87, row.Id);
        Assert.Equal(8, row.TeamId);
        Assert.Null(row.EmployeeNo);
        Assert.Equal(52, result.Total);
        Assert.Equal(52, result.Completeness!.EmployeeNo);
    }

    [Fact]
    public async Task Detail_ProfileAndEmploymentVersionsRemainIndependent()
    {
        using var api = Client(async req =>
        {
            if (req.Method == HttpMethod.Get)
            {
                Assert.Equal("/oa-api/people/19", req.RequestUri!.AbsolutePath);
                return Data(new { id = 19, manager_id = 12, manager_override_id = 0, profile_version = 6, version = 31, employment_type = "part_time", cost_center = "设计", terms = new[] { new { shop_id = "A", from = "2026-01-01", to = "" }, new { shop_id = "B", from = "2026-05-01", to = "" } } });
            }

            var b = await Body(req);
            Assert.Equal(HttpMethod.Put, req.Method);
            Assert.Equal("/oa-api/people/19/profile", req.RequestUri!.AbsolutePath);
            Assert.Equal(6, b.GetProperty("version").GetInt64());
            Assert.Equal(0, b.GetProperty("manager_id").GetInt64());
            Assert.False(b.TryGetProperty("employment_type", out _));
            Assert.False(b.TryGetProperty("emergency_contact", out _));
            return Data(new { id = 19, profile_version = 7 });
        });
        var person = await api.People.GetPersonAsync(19);
        Assert.Equal(31, person.Version);
        Assert.Equal(2, person.Terms!.Count);
        Assert.Equal("设计", person.CostCenter);
        var updated = await api.People.Profile(person, person.ManagerOverrideId, "2026-01-02", "新岗位", "L2", "设计", "part_time", "2026-12-05", null, default);
        Assert.Equal(7, updated.ProfileVersion);
    }

    [Fact]
    public async Task DatedShopHandover_OnlySelectedShopIsTransferred_WithObservedVersion()
    {
        using var api = Client(async req =>
        {
            Assert.Equal("/oa-api/people/19/change", req.RequestUri!.AbsolutePath);
            var b = await Body(req);
            Assert.Equal("handover", b.GetProperty("kind").GetString());
            Assert.Equal(31, b.GetProperty("version").GetInt32());
            Assert.Equal(73, b.GetProperty("target_id").GetInt64());
            Assert.Equal("2027-01-01", b.GetProperty("effective_date").GetString());
            Assert.Equal("A", Assert.Single(b.GetProperty("shop_ids").EnumerateArray()).GetString());
            Assert.Empty(b.GetProperty("from_shop_ids").EnumerateArray());
            return Data(new { id = 19, version = 32 });
        });
        var updated = await api.People.Change(new() { Id = 19, Version = 31 }, "handover", "2027-01-01", "", 73, ["A"], [], default);
        Assert.Equal(32, updated.Version);
    }

    [Fact]
    public async Task Conflict_StopsWithoutReplayOrReplacingObservedVersion()
    {
        int calls = 0;
        using var api = Client(async req =>
        {
            calls++;
            Assert.Equal(9, (await Body(req)).GetProperty("version").GetInt32());
            return new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent("""{"error":{"code":"CONFLICT","message":"档案已变化"}}""", Encoding.UTF8, "application/json")
            };
        });
        var e = await Assert.ThrowsAsync<YongboApiException>(() => api.People.SetBinding(18, 9, "move", "A", "C", default));
        Assert.True(e.IsConflict);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Membership_IsImmediate_AndDeactivationUsesHandoverAwareEndpoint()
    {
        var paths = new List<string>();
        using var api = Client(async req =>
        {
            paths.Add(req.RequestUri!.AbsolutePath);
            if (paths.Count == 1)
            {
                var b = await Body(req);
                Assert.Equal("设计部", b.GetProperty("department").GetString());
                Assert.Equal("二组", b.GetProperty("team").GetString());
                Assert.False(b.TryGetProperty("effective_date", out _));
            }

            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        await api.People.Membership(19, "设计部", "二组", default);
        await api.People.Deactivate(19, default);
        Assert.Equal(new[] { "/oa-api/people/19/membership", "/oa-api/people/19/deactivate" }, paths);
    }

    [Fact]
    public async Task Import_PreviewsMultipartAndConfirmsOnlyServerToken()
    {
        using var api = Client(async req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/preview"))
            {
                var form = Assert.IsType<MultipartFormDataContent>(req.Content);
                var part = Assert.Single(form);
                Assert.Equal("file", part.Headers.ContentDisposition!.Name!.Trim('"'));
                Assert.Equal(new byte[] { 1, 2 }, await part.ReadAsByteArrayAsync());
                return Data(new { token = "reviewed-token", items = new[] { new { row = 2, new_name = "测试", name = "人员" } } });
            }

            var body = await Body(req);
            Assert.Single(body.EnumerateObject());
            Assert.Equal("reviewed-token", body.GetProperty("token").GetString());
            return Data(new { count = 1, items = new[] { new { row = 2, result = "applied" } } });
        });
        var draft = await api.People.Preview(new MemoryStream([1, 2]), "roster.xlsx", default);
        Assert.True(draft.Items[0].Eligible);
        Assert.True(draft.Items[0].Changes!.ContainsKey("new_name"));
        var done = await api.People.ConfirmImport(draft.Token!, default);
        Assert.False(done.Items[0].Eligible);
        Assert.Equal(1, done.Count);
    }

    [Fact]
    public async Task DeniedHandoverAndMalformedRoster_AreNotEmptyResults()
    {
        using var api = Client(req => Task.FromResult(req.RequestUri!.AbsolutePath.EndsWith("/handover") ? new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"error":"没有权限"}""", Encoding.UTF8, "application/json") } : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":null}""", Encoding.UTF8, "application/json") }));
        Assert.True((await Assert.ThrowsAsync<YongboApiException>(() => api.People.Handover(5, default))).IsForbidden);
        await Assert.ThrowsAsync<InvalidDataException>(() => api.People.GetRosterAsync());
    }
}
