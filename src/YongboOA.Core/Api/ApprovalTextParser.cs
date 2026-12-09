using System.Globalization;
using System.Text.RegularExpressions;

namespace YongboOA.Core.Api;

/// <summary>
/// 本地轻量文本 / OCR 结构化解析器：
/// 从截图 OCR 文本或粘贴文本中提取电商订单号、金额、日期、收款账户与发票号。
/// </summary>
public static partial class ApprovalTextParser
{
    public sealed class OcrParseResult
    {
        public string RawText { get; set; } = "";
        public List<string> OrderNumbers { get; set; } = [];
        public decimal? AmountYuan { get; set; }
        public string? OccurredDate { get; set; }
        public string? BankCardOrAccount { get; set; }
        public string? BankName { get; set; }
        public string? HolderName { get; set; }
        public string? InvoiceNo { get; set; }

        public bool HasAnyMatch =>
            OrderNumbers.Count > 0 ||
            AmountYuan.HasValue ||
            !string.IsNullOrWhiteSpace(BankCardOrAccount) ||
            !string.IsNullOrWhiteSpace(BankName) ||
            !string.IsNullOrWhiteSpace(HolderName) ||
            !string.IsNullOrWhiteSpace(InvoiceNo) ||
            !string.IsNullOrWhiteSpace(OccurredDate);

        public string BuildPreviewSummary()
        {
            var parts = new List<string>();
            if (OrderNumbers.Count > 0)
                parts.Add(OrderNumbers.Count == 1 ? $"订单 {OrderNumbers[0]}" : $"订单 {OrderNumbers.Count} 条");
            if (AmountYuan.HasValue)
                parts.Add($"金额 ¥{AmountYuan.Value:N2}");
            if (!string.IsNullOrWhiteSpace(BankCardOrAccount))
            {
                var masked = BankCardOrAccount.Length > 8
                    ? $"{BankCardOrAccount[..4]}****{BankCardOrAccount[^4..]}"
                    : BankCardOrAccount;
                parts.Add(string.IsNullOrWhiteSpace(BankName) ? $"账号 {masked}" : $"{BankName} {masked}");
            }
            else if (!string.IsNullOrWhiteSpace(BankName))
            {
                parts.Add(BankName);
            }
            if (!string.IsNullOrWhiteSpace(HolderName))
                parts.Add($"户名 {HolderName}");
            if (!string.IsNullOrWhiteSpace(InvoiceNo))
                parts.Add($"发票 {InvoiceNo}");
            if (!string.IsNullOrWhiteSpace(OccurredDate))
                parts.Add(OccurredDate);
            return parts.Count == 0 ? "未识别到结构化字段" : string.Join(" · ", parts);
        }
    }

    private static readonly string[] KnownBanks =
    [
        "中国工商银行", "工商银行", "中国建设银行", "建设银行", "中国农业银行", "农业银行",
        "中国银行", "交通银行", "招商银行", "邮储银行", "中国邮政储蓄银行",
        "浦发银行", "上海浦东发展银行", "中信银行", "光大银行", "华夏银行",
        "民生银行", "广发银行", "平安银行", "兴业银行", "浙商银行", "渤海银行",
        "宁波银行", "南京银行", "徽商银行", "杭州银行", "网商银行", "微众银行",
        "支付宝", "微信支付"
    ];

    /// <summary>
    /// 从自由文本或用户手动粘贴的列表中提取并去重电商订单号。
    /// 支持拼多多、亚马逊、淘宝/天猫、抖音、1688、京东、小红书等格式。
    /// </summary>
    public static List<string> ExtractOrderNumbers(string? rawText, bool allowPlainTokens = false)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return [];

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        void Add(string s)
        {
            var cleaned = s.Trim();
            if (cleaned.Length >= 8 && seen.Add(cleaned))
                result.Add(cleaned);
        }

        // 1. 明确格式的跨平台订单号（高置信度）
        // 拼多多: 261208-123456789012345
        foreach (Match m in PddOrderRegex().Matches(rawText))
            Add(m.Value);

        // 亚马逊: 114-3941689-8772232
        foreach (Match m in AmazonOrderRegex().Matches(rawText))
            Add(m.Value);

