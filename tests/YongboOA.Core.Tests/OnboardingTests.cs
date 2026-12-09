using System.Net;
using System.Text;
using System.Text.Json;
using YongboOA.Core.Api;
using YongboOA.Core.Services;
using Xunit;

namespace YongboOA.Core.Tests;

public sealed class OnboardingTests
{
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => respond(request);
    }

    private static YongboApiFacade Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond)
        => new("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => new Handler(respond));

    private static HttpResponseMessage Data(object data) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { data }), Encoding.UTF8, "application/json")
    };

    private static async Task<JsonElement> ReadBodyAsync(HttpRequestMessage req)
        => JsonSerializer.Deserialize<JsonElement>(await req.Content!.ReadAsStringAsync());

    [Fact]
    public async Task OnboardingClient_ListAndProvisionRoutes_MatchBackendSpec()
    {
        var calls = new List<string>();
        using var api = Client(async req =>
        {
            calls.Add($"{req.Method} {req.RequestUri!.PathAndQuery}");
            if (req.RequestUri!.AbsolutePath == "/oa-api/onboarding/cases" && req.Method == HttpMethod.Get)
            {
                return Data(new
                {
                    items = new[]
                    {
                        new { id = "ob-1", case_no = "RZ-20261209-001", status = "provisioning", candidate_name = "林晓雨", department_name = "电商运营部" }
                    },
                    total = 1,
                    counts = new Dictionary<string, int> { ["all"] = 1, ["provisioning"] = 1 }
                });
            }

            if (req.RequestUri.AbsolutePath == "/oa-api/onboarding/cases/ob-1/provision-account" && req.Method == HttpMethod.Post)
            {
                var body = await ReadBodyAsync(req);
                Assert.Equal("auto", body.GetProperty("mode").GetString());
                Assert.True(body.GetProperty("must_change_password").GetBoolean());
                return Data(new
                {
                    mode = "auto",
                    user_id = 109,
                    username = "linxiaoyu",
                    employee_no = 1089,
                    one_time_password = "Ab12@Xy90",
                    assigned_roles = new[] { "operator" }
                });
            }

            if (req.RequestUri.AbsolutePath == "/oa-api/people/109/archive" && req.Method == HttpMethod.Get)
            {
                Assert.Equal("?reveal=1", req.RequestUri.Query);
                return Data(new { user_id = 109, id_number = "330106199706184521", bank_name = "招商银行" });
            }

            throw new InvalidOperationException($"Unexpected call: {req.Method} {req.RequestUri}");
        });

        var page = await api.Onboarding.ListCasesAsync(status: "provisioning", q: "林");
        Assert.Single(page.Items);
        Assert.Equal("RZ-20261209-001", page.Items[0].CaseNo);

        var prov = await api.Onboarding.ProvisionAccountAsync("ob-1", new AccountProvisionRequestDto
        {
            Mode = "auto",
            Roles = ["operator"],
            MustChangePassword = true
        });
        Assert.Equal(109, prov.UserId);
        Assert.Equal("linxiaoyu", prov.Username);
        Assert.Equal(1089, prov.EmployeeNo);

        var archive = await api.Onboarding.GetEmployeeArchiveAsync(109, reveal: true);
        Assert.Equal("330106199706184521", archive.IdNumber);

        Assert.Contains("GET /oa-api/onboarding/cases?status=provisioning&q=%E6%9E%97&page=1&size=30", calls);
        Assert.Contains("POST /oa-api/onboarding/cases/ob-1/provision-account", calls);
        Assert.Contains("GET /oa-api/people/109/archive?reveal=1", calls);
    }

    [Fact]
    public void OnboardingCatalog_MasksSensitiveDataAndFormatsCents()
    {
        Assert.Equal("3301**********4521", OnboardingCatalog.MaskIdCard("330106199706184521"));
        Assert.Equal("6214 **** **** 5520", OnboardingCatalog.MaskBankAccount("6214 8302 9481 5520"));
        Assert.Equal("¥13,500", OnboardingCatalog.FormatCentsShort(1_350_000));
        Assert.Equal("¥ *,***", OnboardingCatalog.FormatCentsShort(1_350_000, masked: true));

        var sal = new OnboardingOfferSalaryDto
        {
            ProbationBaseCents = 800_000,
            RegularBaseCents = 950_000,
            PositionAllowanceCents = 100_000,
            PerformanceTargetCents = 250_000,
            MealTransportCents = 50_000
        };
        Assert.Equal(1_200_000, sal.ProbationTotalCents);
        Assert.Equal(1_350_000, sal.RegularTotalCents);
    }

    [Fact]
    public void LocalPreviewStore_CompletesFullLifecycleAndSyncsEmployeeLedgers()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"yongbo-ob-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new OnboardingLocalPreviewStore(tempFile);
            var created = store.CreateCase(new CreateOnboardingCaseRequestDto
            {
                CandidateName = "测试运营",
                Mobile = "13800138000",
                DepartmentName = "电商运营部",
                TeamName = "天猫一组",
                JobTitle = "天猫运营",
                EmploymentType = "full_time",
                PlannedJoinDate = "2026-12-15",
                OfferSalary = new OnboardingOfferSalaryDto
                {
                    PayMode = "commission_plus_base",
                    ProbationBaseCents = 800_000,
                    RegularBaseCents = 1_000_000
                },
                SubmitImmediately = false
            }, "管理员");

            Assert.Equal(OnboardingStatus.Draft, created.Status);

            var submitted = store.SubmitCase(created.Id);
            Assert.Equal(OnboardingStatus.PendingApproval, submitted.Status);

            // 逐级审批通过（<12000 为 2 级审批）
            var s1 = store.DecideCase(created.Id, "approve", "部门通过", "主管");
            Assert.Equal(OnboardingStatus.PendingApproval, s1.Status);
            var s2 = store.DecideCase(created.Id, "approve", "人事通过", "HR");
            Assert.Equal(OnboardingStatus.PreOnboarding, s2.Status);

            var arrived = store.ConfirmArrival(created.Id, "2026-12-15");
            Assert.Equal(OnboardingStatus.Provisioning, arrived.Status);

            arrived.Contract = new EmployeeContractDto
            {
                ContractNo = "YB-HT-2026-TEST-01",
                LegalEntity = "永箔电子商务有限公司",
                ContractType = "fixed_term",
                StartDate = "2026-12-15",
                EndDate = "2029-12-14",
                Status = "active"
            };
            store.SaveCaseDetails(arrived, "contract", "HR");

            var preview = store.PreviewAccountProvision(created.Id);
            Assert.True(preview.SuggestedEmployeeNo >= 1089);
            Assert.Contains("operator", preview.RecommendedRoles);

            var result = store.ProvisionAccount(created.Id, new AccountProvisionRequestDto
            {
                Mode = "auto",
                Roles = ["operator"]
            }, "管理员");
            Assert.True(result.UserId > 0);
            Assert.NotEmpty(result.OneTimePassword!);

            // 验证已自动同步落入员工合同与薪酬台账
            var contracts = store.ListEmployeeContracts(result.UserId);
            Assert.Single(contracts);
            Assert.Equal("YB-HT-2026-TEST-01", contracts[0].ContractNo);

            var comps = store.ListEmployeeCompensations(result.UserId);
            Assert.Single(comps);
            Assert.Equal(1_000_000, comps[0].RegularBaseCents);

            var done = store.CompleteCase(created.Id, "管理员");
            Assert.Equal(OnboardingStatus.Completed, done.Status);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task CreateAndUpdateCase_StrictlyMatchOabackHrAllowedWhitelist()
    {
        var captured = new List<(HttpMethod Method, string Path, string Body)>();
        using var api = Client(async req =>
        {
            var body = req.Content != null ? await req.Content.ReadAsStringAsync() : "";
            captured.Add((req.Method, req.RequestUri!.AbsolutePath, body));
            return Data(new { id = "case-1", case_no = "RZ-20261209-001", status = "provisioning", version = 3 });
        });

        await api.Onboarding.CreateCaseAsync(new CreateOnboardingCaseRequestDto
        {
            CandidateName = "林小雨",
            Mobile = "13800138000",
            DepartmentId = 10,
            DepartmentName = "电商运营部", // 必须被客户端剥离，不能触碰后端 hrAllowed
            TeamId = 20,
            TeamName = "天猫组",
            ManagerId = 30,
            ManagerName = "王主管",
            JobTitle = "运营专员",
            PlannedJoinDate = "2026-12-15",
            OfferSalary = new OnboardingOfferSalaryDto { RegularBaseCents = 800000, Currency = "CNY", VariableRule = null },
            SubmitImmediately = true
        });

        using (var doc = JsonDocument.Parse(captured[0].Body))
        {
            var root = doc.RootElement;
            Assert.False(root.TryGetProperty("department_name", out _));
            Assert.False(root.TryGetProperty("team_name", out _));
            Assert.False(root.TryGetProperty("manager_name", out _));
            var sal = root.GetProperty("offer_salary");
            Assert.False(sal.TryGetProperty("currency", out _));
            Assert.Equal("", sal.GetProperty("variable_rule").GetString());
        }

        // 非草稿态按 section="contract" 更新，绝不传非法字段或锁定条件字段
        var caseDto = new OnboardingCaseDto
        {
            Id = "case-1",
            Status = OnboardingStatus.Provisioning,
            Version = 3,
            CandidateName = "林小雨",
            Contract = new EmployeeContractDto
            {
                Id = "ct-1",
                LegalEntity = "永箔科技有限公司",
                ContractType = "fixed_term",
                StartDate = "2026-12-15",
                AttachmentNames = ["合同扫描件.pdf"],
                Version = 1
            }
        };
        await api.Onboarding.UpdateCaseAsync("case-1", caseDto, section: "contract");

        using (var doc = JsonDocument.Parse(captured[1].Body))
        {
            var root = doc.RootElement;
            Assert.Equal(3, root.GetProperty("version").GetInt32());
            Assert.False(root.TryGetProperty("candidate_name", out _));
            Assert.False(root.TryGetProperty("id", out _));
            var ct = root.GetProperty("contract");
            Assert.False(ct.TryGetProperty("id", out _));
            Assert.False(ct.TryGetProperty("attachment_names", out _));
            Assert.Equal("合同扫描件.pdf", ct.GetProperty("attachments")[0].GetString());
        }
    }

    [Fact]
    public async Task ProvisionAccount_SendsVersionAndIntegerImGroupsAndParsesNumericActorIds()
    {
        string capturedBody = "";
        using var api = Client(async req =>
        {
            capturedBody = req.Content != null ? await req.Content.ReadAsStringAsync() : "";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":{"mode":"auto","user_id":512,"username":"linxiaoyu","employee_no":1090,"one_time_password":"TempPassword123","assigned_roles":["operator"],"assigned_shop_ids":[101,"202"],"assigned_im_groups":[11,22],"provisioned_by":7,"provisioned_at":"2026-12-09T07:00:00Z"}}""",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        var res = await api.Onboarding.ProvisionAccountAsync("case-1", new AccountProvisionRequestDto
        {
            Version = 4,
            Mode = "auto",
            Roles = ["operator"],
            ShopIds = ["101"],
            ImGroups = ["11", "22", "invalid"]
        });

        using (var doc = JsonDocument.Parse(capturedBody))
        {
            Assert.Equal(4, doc.RootElement.GetProperty("version").GetInt32());
            var groups = doc.RootElement.GetProperty("im_groups");
            Assert.Equal(2, groups.GetArrayLength());
            Assert.Equal(JsonValueKind.Number, groups[0].ValueKind);
            Assert.Equal(11, groups[0].GetInt64());
        }

        Assert.Equal("7", res.ProvisionedBy);
        Assert.Equal(["101", "202"], res.AssignedShopIds);
        Assert.Equal(["11", "22"], res.AssignedImGroups);
    }

    [Fact]
    public async Task SessionLogin_DetectsMustChangePasswordWithoutCallingAuthMeAndRotatesPassword()
    {
        var paths = new List<(HttpMethod Method, string Path, string Body)>();
        using var api = Client(async req =>
        {
            var body = req.Content != null ? await req.Content.ReadAsStringAsync() : "";
            paths.Add((req.Method, req.RequestUri!.AbsolutePath, body));

            if (req.RequestUri.AbsolutePath == "/v1/auth/login")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"data":{"user":{"id":512,"username":"linxiaoyu","display_name":"林小雨","must_change_password":true},"session":{"session_id":"s1","token":"t1"}}}""",
                        Encoding.UTF8,
                        "application/json")
                };
            }
            if (req.Method == HttpMethod.Put && req.RequestUri.AbsolutePath == "/v1/auth/password")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":{"message":"ok"}}""", Encoding.UTF8, "application/json") };

            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        });

        var mce = await Assert.ThrowsAsync<MustChangePasswordException>(() => api.Session.LoginAsync("linxiaoyu", "TempPass123"));
        Assert.Equal("linxiaoyu", mce.Username);
        Assert.Equal("林小雨", mce.DisplayName);
        Assert.Single(paths); // 绝不能在 must_change_password=true 时去调 /v1/auth/me

        await api.Session.ChangePasswordAsync("TempPass123", "NewStrongPass999");
        Assert.Equal(2, paths.Count);
        Assert.Equal(HttpMethod.Put, paths[1].Method);
        Assert.Equal("/v1/auth/password", paths[1].Path);
        using var bodyDoc = JsonDocument.Parse(paths[1].Body);
        Assert.Equal("TempPass123", bodyDoc.RootElement.GetProperty("old_password").GetString());
        Assert.Equal("NewStrongPass999", bodyDoc.RootElement.GetProperty("new_password").GetString());
        Assert.Equal("NewStrongPass999", bodyDoc.RootElement.GetProperty("confirm").GetString());
    }
}
