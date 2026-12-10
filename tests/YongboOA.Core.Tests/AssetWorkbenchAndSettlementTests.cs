using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Xunit;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.Core.Tests;

public sealed class AssetWorkbenchAndSettlementTests
{
    private sealed class MockHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> _responder;
        public List<(HttpMethod Method, Uri Uri, string? Body)> Captured { get; } = [];

        public MockHandler(Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> responder) => _responder = responder;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = null;
            if (request.Content != null)
                body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Captured.Add((request.Method, request.RequestUri!, body));
            return await _responder(request, body).ConfigureAwait(false);
        }
    }

    private static HttpResponseMessage JsonResp(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static YongboApiException MakeApiEx(HttpStatusCode status, string code, string msg, TimeSpan? retryAfter = null) =>
        new(new ApiErrorInfo(status, code, msg, "trace-test", "POST", "/test", [], retryAfter));

    // =========================================================================
    // 1. UploadRateLimiter: 仅对 HTTP 429 指数退避重试，非 429 立即透传
    // =========================================================================
    [Fact]
    public async Task UploadRateLimiter_RetriesHttp429AndSucceeds()
    {
        var limiter = new UploadRateLimiter(maxRetries: 3, recoveryWindowMs: 50, recoverySpacingMs: 5, baseDelayMs: 10);
        var attempts = 0;

        var result = await limiter.ExecuteAsync(_ =>
        {
            attempts++;
            if (attempts < 3)
                throw MakeApiEx(HttpStatusCode.TooManyRequests, "rate_limited", "请稍后再试", TimeSpan.FromMilliseconds(10));
            return Task.FromResult("ok");
        });

        Assert.Equal("ok", result);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task UploadRateLimiter_DoesNotRetryNon429Errors()
    {
        var limiter = new UploadRateLimiter(maxRetries: 3, baseDelayMs: 10);
        var attempts = 0;

        await Assert.ThrowsAsync<YongboApiException>(async () =>
        {
            await limiter.ExecuteAsync<string>(_ =>
            {
                attempts++;
                throw MakeApiEx(HttpStatusCode.InternalServerError, "server_error", "boom");
            });
        });

        Assert.Equal(1, attempts);
    }

    // =========================================================================
    // 2. DriveUploadPlanner: 安全过滤、无限层级递归扫描、按顶层目录计件分组、跨月识别
    // =========================================================================
    [Theory]
    [InlineData("design/main.psd", true)]
    [InlineData("作品A/子目录/深层/图1.png", true)]
    [InlineData(".DS_Store", false)]
    [InlineData("folder/.hidden/a.png", false)]
    [InlineData("folder/Thumbs.db", false)]
    [InlineData("__MACOSX/._a.png", false)]
    [InlineData("@eaDir/thumb.jpg", false)]
    [InlineData("#recycle/old.psd", false)]
    [InlineData("../escape.txt", false)]
    public void DriveUploadPlanner_IsSafeDriveUploadPath(string path, bool expected)
    {
        Assert.Equal(expected, DriveUploadPlanner.IsSafeDriveUploadPath(path));
    }

    [Fact]
    public void DriveUploadPlanner_RecursiveEnumerationExceeds20FilesAndFiltersJunk()
    {
        var root = Path.Combine(Path.GetTempPath(), "yongbo_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var subA = Path.Combine(root, "作品A", "精修", "三层子目录");
            var subB = Path.Combine(root, "作品B");
            var junkDir = Path.Combine(root, "__MACOSX");
            Directory.CreateDirectory(subA);
            Directory.CreateDirectory(subB);
            Directory.CreateDirectory(junkDir);

            // 创建 25 个有效嵌套文件（验证彻底移除原 .Take(20) 截断）
            for (var i = 1; i <= 15; i++)
                File.WriteAllText(Path.Combine(subA, $"a_{i}.png"), "content");
            for (var i = 1; i <= 10; i++)
                File.WriteAllText(Path.Combine(subB, $"b_{i}.jpg"), "content");

            // 垃圾文件与空文件
            File.WriteAllText(Path.Combine(root, ".DS_Store"), "junk");
            File.WriteAllText(Path.Combine(subB, "Thumbs.db"), "junk");
            File.WriteAllText(Path.Combine(junkDir, "x.png"), "junk");
            File.WriteAllBytes(Path.Combine(subB, "empty.png"), []);

            var (valid, skipped) = DriveUploadPlanner.EnumerateLocalFolderRecursive(root);
            Assert.Equal(25, valid.Count);
            Assert.True(skipped >= 4);
            Assert.All(valid, c => Assert.DoesNotContain(".DS_Store", c.RelativePath));
            Assert.Contains(valid, c => c.RelativePath.Contains("作品A/精修/三层子目录/a_15.png"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DriveUploadPlanner_GroupsPieceworkByTopFolder()
    {
        var items = new List<UploadedSessionItem>
        {
            new("1", "作品A/图1.png", "s1", "b1", null),
            new("2", "作品A/细节/图2.png", "s2", "b1", null),
            new("3", "作品B/主图.psd", "s3", "b1", null),
            new("4", "单图.jpg", "s4", "b1", null)
        };

        var groups = DriveUploadPlanner.GroupPieceworkItems(items);
        Assert.Equal(3, groups.Count);
        Assert.Contains(groups, g => g.IsFolder && g.Key.Contains("作品a", StringComparison.OrdinalIgnoreCase) && g.Items.Count == 2);
        Assert.Contains(groups, g => g.IsFolder && g.Key.Contains("作品b", StringComparison.OrdinalIgnoreCase) && g.Items.Count == 1);
        Assert.Contains(groups, g => !g.IsFolder && g.Items.Count == 1 && g.Items[0].SessionId == "s4");
    }

    [Fact]
    public void DriveUploadPlanner_DetectsMonthRolloverError()
    {
        var ex = MakeApiEx(HttpStatusCode.Conflict, "month_rollover_confirmation_required", "业务月份已切换，请确认");
        Assert.True(DriveUploadPlanner.IsMonthRolloverConfirmationRequired(ex));

        var ex2 = MakeApiEx(HttpStatusCode.BadRequest, "bad_request", "普通错误");
        Assert.False(DriveUploadPlanner.IsMonthRolloverConfirmationRequired(ex2));
    }

    // =========================================================================
    // 3. WorkbenchDriveClient: SubmitUploadedSessionsAsync 闭环（修复 P0 断链）
    // =========================================================================
    [Fact]
    public async Task WorkbenchDriveClient_SubmitUploadedSessionsPostsGroupedItemsToSubmissionsEndpoint()
    {
        var mock = new MockHandler((req, _) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("/v1/asset-workbench/submissions", req.RequestUri!.AbsolutePath);
            return Task.FromResult(JsonResp("""{"data":{"submission":{"id":901,"submission_no":"SUB-202612-001","status":"submitted"}}}""", HttpStatusCode.Created));
        });

        using var api = new YongboApiFacade("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => mock);
        var res = await api.Workbench.SubmitUploadedSessionsAsync(
            [
                new UploadedSessionItem("1", "款A/主图.psd", "sess-1", "batch-1", null),
                new UploadedSessionItem("2", "款A/详情.jpg", "sess-2", "batch-1", null),
                new UploadedSessionItem("3", "款B/主图.psd", "sess-3", "batch-1", null)
            ],
            difficultyClass: "A",
            orderNo: "ORD-888",
            notes: "整套上传",
            expectedBusinessMonth: "2026-12",
            monthRolloverAck: true);

        Assert.NotNull(res?.Submission);
        Assert.Equal("SUB-202612-001", res!.Submission!.SubmissionNo);
        Assert.Single(mock.Captured);

        using var doc = JsonDocument.Parse(mock.Captured[0].Body!);
        Assert.Equal("2026-12", doc.RootElement.GetProperty("expected_business_month").GetString());
        Assert.True(doc.RootElement.GetProperty("month_rollover_ack").GetBoolean());
        var items = doc.RootElement.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength()); // 款A（2会话） + 款B（1会话）
    }

    // =========================================================================
    // 4. WorkbenchSettlementClient: 403 隐藏态精确区分 + SafeDecimalConverter 脱敏容错
    // =========================================================================
    [Fact]
    public async Task WorkbenchSettlementClient_Distinguishes403HiddenFromVisible()
    {
        var mock = new MockHandler((_, _) => Task.FromResult(JsonResp(
            """{"code":"settlement_hidden","message":"当前账号的结算金额已隐藏"}""",
            HttpStatusCode.Forbidden)));

        using var api = new YongboApiFacade("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customBusinessHandlerFactory: () => mock);
        var result = await api.WorkbenchSettlement.GetMySettlementCheckedAsync();

        Assert.Equal(MySettlementAccessState.HiddenByPolicy, result.State);
        Assert.Null(result.Data);
        Assert.Contains("隐藏", result.Message);
    }

    [Fact]
    public void SafeDecimalConverter_HandlesMaskedEmptyStringsAndNulls()
    {
        const string json = """
        {
            "business_month": "2026-12",
            "item_count": 12,
            "page_count": 24,
            "gross_amount": "",
            "deduction_amount": null,
            "net_amount": "188.50",
            "actual_net_amount": ""
        }
        """;
        var dto = JsonSerializer.Deserialize<WorkbenchMySettlementMonthFullDto>(json);
        Assert.NotNull(dto);
        Assert.Equal(0m, dto!.GrossAmount);
        Assert.Equal(0m, dto.DeductionAmount);
        Assert.Equal(188.50m, dto.NetAmount);
        Assert.Null(dto.ActualNetAmount);
    }

    // =========================================================================
    // 5. MediaDeliveryClient: 内网探测/HEAD校验 + 409/410严格报错
    // =========================================================================
    [Fact]
    public async Task MediaDeliveryClient_LanReadyAndHead200ReturnsLanUrl()
    {
        var apiMock = new MockHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/assets/media/capabilities")
                return Task.FromResult(JsonResp("""{"data":{"lan_available":true,"gateway_id":"company-nas","gateway_url":"https://media-cache.yongbo.cloud"}}"""));
            if (req.RequestUri.AbsolutePath == "/v1/assets/media/delivery")
                return Task.FromResult(JsonResp("""{"data":{"state":"ready","download_url":"https://media-cache.yongbo.cloud/obj/123.jpg","lan_delivery":{"gateway_id":"company-nas","url":"https://media-cache.yongbo.cloud/obj/123.jpg"},"cloud_delivery":{"url":"https://oss.example.com/123.jpg"}}}"""));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var probeMock = new MockHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/edge/v1/ping")
                return Task.FromResult(JsonResp("""{"gateway_id":"company-nas","status":"ready"}"""));
            if (req.Method == HttpMethod.Head)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customHandlerFactory: () => apiMock);
        using var client = new MediaDeliveryClient(transport, probeMock);
        client.LanEnabled = true;

        var info = await client.ResolveMediaAccessAsync(new MediaAccessRequestDto
        {
            ResourceKind = "workbench_file",
            ResourceId = "123",
            Purpose = "preview",
            Rendition = "thumb"
        });

        Assert.True(info.UsedLan);
        Assert.Equal("https://media-cache.yongbo.cloud/obj/123.jpg", info.DownloadUrl);
    }

    [Fact]
    public async Task MediaDeliveryClient_DoesNotSilentlyFallbackOnHttp410()
    {
        var apiMock = new MockHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/assets/media/capabilities")
                return Task.FromResult(JsonResp("""{"data":{"lan_available":true,"gateway_id":"company-nas","gateway_url":"https://media-cache.yongbo.cloud"}}"""));
            if (req.RequestUri.AbsolutePath == "/v1/assets/media/delivery")
                return Task.FromResult(JsonResp("""{"data":{"state":"ready","download_url":"https://media-cache.yongbo.cloud/obj/gone.jpg","lan_delivery":{"gateway_id":"company-nas","url":"https://media-cache.yongbo.cloud/obj/gone.jpg"},"cloud_delivery":{"url":"https://oss.example.com/gone.jpg"}}}"""));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var probeMock = new MockHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/edge/v1/ping")
                return Task.FromResult(JsonResp("""{"gateway_id":"company-nas","status":"ready"}"""));
            if (req.Method == HttpMethod.Head)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Gone));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customHandlerFactory: () => apiMock);
        using var client = new MediaDeliveryClient(transport, probeMock);
        client.LanEnabled = true;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ResolveMediaAccessAsync(new MediaAccessRequestDto
        {
            ResourceKind = "workbench_file",
            ResourceId = "410",
            Purpose = "download",
            Rendition = "original"
        }));
        Assert.Contains("不可用", ex.Message);
    }

    [Fact]
    public async Task MediaDeliveryClient_FallsBackToCloudOnTransient502()
    {
        var apiMock = new MockHandler((req, body) =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/assets/media/capabilities")
                return Task.FromResult(JsonResp("""{"data":{"lan_available":true,"gateway_id":"company-nas","gateway_url":"https://media-cache.yongbo.cloud"}}"""));
            if (req.RequestUri.AbsolutePath == "/v1/assets/media/delivery")
            {
                if (body != null && body.Contains("\"delivery\":\"cloud\""))
                    return Task.FromResult(JsonResp("""{"data":{"state":"ready","download_url":"https://oss.example.com/fallback.jpg","cloud_delivery":{"url":"https://oss.example.com/fallback.jpg"}}}"""));
                return Task.FromResult(JsonResp("""{"data":{"state":"ready","download_url":"https://media-cache.yongbo.cloud/obj/502.jpg","lan_delivery":{"gateway_id":"company-nas","url":"https://media-cache.yongbo.cloud/obj/502.jpg"},"cloud_delivery":{"url":"https://oss.example.com/fallback.jpg"}}}"""));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var probeMock = new MockHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/edge/v1/ping")
                return Task.FromResult(JsonResp("""{"gateway_id":"company-nas","status":"ready"}"""));
            if (req.Method == HttpMethod.Head)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customHandlerFactory: () => apiMock);
        using var client = new MediaDeliveryClient(transport, probeMock);
        client.LanEnabled = true;

        var info = await client.ResolveMediaAccessAsync(new MediaAccessRequestDto
        {
            ResourceKind = "workbench_file",
            ResourceId = "502",
            Purpose = "preview",
            Rendition = "thumb"
        });

        Assert.False(info.UsedLan);
        Assert.Equal("https://oss.example.com/fallback.jpg", info.DownloadUrl);
    }

    // =========================================================================
    // 6. SpreadsheetExportHelper: 多 Sheet OpenXML .xlsx 与 UTF-8 BOM CSV 导出
    // =========================================================================
    [Fact]
    public void SpreadsheetExportHelper_BuildsValidMultiSheetXlsxAndBomCsv()
    {
        var xlsx = SpreadsheetExportHelper.BuildXlsx([
            new SheetSpec("汇总表", ["姓名", "金额", "备注"], [["张三", "123.45", "A&B <测试>"]]),
            new SheetSpec("难度明细", ["难度", "件数"], [["S", "5"]])
        ]);

        using var ms = new MemoryStream(xlsx);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));

        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(), Encoding.UTF8);
        var xml = reader.ReadToEnd();
        Assert.Contains("张三", xml);
        Assert.Contains("A&amp;B &lt;测试&gt;", xml);

        var csv = SpreadsheetExportHelper.BuildCsvUtf8Bom(["列1", "列2"], [["含,逗号", "含\"引号"]]);
        Assert.Equal(0xEF, csv[0]);
        Assert.Equal(0xBB, csv[1]);
        Assert.Equal(0xBF, csv[2]);
        var csvText = Encoding.UTF8.GetString(csv, 3, csv.Length - 3);
        Assert.Contains("\"含,逗号\"", csvText);
        Assert.Contains("\"含\"\"引号\"", csvText);
    }

    // =========================================================================
    // 7. 最近 50 次发布对齐回归测试：PieceworkGross 口径 / 删除溯源游标 / 多选分类 / 跨目录提交
    // =========================================================================
    [Fact]
    public void PieceworkGross_ReconcilesNormalAndSupplementAmounts()
    {
        var supplementOnly = new SettlementPayrollRowDto { RowType = "supplement_piecework", GrossAmount = 0m, SupplementAmount = 185.50m };
        Assert.Equal(185.50m, supplementOnly.PieceworkGross);

        var combined = new SettlementReportRowDto { RowType = "total", GrossAmount = 1200.10m, SupplementAmount = 99.90m };
        Assert.Equal(1300.00m, combined.PieceworkGross);
    }

    [Fact]
    public async Task DeletionTraces_DriveMultiCategory_AndSupplementsFilters_MatchServerContracts()
    {
        var capturedUrls = new List<string>();
        var mock = new MockHandler((req, _) =>
        {
            capturedUrls.Add(req.RequestUri!.PathAndQuery);
            if (req.RequestUri.AbsolutePath == "/v1/asset-workbench/events")
            {
                return Task.FromResult(JsonResp("""{"data":[{"id":99,"event_type":"file.deleted","reason":"重复上传","created_at":"2026-12-09T08:00:00Z","deletion_trace":{"submission_no":"SUB-1","filename":"a.psd","business_month":"2026-12"}}],"meta":{"total":1}}"""));
            }
            if (req.RequestUri.AbsolutePath == "/v1/asset-workbench/drive/files")
                return Task.FromResult(JsonResp("""{"data":[],"meta":{"total":0}}"""));
            if (req.RequestUri.AbsolutePath == "/v1/asset-workbench/settlement/supplements")
                return Task.FromResult(JsonResp("""{"data":[],"meta":{"total":0}}"""));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, customHandlerFactory: () => mock);
        var admin = new WorkbenchAdminClient(transport);
        var drive = new WorkbenchDriveClient(transport, new TransferClient(transport));
        var settle = new WorkbenchSettlementClient(transport);

        var traces = await admin.ListAllDeletionTracesAsync(date: "2026-12-09");
        Assert.Single(traces);
        Assert.Contains(capturedUrls, u => u.Contains("view=deletions") && u.Contains("date=2026-12-09"));

        await drive.ListDriveFilesFullAsync(dirIds: [3, 5], supplementDate: "2026-12-05", workerType: "parttime");
        Assert.Contains(capturedUrls, u => u.Contains("dir_ids=3%2C5") && u.Contains("supplement_date=2026-12-05") && u.Contains("worker_type=parttime"));

        await settle.ListSupplementsAsync(businessMonth: "2026-12", difficultyClass: "B", orderNo: "ORD-9", status: "active", supplementDateFrom: "2026-12-01", supplementDateTo: "2026-12-10");
        Assert.Contains(capturedUrls, u => u.Contains("difficulty_class=B") && u.Contains("order_no=ORD-9") && u.Contains("supplement_date_from=2026-12-01"));
    }

    [Fact]
    public void ApiErrorInfo_ExtractsPayeeUserIdFromDetailsJson()
    {
        var raw = """{"error":{"code":"INVALID_STATE_TRANSITION","message":"Payee payout profile is incomplete; confirm is blocked.","details":{"batch_id":12,"payee_user_id":456}}}""";
        var info = YongboApiException.ParseError(HttpStatusCode.Conflict, "POST", "/v1/asset-workbench/settlement/batches/{id}/confirm", raw, "tr-1");
        Assert.Equal(456L, info.TryGetDetailInt64("payee_user_id"));
        Assert.Equal(12L, info.TryGetDetailInt64("batch_id"));
    }

    [Fact]
    public void NotificationHelper_SortsByTimePriorityAndFormatsRelativeTime()
    {
        var now = new DateTimeOffset(2026, 12, 10, 16, 50, 0, TimeSpan.FromHours(8));
        Assert.Equal("刚刚", NotificationHelper.FormatRelativeTime(now.AddSeconds(-20), now));
        Assert.Equal("15 分钟前", NotificationHelper.FormatRelativeTime(now.AddMinutes(-15), now));
        Assert.Equal("今天 09:30", NotificationHelper.FormatRelativeTime(new DateTimeOffset(2026, 12, 10, 9, 30, 0, TimeSpan.FromHours(8)), now));
        Assert.Equal("昨天 18:10", NotificationHelper.FormatRelativeTime(new DateTimeOffset(2026, 12, 9, 18, 10, 0, TimeSpan.FromHours(8)), now));
        Assert.Equal("08-06 17:28", NotificationHelper.FormatRelativeTime(new DateTimeOffset(2026, 8, 6, 17, 28, 0, TimeSpan.FromHours(8)), now));
        Assert.Equal("2025-12-31 23:00", NotificationHelper.FormatRelativeTime(new DateTimeOffset(2025, 12, 31, 23, 0, 0, TimeSpan.FromHours(8)), now));

        Assert.Equal(NotificationPriority.Urgent, NotificationHelper.InferPriority("main", "sku_sync_failed", "SKU 同步失败提醒", "", false));
        Assert.Equal(NotificationPriority.High, NotificationHelper.InferPriority("finance", "approval", "报销审批", "", true));
        Assert.Equal(NotificationPriority.Normal, NotificationHelper.InferPriority("main", "welcome", "系统消息", "", false));

        var items = new List<NotificationItem>
        {
            new() { Id = "old", CreatedAt = now.AddMonths(-4), Priority = NotificationPriority.Urgent, IsRead = true },
            new() { Id = "new", CreatedAt = now.AddMinutes(-5), Priority = NotificationPriority.High, IsRead = false },
            new() { Id = "mid", CreatedAt = now.AddDays(-1), Priority = NotificationPriority.Normal, IsRead = false }
        };
        var byTime = NotificationHelper.SortNotifications(items, "time");
        Assert.Equal(["new", "mid", "old"], byTime.Select(x => x.Id).ToArray());

        var byPrio = NotificationHelper.SortNotifications(items, "priority");
        Assert.Equal(["old", "new", "mid"], byPrio.Select(x => x.Id).ToArray());
    }
}
