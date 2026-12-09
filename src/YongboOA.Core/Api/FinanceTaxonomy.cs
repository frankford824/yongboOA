using System.Text;

namespace YongboOA.Core.Api;

/// <summary>
/// 永箔官方审批科目字典（源自《审批科目.xlsx》：6 个一级科目 × 35 个二级科目唯一映射）
/// 及财务金额大写转换工具。
/// </summary>
public static class FinanceTaxonomy
{
    public sealed record CategoryGroup(string Level1, IReadOnlyList<string> Level2Items);
    public sealed record CategoryInference(string Level1, string Level2, bool AutoMatched, string? MatchedCue);

    private static readonly (string Cue, string Level2)[] BusinessCueRules =
    [
        // 高特异度复合词优先匹配，避免被短词误伤
        ("样品运费", "样品运费"), ("寄样品", "样品运费"), ("寄样", "样品运费"), ("样衣运费", "样品运费"),
        ("采购运费", "采购运费"), ("进货运费", "采购运费"), ("拉货运费", "采购运费"),
        ("采购差旅", "采购差旅费"), ("看厂", "采购差旅费"), ("验厂", "采购差旅费"),
        ("外贸运费", "外贸运费"), ("头程", "外贸运费"), ("货代", "外贸运费"), ("海运", "外贸运费"), ("空运", "外贸运费"), ("国际物流", "外贸运费"), ("FBA", "外贸运费"), ("清关", "外贸运费"), ("港杂", "外贸运费"),
        ("内贸运费", "内贸运费"), ("国内物流", "内贸运费"), ("专线物流", "内贸运费"), ("整车", "内贸运费"), ("货运", "内贸运费"),
        ("仓储耗材", "仓储耗材"), ("纸箱", "仓储耗材"), ("胶带", "仓储耗材"), ("气泡膜", "仓储耗材"), ("缠绕膜", "仓储耗材"), ("快递袋", "仓储耗材"), ("热敏纸", "仓储耗材"), ("面单纸", "仓储耗材"), ("打包带", "仓储耗材"), ("打包耗材", "仓储耗材"), ("托盘", "仓储耗材"),
        ("仓储费", "仓储费"), ("仓租", "仓储费"), ("海外仓", "仓储费"), ("入库费", "仓储费"), ("保管费", "仓储费"), ("云仓", "仓储费"),
        ("合规认证", "合规认证费"), ("认证费", "合规认证费"), ("质检", "合规认证费"), ("检测费", "合规认证费"), ("CE认证", "合规认证费"), ("FCC", "合规认证费"), ("CPC", "合规认证费"), ("备案", "合规认证费"),
        ("外加工", "外加工采购"), ("委外", "外加工采购"), ("加工费", "外加工采购"), ("贴牌", "外加工采购"),
        ("代发采购", "代发采购"), ("一件代发", "代发采购"), ("代发", "代发采购"),
        ("采购税点", "采购税点"), ("税点", "采购税点"), ("补税", "采购税点"),
        ("样品采购", "样品采购"), ("打样", "样品采购"), ("买样", "样品采购"), ("样品", "样品采购"),
        ("辅材", "辅材采购"), ("包材", "辅材采购"), ("吊牌", "辅材采购"), ("包装盒", "辅材采购"), ("贴纸", "辅材采购"), ("配件", "辅材采购"),
        ("采购货款", "产品采购"), ("产品采购", "产品采购"), ("货款", "产品采购"), ("进货", "产品采购"), ("采购", "产品采购"), ("尾款", "产品采购"), ("定金", "产品采购"),
        ("店铺费用", "店铺费用"), ("保证金", "店铺费用"), ("平台年费", "店铺费用"), ("软件服务费", "店铺费用"), ("ERP", "店铺费用"), ("店铺", "店铺费用"),
        ("运营支出", "运营支出"), ("直通车", "运营支出"), ("万相台", "运营支出"), ("引力魔方", "运营支出"), ("千川", "运营支出"), ("投流", "运营支出"), ("推广", "运营支出"), ("广告费", "运营支出"), ("补单", "运营支出"), ("刷单", "运营支出"), ("测评", "运营支出"), ("达人佣金", "运营支出"), ("赔付", "运营支出"), ("售后退款", "运营支出"), ("退赔", "运营支出"), ("运营", "运营支出"),
        ("差旅费", "差旅费"), ("出差", "差旅费"), ("机票", "差旅费"), ("高铁", "差旅费"), ("火车票", "差旅费"), ("酒店", "差旅费"), ("住宿", "差旅费"),
        ("交通费", "交通费"), ("打车", "交通费"), ("滴滴", "交通费"), ("油费", "交通费"), ("加油", "交通费"), ("停车", "交通费"), ("过路费", "交通费"), ("地铁", "交通费"),
        ("快递费", "快递费"), ("顺丰", "快递费"), ("圆通", "快递费"), ("中通", "快递费"), ("申通", "快递费"), ("韵达", "快递费"), ("京东快递", "快递费"), ("寄件", "快递费"), ("快递", "快递费"),
        ("业务招待", "业务招待费"), ("招待", "业务招待费"), ("客户吃饭", "业务招待费"), ("宴请", "业务招待费"), ("聚餐", "业务招待费"),
        ("职工福利", "职工福利费"), ("团建", "职工福利费"), ("下午茶", "职工福利费"), ("节日礼品", "职工福利费"), ("生日", "职工福利费"), ("体检", "职工福利费"), ("福利", "职工福利费"),
        ("知识产权", "知识产权服务费"), ("商标", "知识产权服务费"), ("专利", "知识产权服务费"), ("版权", "知识产权服务费"), ("软著", "知识产权服务费"),
        ("职工培训", "职工培训费"), ("培训", "职工培训费"), ("课程", "职工培训费"),
        ("招聘费", "招聘费"), ("招聘", "招聘费"), ("BOSS直聘", "招聘费"), ("猎头", "招聘费"),
        ("通讯费", "通讯费"), ("话费", "通讯费"), ("宽带", "通讯费"), ("网费", "通讯费"), ("手机费", "通讯费"),
        ("水电费", "水电费"), ("电费", "水电费"), ("水费", "水电费"),
        ("物业费", "物业费"), ("物业", "物业费"),
        ("房租", "房租"), ("租金", "房租"), ("租赁", "房租"),
        ("维修费", "维修费"), ("维修", "维修费"), ("修理", "维修费"),
        ("保险费", "保险费"), ("保险", "保险费"), ("商业险", "保险费"),
        ("办公费用", "办公费用"), ("文具", "办公费用"), ("打印", "办公费用"), ("电脑", "办公费用"), ("显示器", "办公费用"), ("鼠标", "办公费用"), ("键盘", "办公费用"), ("绿植", "办公费用"), ("桶装水", "办公费用"), ("办公", "办公费用"),
        ("劳务报酬", "劳务报酬"), ("劳务", "劳务报酬"), ("兼职", "劳务报酬"), ("外包", "劳务报酬"), ("临时工", "劳务报酬"),
        ("奖金", "奖金"), ("绩效", "奖金"), ("提成", "奖金"), ("年终奖", "奖金"),
        ("津贴和补贴", "津贴和补贴"), ("补贴", "津贴和补贴"), ("餐补", "津贴和补贴"), ("房补", "津贴和补贴"), ("津贴", "津贴和补贴"),
        ("工资薪金", "工资薪金"), ("工资", "工资薪金"), ("薪资", "工资薪金")
    ];

