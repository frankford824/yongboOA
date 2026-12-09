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
}