        // 小红书 / 字母前缀订单号: P1234567890123456 / DD... / PO...
        foreach (Match m in PrefixedOrderRegex().Matches(rawText))
            Add(m.Value);

        // 2. 带「订单号 / 订单编号 / 交易号 / Order」标签的编号
        foreach (Match m in LabeledOrderRegex().Matches(rawText))
            Add(m.Groups[1].Value);

        // 3. 17~22 位长纯数字（淘宝/天猫 18-19 位、抖音 19 位、1688 18 位）
        //    排除银行卡号（前文紧跟卡号/账号，或 16/19 位以 62 开头）以及 20 位电子发票号
        foreach (Match m in LongDigitOrderRegex().Matches(rawText))
        {
            var val = m.Value;
            if (IsLikelyBankCardOrInvoice(rawText, m.Index, val)) continue;
            Add(val);
        }

        // 4. 如果是用户在订单输入框里直接贴入短单号（如京东 11-15 位纯数字或自定义单号），按分隔符拆分
        if (allowPlainTokens && result.Count == 0)
        {
            var tokens = rawText.Split([' ', '\t', '\r', '\n', ',', '，', ';', '；', '、'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var tk in tokens)
            {
                var cleaned = tk.Trim();
                if (cleaned.Length >= 8 && cleaned.Length <= 32 && PlainOrderTokenRegex().IsMatch(cleaned))
                    Add(cleaned);
            }
        }

        return result;
    }