    /// <summary>
    /// 将员工口语化的业务描述/模板名自动映射到财务标准核算科目（一级 + 二级）。
    /// 普通员工无需背诵科目表，系统自动完成「业务场景 -> 财务科目」初判，财务终审时仍可细化改判。
    /// </summary>
    public static CategoryInference InferFromBusinessText(string? businessText, string? fallbackL1 = null, string? fallbackL2 = null)
    {
        var text = (businessText ?? "").Trim();
        if (text.Length > 0)
        {
            // 1. 先检查是否直接命中线上最新二级科目名
            foreach (var grp in _groups)
            {
                foreach (var l2 in grp.Level2Items)
                {
                    if (text.Contains(l2, StringComparison.OrdinalIgnoreCase))
                        return new CategoryInference(grp.Level1, l2, true, l2);
                }
            }

            // 2. 再按高频业务场景词表做映射
            foreach (var (cue, targetL2) in BusinessCueRules)
            {
                if (text.Contains(cue, StringComparison.OrdinalIgnoreCase))
                {
                    var resolvedL1 = ResolveLevel1(targetL2);
                    if (!string.IsNullOrWhiteSpace(resolvedL1))
                        return new CategoryInference(resolvedL1, targetL2, true, cue);
                }
            }
        }

        var fbL2 = string.IsNullOrWhiteSpace(fallbackL2) ? "办公费用" : fallbackL2.Trim();
        var fbL1 = ResolveLevel1(fbL2) ?? (string.IsNullOrWhiteSpace(fallbackL1) ? "管理费用" : fallbackL1.Trim());
        return new CategoryInference(fbL1, fbL2, false, null);
    }

