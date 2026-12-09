using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YongboOA.Core.Api;

namespace YongboOA.Core.Tests;
public sealed class PersonnelOrganizationTests
{
    private sealed class Backend(Func<HttpRequestMessage, string, object> reply) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            var data = reply(request, body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { data }), Encoding.UTF8, "application/json")
            };
        }
    }

    private static YongboApiFacade With(Func<HttpRequestMessage, string, object> handler) => new("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => new Backend(handler));
    [Fact]
    public async Task CreatePerson_SubmitsBothStableIdsAndFormalNames()
    {
        using var api = With((r, s) =>
        {
            if (r.Method == HttpMethod.Get)
                return new
                {
                    departments = new[]
                    {
                        new
                        {
                            id = 5,
                            name = "设计部",
                            enabled = true,
                            teams = new[]
                            {
                                "二组"
                            },
                            team_items = new[]
                            {
                                new
                                {
                                    id = 17,
                                    name = "二组",
                                    enabled = true
                                }
                            }
                        }
                    }
                };
            using var j = JsonDocument.Parse(s);
            var a = j.RootElement;
            Assert.Equal("/v1/users", r.RequestUri!.AbsolutePath);
            Assert.Equal(5, a.GetProperty("department_id").GetInt64());
            Assert.Equal(17, a.GetProperty("team_id").GetInt64());
            Assert.Equal("二组", a.GetProperty("team").GetString());
            Assert.Equal("设计部", a.GetProperty("department").GetString());
            Assert.Equal(0, a.GetProperty("employee_no").GetInt32());
            return new
            {
                id = 99,
                display_name = "测试人员"
            };
        });
        var department = Assert.Single((await api.People.GetOrgOptionsAsync())!.Departments);
        var team = Assert.Single(department.TeamItems);
        var newUser = await api.People.CreateAccount("test-only", 0, "测试人员", "test-password-1", "13800000000", null, department, team, default);
        Assert.Equal(99, newUser.Id);
    }

    [Fact]
    public async Task OrgManager_UsesScopeNodeAndSeenVersion()
    {
        using var api = With((r, s) =>
        {
            if (r.Method == HttpMethod.Get)
                return new
                {
                    items = new[]
                    {
                        new
                        {
                            kind = "team",
                            id = 7,
                            name = "二组",
                            department_id = 4,
                            manager_id = 10,
                            manager_name = "旧主管",
                            version = 3
                        }
                    }
                };
            Assert.Equal("/oa-api/people/org-managers/team/7", r.RequestUri!.AbsolutePath);
            using var j = JsonDocument.Parse(s);
            Assert.Equal(3, j.RootElement.GetProperty("version").GetInt64());
            Assert.Equal(0, j.RootElement.GetProperty("manager_id").GetInt64());
            return new
            {
                kind = "team",
                id = 7,
                name = "二组",
                department_id = 4,
                manager_id = 0,
                version = 4
            };
        });
        var seen = Assert.Single(await api.People.Organizations(default));
        var changed = await api.People.SetOrgManager(seen, 0, default);
        Assert.Equal(4, changed.Version);
    }

    [Theory]
    [InlineData("approvals")]
    [InlineData("subordinates")]
    public async Task HandoverUsesSelectedEmployeeAndRecipient(string kind)
    {
        using var api = With((r, s) =>
        {
            Assert.Equal("/oa-api/people/19/handover", r.RequestUri!.AbsolutePath);
            if (r.Method == HttpMethod.Get)
                return new
                {
                    items = Array.Empty<object>(),
                    shops = new[]
                    {
                        "A",
                        "B"
                    },
                    finance_handover = new
                    {
                        pending_approval_count = 1,
                        future_approval_count = 0,
                        can_transfer_approvals = true,
                        ready = false,
                        subordinates = Array.Empty<object>(),
                        pending_approvals = new[]
                        {
                            new
                            {
                                id = "X",
                                template_name = "费用",
                                current = true
                            }
                        },
                        bound_templates = Array.Empty<object>()
                    }
                };
            using var j = JsonDocument.Parse(s);
            Assert.Equal(kind, j.RootElement.GetProperty("kind").GetString());
            Assert.Equal(65, j.RootElement.GetProperty("target_id").GetInt64());
            return new
            {
                count = 1
            };
        });
        var impact = await api.People.Handover(19, default);
        Assert.False(impact.Finance.Ready);
        Assert.Equal("X", Assert.Single(impact.Finance.Approvals).Id);
        Assert.Equal(1, await api.People.Transfer(19, kind, 65, default));
    }
}