    /// <summary>从 OCR 原始文本中轻量解析金额、订单号、日期、银行卡、银行与发票号。</summary>
    public static OcrParseResult ParseOcrText(string? ocrText)
    {
        var res = new OcrParseResult { RawText = ocrText ?? "" };
        if (string.IsNullOrWhiteSpace(ocrText)) return res;

        // 归一化常见 OCR 空格噪声（如中文 OCR 在数字与符号之间插入多余空格）
        var normalized = NormalizeOcrSpacing(ocrText);

        // 1. 银行名
        foreach (var bank in KnownBanks)
        {
            if (normalized.Contains(bank, StringComparison.OrdinalIgnoreCase))
            {
                res.BankName = bank;
                break;
            }
        }

        // 2. 银行卡号 / 收款账号（先提取，避免被误判为订单号）
        var labeledAcct = LabeledAccountRegex().Match(normalized);
        if (labeledAcct.Success)
        {
            res.BankCardOrAccount = CollapseDigits(labeledAcct.Groups[1].Value);
        }
        else
        {
            var bankCard = UnionPayCardRegex().Match(normalized);
            if (bankCard.Success)
                res.BankCardOrAccount = CollapseDigits(bankCard.Value);
        }

        // 3. 发票号（8位或20位）
        var invMatch = InvoiceNoRegex().Match(normalized);
        if (invMatch.Success)
            res.InvoiceNo = invMatch.Groups[1].Value.Trim();

        // 4. 订单号（排除已识别出的银行卡号和发票号）
        res.OrderNumbers = ExtractOrderNumbers(normalized, allowPlainTokens: false)
            .Where(o => !string.Equals(o, res.BankCardOrAccount, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(o, res.InvoiceNo, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // 5. 金额：优先带财务语义标签，其次带 ¥/￥ 符号
        res.AmountYuan = ExtractBestAmount(normalized);

        // 6. 日期
        res.OccurredDate = ExtractDate(normalized);

        // 7. 收款户名（截断同行后续标签词，如「收款户名：张三 开户行：招商银行」→「张三」）
        var holderMatch = HolderNameRegex().Match(normalized);
        if (holderMatch.Success)
        {
            var h = holderMatch.Groups[1].Value.Trim().Trim(':', '：', ' ', '\t');
            var trailingLabel = HolderTrailingLabelRegex().Match(h);
            if (trailingLabel.Success && trailingLabel.Index >= 2)
                h = h[..trailingLabel.Index].Trim();
            if (h.Length is >= 2 and <= 30 && !h.All(char.IsDigit))
                res.HolderName = h;
        }

        return res;
    }

    private static string NormalizeOcrSpacing(string raw)
    {
        // 合并中文 Windows OCR 常见的全角标点与逐字空格噪声：
        // 例如「价 税 合 计 （ 小 写 ） ： ¥ 1 3 ． 90」「2026 年 1 2 月 08 日」「开 户 行 ： 招 商 银 行」
        var s = raw
            .Replace('\u3000', ' ')
            .Replace("￥", "¥")
            .Replace('．', '.');
        // 1) 折叠汉字之间被 Windows 中文 OCR 逐字拆开的空格（需循环处理连续单字如「招 商 银 行」→「招商银行」）
        s = SpaceBetweenCjkRegex().Replace(s, "");
        // 2) 将数字间的中文句号/全角逗号归一为小数点/千分位，并折叠数字与 . / , 两侧空格
        s = ChineseDecimalDotRegex().Replace(s, ".");
        s = ChineseThousandsCommaRegex().Replace(s, ",");
        s = SpaceAroundNumericPunctRegex().Replace(s, "$1");
        // 3) 折叠 Windows OCR 把单个数字逐字拆开的空格（如 "1 3" → "13"、"1 2" → "12"、"2 8 8" → "288"），不影响 "6225 8801" 或 "100 2026"
        s = SpacedSingleDigitsRegex().Replace(s, static m => m.Value.Replace(" ", ""));
        // 4) 折叠货币符号与首位数字之间的空格
        s = SpaceBetweenMoneyRegex().Replace(s, "¥$1");
        return s;
    }

    private static string CollapseDigits(string s) => new(s.Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static bool IsLikelyBankCardOrInvoice(string text, int matchIndex, string val)
    {
        var lookbackStart = Math.Max(0, matchIndex - 14);
        var prefix = text[lookbackStart..matchIndex];
        if (prefix.Contains("卡号", StringComparison.Ordinal) ||
            prefix.Contains("账号", StringComparison.Ordinal) ||
            prefix.Contains("发票", StringComparison.Ordinal) ||
            prefix.Contains("税号", StringComparison.Ordinal) ||
            prefix.Contains("银行", StringComparison.Ordinal))
            return true;

        // 16位或19位以 62 开头的典型银联借记卡号（且没有“订单”上下文）
        if ((val.Length == 16 || val.Length == 19) && val.StartsWith("62", StringComparison.Ordinal) &&
            !prefix.Contains("订单", StringComparison.Ordinal))
            return true;

        return false;
    }

    private static decimal? ExtractBestAmount(string text)
    {
        // 第一优先级：显式财务金额标签（实付、价税合计、合计、转账金额、支付金额等）
        decimal? bestLabeled = null;
        foreach (Match m in LabeledAmountRegex().Matches(text))
        {
            if (TryParseAmount(m.Groups[1].Value, out var val))
                bestLabeled = bestLabeled.HasValue ? Math.Max(bestLabeled.Value, val) : val;
        }
        if (bestLabeled.HasValue) return bestLabeled;

        // 第二优先级：显式 ¥ 符号后的金额
        decimal? bestSymbol = null;
        foreach (Match m in CurrencyAmountRegex().Matches(text))
        {
            if (TryParseAmount(m.Groups[1].Value, out var val))
                bestSymbol = bestSymbol.HasValue ? Math.Max(bestSymbol.Value, val) : val;
        }
        return bestSymbol;
    }

    private static bool TryParseAmount(string raw, out decimal value)
    {
        var clean = raw.Replace(",", "").Replace(" ", "").Trim();
        if (decimal.TryParse(clean, NumberStyles.Number, CultureInfo.InvariantCulture, out value) &&
            value > 0m && value <= 50_000_000m)
        {
            return true;
        }
        value = 0m;
        return false;
    }

    private static string? ExtractDate(string text)
    {
        var m = DateRegex().Match(text);
        if (!m.Success) return null;
        if (int.TryParse(m.Groups[1].Value, out var y) &&
            int.TryParse(m.Groups[2].Value, out var mo) &&
            int.TryParse(m.Groups[3].Value, out var d) &&
            y is >= 2020 and <= 2035 && mo is >= 1 and <= 12 && d is >= 1 and <= 31)
        {
            return $"{y:0000}-{mo:00}-{d:00}";
        }
        return null;
    }

    [GeneratedRegex(@"\b\d{6}-\d{11,16}\b")]
    private static partial Regex PddOrderRegex();

    [GeneratedRegex(@"\b\d{3}-\d{7}-\d{7}\b")]
    private static partial Regex AmazonOrderRegex();

    [GeneratedRegex(@"\b(?:P\d{15,20}|DD\d{12,20})\b", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixedOrderRegex();

    [GeneratedRegex(@"(?:订单编号|订单号|交易号|网店单号|Order\s*(?:ID|No\.?))\s*[:：#]?\s*([A-Za-z0-9][A-Za-z0-9\-]{8,28})", RegexOptions.IgnoreCase)]
    private static partial Regex LabeledOrderRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9\-])\d{17,22}(?![A-Za-z0-9\-])")]
    private static partial Regex LongDigitOrderRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9\-_]{7,31}$")]
    private static partial Regex PlainOrderTokenRegex();

    [GeneratedRegex(@"(?:收款账号|银行账号|银行卡号|付款账号|卡号|账号)\s*[:：]?\s*([0-9][0-9 ]{11,24}[0-9])")]
    private static partial Regex LabeledAccountRegex();

    [GeneratedRegex(@"(?<!\d)62\d{2}(?:\s?\d{4}){3}(?:\s?\d{3})?(?!\d)")]
    private static partial Regex UnionPayCardRegex();

    [GeneratedRegex(@"(?:发票号码|发票号)\s*[:：]?\s*(\d{20}|\d{8})(?!\d)")]
    private static partial Regex InvoiceNoRegex();

    [GeneratedRegex(@"¥\s+([0-9])")]
    private static partial Regex SpaceBetweenMoneyRegex();

    [GeneratedRegex(@"(?<=\d)\s*([.,])\s*(?=\d)")]
    private static partial Regex SpaceAroundNumericPunctRegex();

    [GeneratedRegex(@"(?<=\d)\s*[。·]\s*(?=\d{1,2}(?!\d))")]
    private static partial Regex ChineseDecimalDotRegex();

    [GeneratedRegex(@"(?<=\d)\s*，\s*(?=\d{3}(?!\d))")]
    private static partial Regex ChineseThousandsCommaRegex();

    [GeneratedRegex(@"(?<!\d)\d(?: \d)+(?!\d)")]
    private static partial Regex SpacedSingleDigitsRegex();

    [GeneratedRegex(@"\s*(?:开户银行|开户行|收款银行|银行账号|收款账号|银行卡号|付款账号|银行|账号|卡号|实付金额|实付款|价税合计|金额|合计|发票号码|发票号|订单编号|订单号|交易时间|日期|时间|税号|备注|说明|电话|手机)\s*[:：]?")]
    private static partial Regex HolderTrailingLabelRegex();

    [GeneratedRegex(@"(?<=[\u4e00-\u9fff]) (?=[\u4e00-\u9fff])")]
    private static partial Regex SpaceBetweenCjkRegex();

    [GeneratedRegex(@"(?:实付款|实付金额|实付|价税合计|合计金额|合计|总金额|转账金额|付款金额|支付金额|应付金额|金额)\s*[:：]?\s*(?:\(小写\)|（小写）)?\s*¥?\s*([0-9]{1,8}(?:,[0-9]{3})*(?:\.[0-9]{1,2})?)")]
    private static partial Regex LabeledAmountRegex();

    [GeneratedRegex(@"¥\s*([0-9]{1,8}(?:,[0-9]{3})*(?:\.[0-9]{1,2})?)")]
    private static partial Regex CurrencyAmountRegex();

    [GeneratedRegex(@"(20\d{2})\s*[-/年.]\s*(\d{1,2})\s*[-/月.]\s*(\d{1,2})\s*日?")]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"(?:收款户名|收款人|收款方|开户名|户名|对方户名)\s*[:：]\s*([^\r\n,，;；]{2,30})")]
    private static partial Regex HolderNameRegex();
}