    /// <summary>解析审批模板绑定的默认财务核算科目（优先取模板显式配置，否则按模板名智能映射）。</summary>
    public static (string Level1, string Level2) ResolveTemplateDefault(string? templateName, string? explicitL1, string? explicitL2)
    {
        if (!string.IsNullOrWhiteSpace(explicitL2))
        {
            var l2 = explicitL2.Trim();
            var l1 = ResolveLevel1(l2) ?? (string.IsNullOrWhiteSpace(explicitL1) ? "管理费用" : explicitL1.Trim());
            return (l1, l2);
        }
        var inferred = InferFromBusinessText(templateName, "管理费用", "办公费用");
        return (inferred.Level1, inferred.Level2);
    }

    private static readonly IReadOnlyList<CategoryGroup> DefaultGroups =
    [
        new("采购成本", ["产品采购", "辅材采购", "采购税点", "样品采购", "外加工采购", "代发采购", "采购运费", "采购差旅费"]),
        new("运营费用", ["运营支出", "店铺费用", "合规认证费"]),
        new("管理费用", ["快递费", "水电费", "办公费用", "职工培训费", "差旅费", "知识产权服务费", "维修费", "职工福利费", "通讯费", "业务招待费", "交通费", "物业费", "房租", "招聘费", "保险费"]),
        new("仓储费用", ["仓储耗材", "仓储费"]),
        new("职工薪酬", ["劳务报酬", "奖金", "津贴和补贴", "工资薪金"]),
        new("运费", ["外贸运费", "内贸运费", "样品运费"])
    ];

    private static volatile IReadOnlyList<CategoryGroup> _groups = DefaultGroups;
    private static volatile IReadOnlyList<string> _level1Names = DefaultGroups.Select(g => g.Level1).ToList();
    private static volatile Dictionary<string, string> _level2ToLevel1Map = BuildMap(DefaultGroups);

    public static IReadOnlyList<CategoryGroup> Groups => _groups;
    public static IReadOnlyList<string> Level1Names => _level1Names;

    /// <summary>同步来自 /oa-api/finance/categories 的最新线上科目字典，无须发版即可实时生效。</summary>
    public static void SyncFromServer(IEnumerable<OaFinanceCategoryGroupDto>? serverGroups)
    {
        if (serverGroups == null) return;
        var parsed = serverGroups
            .Where(g => !string.IsNullOrWhiteSpace(g.L1) && g.L2 is { Count: > 0 })
            .Select(g => new CategoryGroup(
                g.L1.Trim(),
                g.L2.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .Where(g => g.Level2Items.Count > 0)
            .ToList();
        if (parsed.Count == 0) return;

        _groups = parsed;
        _level1Names = parsed.Select(g => g.Level1).ToList();
        _level2ToLevel1Map = BuildMap(parsed);
    }

    private static Dictionary<string, string> BuildMap(IReadOnlyList<CategoryGroup> groups)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups)
        {
            foreach (var l2 in g.Level2Items)
                map[l2] = g.Level1;
        }
        return map;
    }

    public static IReadOnlyList<string> GetLevel2ByLevel1(string? level1)
    {
        var current = _groups;
        if (string.IsNullOrWhiteSpace(level1)) return current[0].Level2Items;
        var found = current.FirstOrDefault(g => string.Equals(g.Level1, level1.Trim(), StringComparison.OrdinalIgnoreCase));
        return found?.Level2Items ?? current[0].Level2Items;
    }

