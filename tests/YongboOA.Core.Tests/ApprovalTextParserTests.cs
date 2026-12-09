using System.Text.Json;
using Xunit;
using YongboOA.Core.Api;

namespace YongboOA.Core.Tests;

public sealed class ApprovalTextParserTests
{
    [Fact]
    public void ExtractOrderNumbers_SupportsMultiPlatformAndDeduplicates()
    {
        var text = """
            拼多多补单：261208-123456789012345
            亚马逊单号：114-3941689-8772232
            淘宝订单编号：4289102938475612938
            小红书 P202612080012345678
            重复单号 261208-123456789012345
            """;

        var nos = ApprovalTextParser.ExtractOrderNumbers(text);

        Assert.Contains("261208-123456789012345", nos);
        Assert.Contains("114-3941689-8772232", nos);
        Assert.Contains("4289102938475612938", nos);
        Assert.Contains("P202612080012345678", nos);
        Assert.Equal(4, nos.Count);
    }

    [Fact]
    public void ParseOcrText_ExtractsPaymentScreenshotFieldsWithoutConfusingBankCardAsOrder()
    {
        var ocr = """
            转账成功
            招商银行
            收款户名：张三贸易有限公司
            收款账号：6225 8801 2345 6789
            订单编号：261208-987654321012345
            实付款：¥ 1,288.50
            交易时间：2026年12月08日 15:20:11
            发票号码：26312000000123456789
            """;

        var res = ApprovalTextParser.ParseOcrText(ocr);

        Assert.True(res.HasAnyMatch);
        Assert.Equal("招商银行", res.BankName);
        Assert.Equal("张三贸易有限公司", res.HolderName);
        Assert.Equal("6225880123456789", res.BankCardOrAccount);
        Assert.Equal(1288.50m, res.AmountYuan);
        Assert.Equal("2026-12-08", res.OccurredDate);
        Assert.Equal("26312000000123456789", res.InvoiceNo);
        Assert.Single(res.OrderNumbers);
        Assert.Equal("261208-987654321012345", res.OrderNumbers[0]);
        Assert.Contains("1,288.50", res.BuildPreviewSummary());
    }

    [Fact]
    public void TemplateEffectiveOrderLinkMode_RespectsExplicitFieldAndFallbackConventions()
    {
        var explicitRequired = new OaFinanceTemplateDto { Name = "普通报销", OrderLinkMode = "required" };
        Assert.Equal("required", explicitRequired.EffectiveOrderLinkMode);

        var legacyField = new OaFinanceTemplateDto
        {
            Name = "补单专项",
            FieldDefinitions = [new OaFinanceFieldDefDto { Name = "关联订单号", Required = true }]
        };
        Assert.Equal("required", legacyField.EffectiveOrderLinkMode);

        var opsDefault = new OaFinanceTemplateDto { Name = "运营支出报销" };
        Assert.Equal("optional", opsDefault.EffectiveOrderLinkMode);

        var adminDefault = new OaFinanceTemplateDto { Name = "场地与行政费用" };
        Assert.Equal("none", adminDefault.EffectiveOrderLinkMode);
    }

    [Fact]
    public void DocumentEffectiveLinkedOrders_ReadsStructuredOrExtraFallback()
    {
        var extraJson = JsonSerializer.Serialize(new List<OaFinanceLinkedOrderDto>
        {
            new() { OnlineOrderNo = "261208-111122223333444", ShopName = "大喜的日子", OrderAmountCents = 19900, Matched = true, IsBrush = true }
        });

        var doc = new OaFinanceDocumentDto
        {
            Extra = new Dictionary<string, JsonElement>
            {
                ["关联订单明细"] = JsonDocument.Parse(JsonSerializer.Serialize(extraJson)).RootElement
            }
        };

        var linked = doc.GetEffectiveLinkedOrders();
        Assert.Single(linked);
        Assert.Equal("261208-111122223333444", linked[0].OnlineOrderNo);
        Assert.Equal("大喜的日子", linked[0].ShopName);
        Assert.True(linked[0].Matched);
        Assert.True(linked[0].IsBrush);
    }

    [Fact]
    public void ParseOcrText_HandlesWindowsOcrSpacedDigitsAndSameLineHolderLabels()
    {
        var ocr = """
            电 子 发 票 （ 普 通 发 票 ）
            发 票 号 码 ：
            26312000000987654321
            开 票 日 期 ： 2026 年 1 2 月 08 日
            订单编号 ： 3317046961282015977
            价 税 合 计 （ 小 写 ） ： ¥ 1 3 ． 90
            收 款 户 名 ： 测 试 收 款 人 开 户 行 ： 招 商 银 行
            """;

        var res = ApprovalTextParser.ParseOcrText(ocr);

        Assert.Equal(13.90m, res.AmountYuan);
        Assert.Equal("测试收款人", res.HolderName);
        Assert.Equal("招商银行", res.BankName);
        Assert.Equal("2026-12-08", res.OccurredDate);
        Assert.Equal("26312000000987654321", res.InvoiceNo);
        Assert.Single(res.OrderNumbers);
        Assert.Equal("3317046961282015977", res.OrderNumbers[0]);

        // 千分位拆字 + 不误合并独立数字与卡号分组
        var ocr2 = "价税合计：￥ 1 , 2 8 8 . 5 0   收款账号：6225 8801 2345 6789";
        var res2 = ApprovalTextParser.ParseOcrText(ocr2);
        Assert.Equal(1288.50m, res2.AmountYuan);
        Assert.Equal("6225880123456789", res2.BankCardOrAccount);
    }

    [Fact]
    public void ApiValueHelpers_FormatsLocalDateTimeAndCompactDocId()
    {
        var local = ApiValueHelpers.FormatLocalDateTime("2026-12-08T10:21:41.144319532Z");
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}$", local);
        Assert.Equal("2026-12-08", ApiValueHelpers.FormatLocalDateTime("2026-12-08"));
        Assert.Equal("", ApiValueHelpers.FormatLocalDateTime(null));

        Assert.Equal("ae9f39fd…6545fc", ApiValueHelpers.FormatCompactDocId("ae9f39fd85cdc65362d906ebbc6545fc"));
        Assert.Equal("BX-20261208-001", ApiValueHelpers.FormatCompactDocId("BX-20261208-001"));
    }
}
