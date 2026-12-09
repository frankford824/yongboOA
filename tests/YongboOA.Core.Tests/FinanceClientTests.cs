using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YongboOA.Core.Api;

namespace YongboOA.Core.Tests;

public sealed class FinanceClientTests
{
    private sealed class CaptureHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            return responder(request, LastBody);
        }
    }

    private static (FinanceClient Client, CaptureHandler Handler) CreateClient(Func<HttpRequestMessage, string?, HttpResponseMessage> responder)
    {
        var handler = new CaptureHandler(responder);
        var transport = new YongboHttpTransport("https://oa.yongbo.cloud", ApiAuthMode.UnifiedOaCookie, () => handler);
        return (new FinanceClient(transport), handler);
    }

    private static HttpResponseMessage JsonOk(object payload) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { data = payload }), Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task SaveTemplateAsync_SendsPutWithFeishuFieldsAndApprovalNodes()
    {
        var (client, handler) = CreateClient((req, _) => JsonOk(new
        {
            id = "tpl-001",
            name = "差旅费报销",
            type = "报销",
            status = "published",
            version = 1,
            channels = new[] { "person", "wallet" },
            evidence = "请附机票酒店发票",
            field_definitions = new[]
            {
                new { name = "出差目的地", type = "text", required = true }
            },
            approval_nodes = new[]
            {
                new { name = "主管审批", mode = "AND", approvers = new[] { "manager" } }
            }
        }));

        var result = await client.SaveTemplateAsync(new OaFinanceSaveTemplateRequestDto
        {
            Id = "tpl-001",
            Name = "差旅费报销",
            Type = "报销",
            Channels = ["person", "wallet"],
            Evidence = "请附机票酒店发票",
            Fields = ["出差目的地"],
            Required = ["出差目的地"],
            FieldDefinitions = [new() { Name = "出差目的地", Type = "text", Required = true }],
            Nodes = ["manager"],
            ApprovalNodes = [new() { Name = "主管审批", Mode = "AND", Approvers = ["manager"] }],
            Publish = true
        });

        Assert.NotNull(result);
        Assert.Equal(HttpMethod.Put, handler.LastRequest!.Method);
        Assert.Equal("/oa-api/finance/templates/tpl-001", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.True(result!.IsPublished);
        Assert.True(result.IsReimbursement);
        Assert.Single(result.GetEffectiveFieldDefinitions());
        Assert.Single(result.GetEffectiveApprovalNodes());
        Assert.Contains("\"publish\":true", handler.LastBody);
    }

    [Fact]
    public async Task PreviewRouteAndSubmitDocument_RoundTripCompleteDocumentAndHistory()
    {
        var step = 0;
        var (client, handler) = CreateClient((req, _) =>
        {
            step++;
            if (req.RequestUri!.AbsolutePath.EndsWith("/preview-route"))
            {
                return JsonOk(new
                {
                    steps = new[]
                    {
                        new
                        {
                            index = 0,
                            name = "部门主管",
                            mode = "AND",
                            approvers = new[] { new { id = 12L, name = "王经理", department = "运营部" } }
                        }
                    }
                });
            }
            return JsonOk(new
            {
                id = "FIN-20261208-001",
                state = "waiting",
                current = 0,
                version = 1,
                amount_cents = 158000L,
                reason = "12月上海出差差旅报销",
                channel = "person",
                holder = "张三",
                bank = "招商银行",
                account = "6225****8888",
                items = new[]
                {
                    new { category = "机票", occurred_on = "2026-12-05", amount_cents = 158000L, tax_cents = 12000L, invoice_no = "INV001", description = "往返机票" }
                },
                history = new[]
                {
                    new { action = "submit", operator_name = "张三", created_at = "2026-12-08 14:20" }
                }
            });
        });

        var preview = await client.PreviewRouteAsync("tpl-001", 158000);
        Assert.NotNull(preview);
        Assert.Single(preview!.Steps!);
        Assert.Equal("王经理", preview.Steps![0].Approvers![0].Name);

        var doc = await client.SubmitDocumentAsync(new OaFinanceSubmitDocumentRequestDto
        {
            TemplateId = "tpl-001",
            Reason = "12月上海出差差旅报销",
            Channel = "person",
            Holder = "张三",
            Bank = "招商银行",
            Account = "622500008888",
            AmountCents = 158000,
            Items = [new() { Category = "机票", OccurredOn = "2026-12-05", AmountCents = 158000, TaxCents = 12000, InvoiceNo = "INV001", Description = "往返机票" }]
        });

        Assert.Equal(2, step);
        Assert.NotNull(doc);
        Assert.Equal("FIN-20261208-001", doc!.Id);
        Assert.Single(doc.Items!);
        Assert.Equal("提交申请", doc.History![0].ActionLabel);
        Assert.Equal("对私银行卡", OaFinanceDocumentDto.ChannelLabel(doc.Channel));
    }

    [Fact]
    public async Task GrantsApproversAndPayment_HitExactOaFinancePaths()
    {
        var paths = new List<string>();
        var (client, _) = CreateClient((req, _) =>
        {
            paths.Add($"{req.Method} {req.RequestUri!.PathAndQuery}");
            if (req.RequestUri.AbsolutePath.EndsWith("/approvers/search"))
                return JsonOk(new { items = new[] { new { id = 1L, name = "系统管理员", department = "总经办", employee_no = 1001 } } });
            if (req.RequestUri.AbsolutePath.EndsWith("/grants"))
                return JsonOk(new { items = new[] { new { id = 1L, name = "系统管理员", employee_no = 1001, level = "publish", pay = true, report = true } }, total = 1, has_active_payer = true, level = "publish" });
            if (req.Method == HttpMethod.Put)
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            return JsonOk(new { id = "FIN-1", state = "paid", payment = new { date = "2026-12-08", amount_cents = 50000L, bank_reference = "TXN-8899", receipt = "file-9" } });
        });

        var approvers = await client.SearchApproversAsync("管理");
        Assert.Single(approvers.Items);

        var grants = await client.ListGrantsAsync(page: 1, pageSize: 20, q: "管理");
        Assert.Single(grants.Items);
        Assert.True(grants.Items[0].Pay);

        await client.SaveFinanceActionGrantAsync(1, pay: true, report: false);
        await client.SaveTemplateDelegateAsync(1, "publish");

        var paid = await client.RecordPaymentAsync("FIN-1", new OaFinancePaymentRequestDto
        {
            Date = "2026-12-08",
            AmountCents = 50000,
            BankReference = "TXN-8899",
            Receipt = "file-9"
        });
        Assert.Equal("paid", paid!.State);
        Assert.Equal("TXN-8899", paid.Payment!.BankReference);
        Assert.Contains("PUT /oa-api/finance/actions/1", paths);
        Assert.Contains("PUT /oa-api/finance/delegates/1", paths);
        Assert.Contains("POST /oa-api/finance/documents/FIN-1/payment", paths);
    }

    [Fact]
    public void FinanceTaxonomy_LocksExactYongbo6x35TreeAndFormatsChineseRmbUpper()
    {
        Assert.Equal(6, FinanceTaxonomy.Groups.Count);
        Assert.Equal(35, FinanceTaxonomy.Groups.Sum(g => g.Level2Items.Count));

        // 真实历史高频错配纠偏：仓储耗材必须锁定为「仓储费用」，样品运费锁定为「运费」
        Assert.Equal("仓储费用", FinanceTaxonomy.ResolveLevel1("仓储耗材"));
        Assert.Equal("运费", FinanceTaxonomy.ResolveLevel1("样品运费"));
        Assert.Equal("采购成本", FinanceTaxonomy.ResolveLevel1("外加工采购"));
        Assert.Equal("运营费用", FinanceTaxonomy.ResolveLevel1("合规认证费"));
        Assert.Equal("职工薪酬", FinanceTaxonomy.ResolveLevel1("劳务报酬"));

        var (l1, l2) = FinanceTaxonomy.ParseCategoryPath("采购成本 / 仓储耗材");
        Assert.Equal("仓储费用", l1);
        Assert.Equal("仓储耗材", l2);

        // 财务中文大写金额校验（对照 2026 真实企微财务单据）
        Assert.Equal("零元整", FinanceTaxonomy.ToChineseRmbUpper(0));
        Assert.Equal("壹万元整", FinanceTaxonomy.ToChineseRmbUpper(1_000_000));
        Assert.Equal("壹万陆仟陆佰叁拾叁元柒角整", FinanceTaxonomy.ToChineseRmbUpper(1_663_370));
        Assert.Equal("肆佰壹拾柒元伍角陆分", FinanceTaxonomy.ToChineseRmbUpper(41_756));
        Assert.Equal("壹佰零伍元零伍分", FinanceTaxonomy.ToChineseRmbUpper(10_505));
    }

    [Fact]
    public async Task LiveBackendContracts_CategoriesCountsAndLookupBatch_ParseCleanly()
    {
        var (client, handler) = CreateClient((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/oa-api/finance/categories")
                return JsonOk(new { groups = new[] { new { l1 = "采购成本", l2 = new[] { "采购货款", "定制打样" } } } });
            if (req.RequestUri.AbsolutePath == "/oa-api/finance/documents/counts")
                return JsonOk(new { todo = 3, mine = 5, done = 12, cc = 1, pay = 2, all = 21 });
            if (req.RequestUri.AbsolutePath == "/oa-api/orders/lookup-batch")
                return JsonOk(new
                {
                    items = new object[]
                    {
                        new
                        {
                            online_order_no = "3317046961282015977",
                            order_id = "17770659",
                            shop_id = "17626029",
                            shop_name = "汪学成-天猫喜必顺旗舰店",
                            platform = "淘宝天猫",
                            order_amount_cents = 1390L,
                            matched = true,
                            is_brush = false,
                            duplicate_risk = true,
                            already_linked_documents = new[] { new { id = "FIN-20261208-009", state = "waiting" } }
                        },
                        new
                        {
                            online_order_no = "AMBIGUOUS-1",
                            matched = false,
                            ambiguous = true
                        }
                    }
                });
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cats = await client.GetCategoriesAsync();
        Assert.Single(cats);
        Assert.Equal("采购成本", cats[0].L1);
        Assert.Equal(2, cats[0].L2.Count);

        var counts = await client.GetDocumentCountsAsync();
        Assert.NotNull(counts);
        Assert.Equal(3, counts!.Todo);
        Assert.Equal(21, counts.All);

        var looked = await client.LookupOrdersAsync(["3317046961282015977", "AMBIGUOUS-1"]);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal(2, looked.Count);
        Assert.True(looked[0].Matched);
        Assert.Equal("汪学成-天猫喜必顺旗舰店", looked[0].ShopName);
        Assert.True(looked[0].DuplicateRisk);
        Assert.Equal("FIN-20261208-009", looked[0].EffectiveDuplicateDocNo);
        Assert.True(looked[1].Ambiguous);
    }

    [Fact]
    public void FinanceTaxonomy_BusinessTextMapping_CoversRealEmployeePhrasing()
    {
        var tape = FinanceTaxonomy.InferFromBusinessText("仓库买打包胶带和纸箱");
        Assert.True(tape.AutoMatched);
        Assert.Equal("仓储费用", tape.Level1);
        Assert.Equal("仓储耗材", tape.Level2);

        var sampleShip = FinanceTaxonomy.InferFromBusinessText("发顺丰寄样品给美国客户");
        Assert.True(sampleShip.AutoMatched);
        Assert.Equal("运费", sampleShip.Level1);
        Assert.Equal("样品运费", sampleShip.Level2);

        var ocean = FinanceTaxonomy.InferFromBusinessText("12月美西海运头程货代账单");
        Assert.Equal("运费", ocean.Level1);
        Assert.Equal("外贸运费", ocean.Level2);

        var ads = FinanceTaxonomy.InferFromBusinessText("天猫直通车推广充值");
        Assert.Equal("运营费用", ads.Level1);
        Assert.Equal("运营支出", ads.Level2);

        var tpl = new OaFinanceTemplateDto { Name = "采购货款付款", DefaultL1Category = "采购成本", DefaultL2Category = "外加工采购" };
        var (tl1, tl2) = tpl.ResolveDefaultCategory();
        Assert.Equal("采购成本", tl1);
        Assert.Equal("外加工采购", tl2);

        var doc = new OaFinanceDocumentDto { TemplateName = "日常报销", Reason = "买热敏面单纸和打包带" };
        var (dl1, dl2, isAuto) = doc.ResolveAccountingCategory();
        Assert.True(isAuto);
        Assert.Equal("仓储费用", dl1);
        Assert.Equal("仓储耗材", dl2);
    }
}