    /// <summary>根据二级科目唯一反推对应的一级科目（彻底杜绝人工选错，例如「仓储耗材」锁定为「仓储费用」）。</summary>
    public static string? ResolveLevel1(string? level2)
    {
        if (string.IsNullOrWhiteSpace(level2)) return null;
        return _level2ToLevel1Map.TryGetValue(level2.Trim(), out var l1) ? l1 : null;
    }

    public static string FormatCategoryPath(string? level1, string? level2)
    {
        var l2 = (level2 ?? "").Trim();
        var l1 = ResolveLevel1(l2) ?? (level1 ?? "").Trim();
        if (string.IsNullOrWhiteSpace(l1)) return l2;
        if (string.IsNullOrWhiteSpace(l2)) return l1;
        return $"{l1} / {l2}";
    }

    /// <summary>兼容解析旧格式（纯二级科目名）与标准格式（"一级科目 / 二级科目"）。</summary>
    public static (string Level1, string Level2) ParseCategoryPath(string? raw, string? explicitL1 = null, string? explicitL2 = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitL2))
        {
            var l2 = explicitL2.Trim();
            var l1 = ResolveLevel1(l2) ?? (explicitL1 ?? "").Trim();
            return (l1, l2);
        }
        var text = (raw ?? "").Trim();
        if (string.IsNullOrWhiteSpace(text)) return ("管理费用", "办公费用");

        var parts = text.Split(['/', '／', '-', '>'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 2)
        {
            var l2 = parts[^1];
            var resolved = ResolveLevel1(l2);
            return (resolved ?? parts[0], l2);
        }
        var mappedL1 = ResolveLevel1(text);
        if (mappedL1 != null) return (mappedL1, text);
        return (explicitL1?.Trim() ?? "", text);
    }

    /// <summary>将分转换符合中国财务规范的中文大写金额（如 1663370 -> 壹万陆仟陆佰叁拾叁元柒角整）。</summary>
    public static string ToChineseRmbUpper(long cents)
    {
        if (cents == 0) return "零元整";
        var negative = cents < 0;
        var abs = Math.Abs(cents);
        var yuan = abs / 100;
        var jiao = (int)((abs % 100) / 10);
        var fen = (int)(abs % 10);

        ReadOnlySpan<char> digits = "零壹贰叁肆伍陆柒捌玖";
        ReadOnlySpan<char> smallUnits = "\0拾佰仟";
        string[] bigUnits = ["", "万", "亿", "兆"];

        var sb = new StringBuilder();
        if (negative) sb.Append('负');

        if (yuan > 0)
        {
            var sections = new List<int>();
            var tmp = yuan;
            while (tmp > 0)
            {
                sections.Add((int)(tmp % 10000));
                tmp /= 10000;
            }

            var needZero = false;
            for (var sIdx = sections.Count - 1; sIdx >= 0; sIdx--)
            {
                var sec = sections[sIdx];
                if (sec == 0)
                {
                    needZero = true;
                    continue;
                }

                if (needZero || (sIdx < sections.Count - 1 && sec < 1000))
                {
                    if (sb.Length > (negative ? 1 : 0) && sb[^1] != '零')
                        sb.Append('零');
                    needZero = false;
                }

                var d = new[] { sec % 10, (sec / 10) % 10, (sec / 100) % 10, (sec / 1000) % 10 };
                var secZero = false;
                for (var pos = 3; pos >= 0; pos--)
                {
                    var v = d[pos];
                    if (v == 0)
                    {
                        if (sb.Length > (negative ? 1 : 0)) secZero = true;
                    }
                    else
                    {
                        if (secZero && sb.Length > (negative ? 1 : 0) && sb[^1] != '零')
                            sb.Append('零');
                        secZero = false;
                        sb.Append(digits[v]);
                        if (pos > 0) sb.Append(smallUnits[pos]);
                    }
                }
                sb.Append(bigUnits[sIdx]);
            }
            sb.Append('元');
        }

        if (jiao == 0 && fen == 0)
        {
            sb.Append('整');
        }
        else if (jiao > 0 && fen == 0)
        {
            sb.Append(digits[jiao]).Append("角整");
        }
        else if (jiao == 0 && fen > 0)
        {
            if (yuan > 0) sb.Append('零');
            sb.Append(digits[fen]).Append('分');
        }
        else
        {
            sb.Append(digits[jiao]).Append('角').Append(digits[fen]).Append('分');
        }

        return sb.ToString();
    }
}
