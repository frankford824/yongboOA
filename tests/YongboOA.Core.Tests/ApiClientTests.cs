using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xunit;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.Core.Tests;

public sealed class ApiClientTests
{
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> _responder;
        public List<(HttpMethod Method, Uri Uri, Dictionary<string, string> Headers, string? Body)> Captured { get; } = [];

        public MockHttpHandler(Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> responder)
            => _responder = responder;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = null;
            if (request.Content != null)
                body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in request.Headers)
                headers[h.Key] = string.Join(", ", h.Value);
            if (request.Content != null)
            {
                foreach (var h in request.Content.Headers)
                    headers[h.Key] = string.Join(", ", h.Value);
            }

            Captured.Add((request.Method, request.RequestUri!, headers, body));
            return await _responder(request, body).ConfigureAwait(false);
        }
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode code = HttpStatusCode.OK, string? traceId = null, string? etag = null)
    {
        var resp = new HttpResponseMessage(code)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(traceId))
            resp.Headers.TryAddWithoutValidation("X-Trace-ID", traceId);
        if (!string.IsNullOrWhiteSpace(etag))
            resp.Headers.ETag = new EntityTagHeaderValue(etag);
        return resp;
    }

    [Fact]
    public async Task NewProductTaskSendsAllSkuRowsAndKeepsSharedReference()
    {
        var mock = new MockHttpHandler((_, _) => Task.FromResult(JsonResponse("""{"data":{"id":100,"task_no":"QA-100"}}""", HttpStatusCode.Created)));
        using var api = new YongboApiFacade("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie,
            customBusinessHandlerFactory: () => mock);
        var draft = new TaskComposeDraft
        {
            Key = "qa-stable-key", Product = "样张 A", Style = "STYLE-1", Requirement = "合成测试图片",
            ExtraSkuNames = ["样张 B", "样张 C"], Due = DateTimeOffset.UtcNow.AddDays(1), DesignerId = 1,
            SyncErpOnCreate = false,
            References = [JsonSerializer.Deserialize<JsonElement>("""{"asset_id":"qa-ref"}""")]
        };

        var created = await api.Tasks.CreateProductTask(draft, CancellationToken.None);

        Assert.Equal(100, created.Id);
        var captured = Assert.Single(mock.Captured);
        Assert.Equal("/v1/tasks", captured.Uri.AbsolutePath);
        using var body = JsonDocument.Parse(captured.Body!);
        var payload = body.RootElement;
        Assert.Equal("multiple", payload.GetProperty("batch_sku_mode").GetString());
        Assert.Equal(new[] { "样张 A", "样张 B", "样张 C" },
            payload.GetProperty("batch_items").EnumerateArray().Select(item => item.GetProperty("product_name").GetString()).ToArray());
        Assert.Equal("qa-ref", payload.GetProperty("reference_file_refs")[0].GetProperty("asset_id").GetString());
        Assert.Equal(1, payload.GetProperty("designer_id").GetInt64());
        Assert.False(payload.GetProperty("sync_erp_on_create").GetBoolean());
    }

    [Fact]
    public async Task OaCookieLogin_SendsOriginAndOaV2Header_AndHydratesIdentity()
    {
        var mock = new MockHttpHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/v1/auth/login" => JsonResponse("""{"data":{"user":{"id":101,"username":"linhe","display_name":"林禾","roles":["designer"]}}}"""),
                "/v1/auth/me" => JsonResponse("""{"data":{"user":{"id":101,"username":"linhe","display_name":"林禾","department":"视觉设计组","roles":["designer"]}}}"""),
                "/oa-api/me" => JsonResponse("""{"data":{"id":101,"name":"林禾","department":"视觉设计组","actions":{"finance.approve":true}}}"""),
                "/v1/asset-workbench/entry" => JsonResponse("""{"data":{"state":"ready"}}"""),
                "/v1/asset-workbench/bootstrap" => JsonResponse("""{"data":{"is_admin":false,"capabilities":["upload","drive.read"]}}"""),
                _ => JsonResponse("""{"error":{"code":"NOT_FOUND","message":"not found"}}""", HttpStatusCode.NotFound)
            });
        });

        using var api = new YongboApiFacade(
            "https://oa.yongbo.cloud",
            ApiAuthMode.UnifiedOaCookie,
            customBusinessHandlerFactory: () => mock);

        var snap = await api.Session.LoginAsync("linhe", "secret-pass");

        Assert.Equal(101, snap.User.Id);
        Assert.Equal("林禾", snap.User.EffectiveName);
        Assert.Equal("视觉设计组", snap.User.Department);
        Assert.NotNull(snap.OaActor);
        Assert.True(snap.OaActor!.HasAction("finance.approve"));
        Assert.Equal("ready", snap.WorkbenchEntry?.State);
        Assert.Contains("upload", snap.WorkbenchBootstrap!.Capabilities);

        var loginReq = mock.Captured.First(c => c.Uri.AbsolutePath == "/v1/auth/login");
        Assert.Equal("https://oa.yongbo.cloud", loginReq.Headers["Origin"]);
        Assert.Equal("v2", loginReq.Headers["X-OA-Error-Format"]);
        Assert.False(loginReq.Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task MainBearerLogin_AttachesBearerToken_WithoutOriginHeader()
    {
        var mock = new MockHttpHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/v1/auth/login" => JsonResponse("""{"data":{"user":{"id":202,"username":"shenqing","display_name":"沈青","roles":["auditor"]},"session":{"token":"tok-live-123"}}}"""),
                "/v1/auth/me" => JsonResponse("""{"data":{"id":202,"username":"shenqing","display_name":"沈青","roles":["auditor"]}}"""),
                "/v1/asset-workbench/entry" => JsonResponse("""{"data":{"state":"disabled","message":"仅设计师可用"}}"""),
                _ => JsonResponse("""{}""", HttpStatusCode.NotFound)
            });
        });

        using var api = new YongboApiFacade(
            "https://yongbo.cloud",
            ApiAuthMode.MainBearer,
            customBusinessHandlerFactory: () => mock);

        var snap = await api.Session.LoginAsync("shenqing", "secret-pass");
        Assert.Equal("沈青", snap.User.EffectiveName);

        var meReq = mock.Captured.First(c => c.Uri.AbsolutePath == "/v1/auth/me");
        Assert.Equal("Bearer tok-live-123", meReq.Headers["Authorization"]);
        Assert.False(meReq.Headers.ContainsKey("Origin"));
    }

    [Fact]
    public async Task Html200Fallback_IsRejectedWithUnexpectedMediaType()
    {
        var mock = new MockHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<!doctype html><html><body>Login Page</body></html>", Encoding.UTF8, "text/html")
            }));

        using var api = new YongboApiFacade("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => mock);

        var ex = await Assert.ThrowsAsync<YongboApiException>(() => api.Tasks.ListTasksAsync());
        Assert.Equal("UNEXPECTED_MEDIA_TYPE", ex.ErrorCode);
    }

    [Fact]
    public async Task ErrorParsing_HandlesOaLegacyConflictAnd401Event()
    {
        var unauthorizedTriggered = false;
        var mock = new MockHttpHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("decision"))
                return Task.FromResult(JsonResponse("""{"error":"单据版本已变更","code":"CONFLICT"}""", HttpStatusCode.Conflict, traceId: "trace-409-xyz"));

            return Task.FromResult(JsonResponse("""{"error":{"code":"UNAUTHORIZED","message":"登录已过期","trace_id":"trace-401-abc"}}""", HttpStatusCode.Unauthorized));
        });

        using var api = new YongboApiFacade("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => mock);
        api.Transport.UnauthorizedObserved += _ => unauthorizedTriggered = true;

        var conflictEx = await Assert.ThrowsAsync<YongboApiException>(() =>
            api.Finance.DecideDocumentAsync("DOC-1", new OaFinanceDecisionRequestDto { Decision = "approve", Current = 1, Version = 3 }));
        Assert.True(conflictEx.IsConflict);
        Assert.Equal("trace-409-xyz", conflictEx.TraceId);

        var unauthEx = await Assert.ThrowsAsync<YongboApiException>(() => api.Tasks.ListTasksAsync());
        Assert.True(unauthEx.IsUnauthorized);
        Assert.True(unauthorizedTriggered);
        Assert.Equal("trace-401-abc", unauthEx.TraceId);
    }

    [Fact]
    public async Task ReturnTaskToDesign_SendsWorkflowRevisionIdempotencyKeyAndReason()
    {
        var mock = new MockHttpHandler((_, _) =>
            Task.FromResult(JsonResponse("""{"data":{"task_id":88,"workflow_revision":5,"groups":[]}}""")));

        using var api = new YongboApiFacade("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => mock);

        var bundle = await api.Tasks.ReturnTaskToDesignAsync(88, 4, "图2标题压出血线", idempotencyKey: "idem-88-4");
        Assert.Equal(5, bundle?.WorkflowRevision);

        var req = mock.Captured.Single();
        Assert.Equal("/v1/tasks/88/audit/decision", req.Uri.AbsolutePath);
        using var doc = JsonDocument.Parse(req.Body!);
        Assert.Equal("return_to_design", doc.RootElement.GetProperty("decision").GetString());
        Assert.Equal(4, doc.RootElement.GetProperty("expected_workflow_revision").GetInt64());
        Assert.Equal("idem-88-4", doc.RootElement.GetProperty("idempotency_key").GetString());
        Assert.Equal("图2标题压出血线", doc.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task TransferClient_MultipartUpload_CollectsEtagsAndNeverLeaksCredentials()
    {
        var businessMock = new MockHttpHandler((_, _) => Task.FromResult(JsonResponse("{}")));
        var ossMock = new MockHttpHandler((req, _) =>
        {
            var partNo = req.RequestUri!.Query.Contains("part=2") ? "etag-part-2" : "etag-part-1";
            return Task.FromResult(JsonResponse("", HttpStatusCode.OK, etag: $"\"{partNo}\""));
        });

        using var api = new YongboApiFacade(
            "https://yongbo.cloud",
            ApiAuthMode.MainBearer,
            customBusinessHandlerFactory: () => businessMock,
            customExternalTransferHandler: ossMock);
        api.Transport.SetBearerToken("super-secret-token");

        var payload = new byte[1200];
        Random.Shared.NextBytes(payload);
        using var ms = new MemoryStream(payload);

        var plan = new OssDirectUploadPlanDto
        {
            Mode = "multipart",
            PartSize = 700,
            RequiredUploadContentType = "image/png",
            Parts =
            [
                new OssDirectUploadPartDto { PartNumber = 1, UploadUrl = "https://oss-cn-hangzhou.aliyuncs.com/bucket/key?part=1" },
                new OssDirectUploadPartDto { PartNumber = 2, UploadUrl = "https://oss-cn-hangzhou.aliyuncs.com/bucket/key?part=2" }
            ]
        };

        var reported = new List<double>();
        var progress = new Progress<double>(v => reported.Add(v));
        var parts = await api.Transfer.ExecuteOssDirectUploadAsync(plan, ms, payload.Length, progress);

        Assert.Equal(2, parts.Count);
        Assert.Equal(1, parts[0].PartNumber);
        Assert.Equal("etag-part-1", parts[0].ETag);
        Assert.Equal(2, parts[1].PartNumber);
        Assert.Equal("etag-part-2", parts[1].ETag);

        // 安全断言：绝不向 OSS 外域透传 Authorization 或 Cookie
        foreach (var cap in ossMock.Captured)
        {
            Assert.False(cap.Headers.ContainsKey("Authorization"));
            Assert.False(cap.Headers.ContainsKey("Cookie"));
            Assert.Equal("image/png", cap.Headers["Content-Type"]);
        }
    }

    [Fact]
    public void ExactMoneyAndClickHouseDecimalHelpers_PreservePrecision()
    {
        Assert.Equal(1234.56m, ApiValueHelpers.CentsToYuan(123456));
        Assert.Equal("¥1,234.56", ApiValueHelpers.FormatCents(123456));
        Assert.Equal(39860.45m, ApiValueHelpers.ParseDecimal("39860.45"));
        Assert.Null(ApiValueHelpers.ParseDecimal("invalid"));
    }

    [Fact]
    public async Task ListTasksAsync_PassesSortQueryAndDeserializesDueAndUpdatedTimes()
    {
        var mock = new MockHttpHandler((_, _) => Task.FromResult(JsonResponse("""
            {
              "data": [
                {
                  "id": 11080,
                  "task_no": "RW-20261209-A-011080",
                  "task_status": "InProgress",
                  "created_at": "2026-12-09T10:58:00+08:00",
                  "updated_at": "2026-12-09T10:59:00+08:00",
                  "due_at": "2026-12-10T10:00:00+08:00"
                }
              ],
              "pagination": { "page": 1, "page_size": 30, "total": 1 }
            }
            """)));

        using var api = new YongboApiFacade("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => mock);

        var page = await api.Tasks.ListTasksAsync(filter: "mine", sort: "-created_at", page: 1, pageSize: 30);

        var req = Assert.Single(mock.Captured);
        Assert.Equal("/v1/tasks", req.Uri.AbsolutePath);
        Assert.Contains("filter=mine", req.Uri.Query);
        Assert.Contains("sort=-created_at", req.Uri.Query);

        var item = Assert.Single(page.Data);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T10:58:00+08:00"), item.CreatedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T10:59:00+08:00"), item.UpdatedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-12-10T10:00:00+08:00"), item.DueAt);
    }

    [Fact]
    public void TaskSortCatalog_NormalizesSortAndMatchesCardTimeField()
    {
        Assert.Equal("-updated_at", TaskSortCatalog.Normalize(null));
        Assert.Equal("-updated_at", TaskSortCatalog.Normalize("unknown_sort"));
        Assert.Equal("-created_at", TaskSortCatalog.Normalize("-created_at"));
        Assert.Equal("-due_at", TaskSortCatalog.Normalize("-due_at"));
        Assert.Equal("-due_at", TaskSortCatalog.Normalize("due_at"));
        Assert.Equal("-task_no", TaskSortCatalog.Normalize("-task_no"));

        var task = new DesignTask
        {
            CreatedLabel = "12-09 10:58",
            UpdatedLabel = "12-09 11:05",
            DueLabel = "12-10 10:00"
        };
        Assert.Equal("12-09 11:05", TaskSortCatalog.GetCardTimeLabel(task, "-updated_at"));
        Assert.Equal("12-09 10:58", TaskSortCatalog.GetCardTimeLabel(task, "-created_at"));
        Assert.Equal("12-10 10:00", TaskSortCatalog.GetCardTimeLabel(task, "-due_at"));
        Assert.Equal("12-09 11:05", TaskSortCatalog.GetCardTimeLabel(task, "-task_no"));
    }

    [Fact]
    public async Task TaskDtos_TreatNaiveTimestampsAsUtcWhilePreservingExplicitOffsets()
    {
        var mock = new MockHttpHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/tasks")
            {
                return Task.FromResult(JsonResponse("""
                    {
                      "data": [
                        {
                          "id": 11084,
                          "task_no": "RW-20261209-A-011084",
                          "task_status": "InProgress",
                          "created_at": "2026-12-09T03:19:00",
                          "updated_at": "2026-12-09T11:19:00+08:00",
                          "due_at": "2026-12-10T03:00:00Z"
                        }
                      ],
                      "pagination": { "page": 1, "page_size": 30, "total": 1 }
                    }
                    """));
            }

            return Task.FromResult(JsonResponse("""
                {
                  "data": {
                    "task": {
                      "id": 11084,
                      "task_no": "RW-20261209-A-011084",
                      "task_status": "InProgress",
                      "created_at": "2026-12-09T03:19:00",
                      "updated_at": "2026-12-09T03:27:00",
                      "due_at": "2026-12-10T03:00:00Z"
                    }
                  }
                }
                """));
        });

        using var api = new YongboApiFacade("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => mock);

        var list = await api.Tasks.ListTasksAsync(sort: "-created_at");
        var item = Assert.Single(list.Data);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 3, 19, 0, TimeSpan.Zero), item.CreatedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 11, 19, 0, TimeSpan.FromHours(8)), item.UpdatedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 3, 0, 0, TimeSpan.Zero), item.DueAt);

        var detail = await api.Tasks.GetTaskDetailAsync(11084);
        Assert.NotNull(detail?.Task);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 3, 19, 0, TimeSpan.Zero), detail!.Task!.CreatedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 3, 27, 0, TimeSpan.Zero), detail.Task.UpdatedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 3, 0, 0, TimeSpan.Zero), detail.Task.DueAt);
    }

    [Fact]
    public void NormalizeMistaggedUtcTimestamp_FixesMistaggedPlus08WithoutDoubleShiftingValidBeijingTime()
    {
        var now = new DateTimeOffset(2026, 12, 9, 11, 45, 0, TimeSpan.FromHours(8));
        var updated = new DateTimeOffset(2026, 12, 9, 11, 39, 12, TimeSpan.FromHours(8));

        // 后端把 UTC 03:38:58 误贴成 +08:00，应还原为北京时间 11:38:58+08:00
        var mistagged = new DateTimeOffset(2026, 12, 9, 3, 38, 58, TimeSpan.FromHours(8));
        var fixedCreated = ApiValueHelpers.NormalizeMistaggedUtcTimestamp(mistagged, updated, now);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 11, 38, 58, TimeSpan.FromHours(8)), fixedCreated);

        // 若后端未来修复并直接发真北京时间 11:38:58+08:00，绝不能再误加 8 小时
        var alreadyBeijing = new DateTimeOffset(2026, 12, 9, 11, 38, 58, TimeSpan.FromHours(8));
        var kept = ApiValueHelpers.NormalizeMistaggedUtcTimestamp(alreadyBeijing, updated, now);
        Assert.Equal(alreadyBeijing, kept);

        // 标准 UTC (Z) 保持原值
        var standardUtc = new DateTimeOffset(2026, 12, 9, 3, 38, 58, TimeSpan.Zero);
        Assert.Equal(standardUtc, ApiValueHelpers.NormalizeMistaggedUtcTimestamp(standardUtc, updated, now));
    }
}
