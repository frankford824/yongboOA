using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.App.State;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.App.Views;

/// <summary>
/// 审批模板与流程设计器（三步分页：基础设置 / 表单字段 / 审批流程）+ 财务打款登记弹窗。
/// </summary>
public static class ApprovalTemplateEditorModal
{
    public sealed record TemplatePreset(
        string Name,
        string Type,
        string IconSymbol,
        string Tagline,
        string Evidence,
        List<string> Channels,
        List<OaFinanceFieldDefDto> Fields,
        string OrderLinkMode = "none",
        string DefaultL1 = "管理费用",
        string DefaultL2 = "办公费用");

    public static IReadOnlyList<TemplatePreset> GetStandardPresets() =>
    [
        new(
            "采购货款付款",
            "付款",
            "box",
            "产品采购、尾款、外加工、代发与税点",
            "请附采购对账单、入库单或发票",
            ["bank", "person"],
            [
                new() { Name = "供应商名称", Type = "text", Required = true },
                new() { Name = "采购类型", Type = "select", Required = true, Options = ["产品采购", "外加工采购", "代发采购", "辅材采购", "采购税点", "样品采购", "采购运费"] },
                new() { Name = "采购单号", Type = "text", Required = true },
                new() { Name = "发票情况", Type = "select", Required = true, Options = ["已开专票", "已开普票", "货到补票", "预付款", "无票"] }
            ],
            OrderLinkMode: "optional",
            DefaultL1: "采购成本",
            DefaultL2: "产品采购"),
        new(
            "运营支出报销",
            "报销",
            "spark",
            "补单、代发、推广充值及合规认证",
            "请附业务汇总截图、充值记录或账单",
            ["person", "wallet", "bank"],
            [
                new() { Name = "归属店铺", Type = "text", Required = true },
                new() { Name = "所属平台", Type = "select", Required = true, Options = ["天猫/淘系", "亚马逊", "抖音/快手", "拼多多", "小红书/其他"] },
                new() { Name = "支出子类", Type = "select", Required = true, Options = ["补单/代发", "推广/充值", "合规认证费"] }
            ],
            OrderLinkMode: "optional",
            DefaultL1: "运营费用",
            DefaultL2: "运营支出"),
        new(
            "国际货代与海外仓",
            "付款",
            "compass",
            "头程货代、外贸运费与海外仓月结",
            "请附货代或海外仓月度账单明细",
            ["bank", "person"],
            [
                new() { Name = "服务商名称", Type = "text", Required = true },
                new() { Name = "账单月份", Type = "text", Required = true, Placeholder = "如 2026-10" },
                new() { Name = "站点/仓别", Type = "select", Required = true, Options = ["美国站", "欧洲站", "日本站", "多站点合并"] },
                new() { Name = "费用科目", Type = "select", Required = true, Options = ["外贸运费", "仓储费"] }
            ],
            DefaultL1: "运费",
            DefaultL2: "外贸运费"),
        new(
            "场地与行政费用",
            "报销",
            "receipt",
            "房租、水电、物业、通讯及保险",
            "请附缴费通知单、账单或发票",
            ["bank", "person", "wallet"],
            [
                new() { Name = "所属场地", Type = "select", Required = true, Options = ["开城路", "云仓", "泗县仓", "池州", "南京", "其他"] },
                new() { Name = "费用月份", Type = "text", Required = true, Placeholder = "如 2026-10" }
            ],
            DefaultL1: "管理费用",
            DefaultL2: "房租"),
        new(
            "兼职劳务与补贴",
            "报销",
            "people",
            "兼职计时、计件外包、奖金及津贴",
            "请附考勤或计件结算明细表",
            ["person", "wallet", "bank"],
            [
                new() { Name = "用工部门", Type = "select", Required = true, Options = ["云仓/仓储部", "箔漆仓储部", "烘焙仓储部", "人力行政", "运营部"] },
                new() { Name = "结算周期", Type = "text", Required = true, Placeholder = "如 10月1日-10月15日" },
                new() { Name = "工时/单价", Type = "text", Required = true, Placeholder = "如 400小时 × 26元" }
            ],
            DefaultL1: "职工薪酬",
            DefaultL2: "劳务报酬"),
        new(
            "日常与差旅报销",
            "报销",
            "check",
            "快递、差旅、招待、维修及日常采买",
            "请附电子发票、行程单或收据",
            ["person", "wallet"],
            [
                new() { Name = "费用部门", Type = "text", Required = true },
                new() { Name = "归属店铺", Type = "text", Required = false }
            ],
            DefaultL1: "管理费用",
            DefaultL2: "差旅费")
    ];

    public static async Task<bool> ShowTemplateEditorAsync(
        XamlRoot xamlRoot,
        WorkspaceStore store,
        OaFinanceTemplateDto? existing = null,
        TemplatePreset? preset = null)
    {
        var p = store.Settings.CurrentPalette;
        double S(double v) => store.Settings.ScaleUi(v);
        var canPublish = string.Equals(store.FinanceTemplateLevel, "publish", StringComparison.OrdinalIgnoreCase);

        var tplId = existing?.Id;
        var tplVersion = existing?.Version ?? 0;
        var name = existing?.Name ?? preset?.Name ?? "";
        var type = existing?.NormalizedType ?? preset?.Type ?? "报销";
        var evidence = existing?.Evidence ?? preset?.Evidence ?? "请上传发票或相关凭证";
        var channels = new HashSet<string>(
            existing?.Channels is { Count: > 0 } ? existing.Channels : (preset?.Channels ?? ["bank", "person"]),
            StringComparer.OrdinalIgnoreCase);
        var orderLinkMode = existing != null
            ? existing.EffectiveOrderLinkMode
            : (preset?.OrderLinkMode ?? "none");
        var (initL1, initL2) = existing != null
            ? existing.ResolveDefaultCategory()
            : (preset != null ? (preset.DefaultL1, preset.DefaultL2) : FinanceTaxonomy.ResolveTemplateDefault(name, null, null));
        var defaultL1 = initL1;
        var defaultL2 = initL2;
        var categoryManuallyEdited = existing != null && !string.IsNullOrWhiteSpace(existing.DefaultL2Category);

        var fields = existing != null
            ? existing.GetEffectiveFieldDefinitions()
                .Where(f => !string.Equals(f.Name, "关联订单号", StringComparison.OrdinalIgnoreCase))
                .Select(f => new OaFinanceFieldDefDto
                {
                    Name = f.Name,
                    Type = f.Type,
                    Required = f.Required,
                    Options = f.Options?.ToList()
                }).ToList()
            : (preset?.Fields.Select(f => new OaFinanceFieldDefDto
            {
                Name = f.Name,
                Type = f.Type,
                Required = f.Required,
                Options = f.Options?.ToList()
            }).ToList() ?? []);

        var nodes = existing != null
            ? existing.GetEffectiveApprovalNodes().Select(n => new OaFinanceApprovalNodeDefDto
            {
                Name = n.Name,
                Mode = string.IsNullOrWhiteSpace(n.Mode) ? "AND" : n.Mode,
                Approvers = n.Approvers.ToList()
            }).ToList()
            : [new OaFinanceApprovalNodeDefDto { Name = "直属主管", Mode = "AND", Approvers = ["manager"] }];

        var thresholdYuan = existing is { ThresholdCents: > 0 }
            ? (existing.ThresholdCents / 100m).ToString("0.00", CultureInfo.InvariantCulture)
            : "";
        var extraApprover = existing?.Extra ?? "";
        var ccAfterApproval = existing?.CcAfterApproval?.ToList() ?? [];
        var ccAfterPayment = existing?.CcAfterPayment?.ToList() ?? [];

        var approverDirectory = new Dictionary<long, OaFinanceApproverDto>();
        List<OaFinanceApproverDto> cachedStaff = [];
        try
        {
            var searchResp = await store.Api.Finance.SearchApproversAsync();
            cachedStaff = searchResp.Items;
            foreach (var u in cachedStaff) approverDirectory[u.Id] = u;
        }
        catch { }

        string FormatApproverToken(string token)
        {
            if (token == "manager") return "直属主管";
            if (token.StartsWith("fixed:", StringComparison.OrdinalIgnoreCase) && long.TryParse(token[6..], out var uid))
                return approverDirectory.TryGetValue(uid, out var u) ? u.Name : $"成员 #{uid}";
            return token;
        }

        // 3步清晰分页，消除信息轰炸
        var activeStep = 0; // 0=基础设置, 1=表单字段, 2=审批流程
        var outer = new StackPanel { Spacing = 14, Width = 680 };

        // 错误提示条
        var errorBanner = new Border
        {
            Visibility = Visibility.Collapsed,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 12, 8),
            Background = UiHelpers.Brush(26, 224, 49, 49),
            BorderBrush = UiHelpers.Brush(p.Bad),
            BorderThickness = new Thickness(1)
        };
        var errorTb = new TextBlock { FontSize = S(12), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorTb;

        void ShowError(string? msg)
        {
            errorBanner.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
            errorTb.Text = msg ?? "";
        }

        // 顶部步骤导航栏
        var stepBarHost = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(4),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1)
        };
        var stepGrid = new Grid { ColumnSpacing = 4 };
        for (var i = 0; i < 3; i++)
            stepGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stepBarHost.Child = stepGrid;

        var stepContentHost = new Grid { MinHeight = 360 };

        void RenderStep()
        {
            stepGrid.Children.Clear();
            var labels = new[]
            {
                ("1", "基础设置", ""),
                ("2", "表单字段", fields.Count > 0 ? $"{fields.Count}" : ""),
                ("3", "审批流程", $"{nodes.Count} 级")
            };
            for (var i = 0; i < labels.Length; i++)
            {
                var idx = i;
                var on = activeStep == idx;
                var (num, text, badge) = labels[idx];
                var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center };
                inner.Children.Add(new Border
                {
                    Width = 20,
                    Height = 20,
                    CornerRadius = new CornerRadius(10),
                    Background = on ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.Card),
                    Child = new TextBlock
                    {
                        Text = num,
                        FontSize = S(11),
                        FontWeight = FontWeights.Bold,
                        Foreground = on ? new SolidColorBrush(Colors.White) : UiHelpers.Brush(p.Muted),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
                inner.Children.Add(new TextBlock
                {
                    Text = text,
                    FontSize = S(12.5),
                    FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = on ? UiHelpers.Brush(p.Fg) : UiHelpers.Brush(p.Sub),
                    VerticalAlignment = VerticalAlignment.Center
                });
                if (!string.IsNullOrEmpty(badge))
                {
                    inner.Children.Add(new TextBlock
                    {
                        Text = badge,
                        FontSize = S(11),
                        Foreground = on ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Muted),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                var btn = new Button
                {
                    Content = inner,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 7, 8, 7),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(0),
                    Background = on ? UiHelpers.Brush(p.Card) : new SolidColorBrush(Colors.Transparent)
                };
                if (on)
                    UiHelpers.ApplyButtonVisualStates(btn, UiHelpers.Brush(p.Card), UiHelpers.Brush(p.Card));
                else
                    UiHelpers.ApplySurfaceHover(btn, p, active: false, transparentWhenIdle: true);
                btn.Click += (_, _) => { activeStep = idx; RenderStep(); };
                Grid.SetColumn(btn, idx);
                stepGrid.Children.Add(btn);
            }

            stepContentHost.Children.Clear();
            stepContentHost.Children.Add(activeStep switch
            {
                0 => BuildStepBasic(),
                1 => BuildStepFields(),
                _ => BuildStepFlow()
            });
        }

        // --- 步骤 1：基础设置 ---
        UIElement BuildStepBasic()
        {
            var sp = new StackPanel { Spacing = 16, Padding = new Thickness(4, 6, 4, 6) };

            var nameBox = new TextBox
            {
                Header = "模板名称",
                PlaceholderText = "例如：采购货款付款",
                Text = name
            };
            ComboBox? tplL1Combo = null;
            ComboBox? tplL2Combo = null;
            var syncingCategory = false;
            void SyncCategoryPickers(string l1, string l2)
            {
                if (tplL1Combo == null || tplL2Combo == null) return;
                syncingCategory = true;
                try
                {
                    var validL1 = FinanceTaxonomy.Level1Names.Contains(l1) ? l1 : FinanceTaxonomy.Level1Names[0];
                    tplL1Combo.SelectedItem = validL1;
                    tplL2Combo.Items.Clear();
                    var items = FinanceTaxonomy.GetLevel2ByLevel1(validL1);
                    foreach (var it in items) tplL2Combo.Items.Add(it);
                    var pick = items.Contains(l2) ? l2 : items[0];
                    tplL2Combo.SelectedItem = pick;
                    defaultL1 = validL1;
                    defaultL2 = pick;
                }
                finally { syncingCategory = false; }
            }
            nameBox.TextChanged += (_, _) =>
            {
                name = nameBox.Text;
                if (!categoryManuallyEdited)
                {
                    var inferred = FinanceTaxonomy.InferFromBusinessText(name, defaultL1, defaultL2);
                    if (inferred.AutoMatched)
                        SyncCategoryPickers(inferred.Level1, inferred.Level2);
                }
            };
            sp.Children.Add(nameBox);

            // 单据类型（卡片二选一，清晰直观）
            var typeWrap = new StackPanel { Spacing = 6 };
            typeWrap.Children.Add(new TextBlock { Text = "单据类型", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Sub) });
            var typeGrid = new Grid { ColumnSpacing = 10 };
            typeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            typeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            void AddTypeOption(int col, string key, string title, string desc)
            {
                var on = type == key;
                var box = new StackPanel { Spacing = 2 };
                box.Children.Add(new TextBlock { Text = title, FontSize = S(13), FontWeight = FontWeights.SemiBold, Foreground = on ? UiHelpers.Brush(p.AccentFg) : UiHelpers.Brush(p.Fg) });
                box.Children.Add(new TextBlock { Text = desc, FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Muted) });
                var btn = new Button
                {
                    Content = box,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(14, 10, 14, 10),
                    CornerRadius = new CornerRadius(10),
                    Background = on ? UiHelpers.Brush(p.AccentSoft) : UiHelpers.Brush(p.Feed),
                    BorderBrush = on ? UiHelpers.Brush(p.Accent) : UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1)
                };
                UiHelpers.ApplySurfaceHover(btn, p, active: on, idleSurface: p.Feed, bordered: true);
                btn.Click += (_, _) => { type = key; RenderStep(); };
                Grid.SetColumn(btn, col);
                typeGrid.Children.Add(btn);
            }
            AddTypeOption(0, "报销", "费用报销", "支持一单多行明细与自动合计");
            AddTypeOption(1, "付款", "对公 / 对私付款", "单笔打款，适合货款、货代账单");
            typeWrap.Children.Add(typeGrid);
            sp.Children.Add(typeWrap);

            // 默认费用分类（员工提交后自动归入此分类，财务审核时可调整）
            var mapCard = new StackPanel { Spacing = 8 };
            mapCard.Children.Add(new TextBlock { Text = "默认费用分类", FontSize = S(12.5), FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(p.Fg) });
            mapCard.Children.Add(new TextBlock
            {
                Text = "员工提交后默认归入此分类，财务审核时可按需调整",
                FontSize = S(11.5),
                Foreground = UiHelpers.Brush(p.Muted),
                TextWrapping = TextWrapping.Wrap
            });
            var mapGrid = new Grid { ColumnSpacing = 10 };
            mapGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mapGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            tplL1Combo = new ComboBox { Header = "费用大类", HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var l1 in FinanceTaxonomy.Level1Names) tplL1Combo.Items.Add(l1);
            mapGrid.Children.Add(tplL1Combo);
            tplL2Combo = new ComboBox { Header = "具体分类", HorizontalAlignment = HorizontalAlignment.Stretch };
            Grid.SetColumn(tplL2Combo, 1);
            mapGrid.Children.Add(tplL2Combo);
            SyncCategoryPickers(defaultL1, defaultL2);
            tplL1Combo.SelectionChanged += (_, _) =>
            {
                if (syncingCategory) return;
                if (tplL1Combo.SelectedItem is string s)
                {
                    categoryManuallyEdited = true;
                    SyncCategoryPickers(s, "");
                }
            };
            tplL2Combo.SelectionChanged += (_, _) =>
            {
                if (syncingCategory) return;
                if (tplL2Combo.SelectedItem is string s)
                {
                    categoryManuallyEdited = true;
                    defaultL2 = s;
                    if (FinanceTaxonomy.ResolveLevel1(s) is { } locked) defaultL1 = locked;
                }
            };
            mapCard.Children.Add(mapGrid);
            sp.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Background = UiHelpers.Brush(p.Feed),
                BorderBrush = UiHelpers.Brush(p.Line),
                BorderThickness = new Thickness(1),
                Child = mapCard
            });

            // 支付方式 + 订单号关联（并排清爽布局）
            var optGrid = new Grid { ColumnSpacing = 16 };
            optGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            optGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var chWrap = new StackPanel { Spacing = 6 };
            chWrap.Children.Add(new TextBlock { Text = "支持的支付方式", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Sub) });
            var chRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            foreach (var (key, label) in new[] { ("bank", "对公转账"), ("person", "对私银行卡"), ("wallet", "收款平台") })
            {
                var cap = key;
                var cb = new CheckBox { Content = label, IsChecked = channels.Contains(cap), MinWidth = 0 };
                cb.Checked += (_, _) => channels.Add(cap);
                cb.Unchecked += (_, _) => channels.Remove(cap);
                chRow.Children.Add(cb);
            }
            chWrap.Children.Add(chRow);
            optGrid.Children.Add(chWrap);

            var ordWrap = new StackPanel { Spacing = 6 };
            ordWrap.Children.Add(new TextBlock { Text = "订单号关联（补单/代发/售后）", FontSize = S(12.5), Foreground = UiHelpers.Brush(p.Sub) });
            var ordRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var (modeKey, modeLabel) in new[] { ("none", "不开启"), ("optional", "可选关联"), ("required", "必须关联") })
            {
                var cap = modeKey;
                ordRow.Children.Add(UiHelpers.QuietButton(modeLabel, p, S(11.5), orderLinkMode == cap, () =>
                {
                    orderLinkMode = cap;
                    RenderStep();
                }));
            }
            ordWrap.Children.Add(ordRow);
            Grid.SetColumn(ordWrap, 1);
            optGrid.Children.Add(ordWrap);
            sp.Children.Add(optGrid);

            var evidenceBox = new TextBox
            {
                Header = "凭证提示",
                PlaceholderText = "告知申请人需要上传哪些附件",
                Text = evidence
            };
            evidenceBox.TextChanged += (_, _) => evidence = evidenceBox.Text;
            sp.Children.Add(evidenceBox);

            return sp;
        }

        // --- 步骤 2：表单字段 ---
        UIElement BuildStepFields()
        {
            var sp = new StackPanel { Spacing = 12, Padding = new Thickness(4, 4, 4, 4) };
            var bar = new Grid();
            bar.Children.Add(new TextBlock
            {
                Text = "除默认事由、科目、金额和账户外，可按需补充字段",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
            var addBtn = UiHelpers.QuietButton("+ 添加字段", p, S(12), false, () =>
            {
                if (fields.Count >= 30) { ShowError("最多 30 个字段"); return; }
                fields.Add(new OaFinanceFieldDefDto { Name = "", Type = "text", Required = false });
                RenderStep();
            });
            addBtn.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Children.Add(addBtn);
            sp.Children.Add(bar);

            var list = new StackPanel { Spacing = 8 };
            if (fields.Count == 0)
            {
                list.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(16, 28, 16, 28),
                    Background = UiHelpers.Brush(p.Feed),
                    Child = new TextBlock
                    {
                        Text = "暂无自定义字段，点击右上角「+ 添加字段」",
                        FontSize = S(12.5),
                        Foreground = UiHelpers.Brush(p.Muted),
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                });
            }
            else
            {
                var types = new[] { ("text", "单行文本"), ("textarea", "多行文本"), ("number", "数字"), ("date", "日期"), ("select", "单选下拉") };
                for (var i = 0; i < fields.Count; i++)
                {
                    var idx = i;
                    var fd = fields[idx];
                    var cardSp = new StackPanel { Spacing = 8 };
                    var row = new Grid { ColumnSpacing = 8 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var fName = new TextBox { PlaceholderText = "字段名称", Text = fd.Name };
                    fName.TextChanged += (_, _) => fd.Name = fName.Text;
                    row.Children.Add(fName);

                    var fType = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
                    foreach (var (tk, tl) in types) fType.Items.Add(new ComboBoxItem { Content = tl, Tag = tk });
                    fType.SelectedIndex = Math.Max(0, Array.FindIndex(types, x => x.Item1 == fd.Type));
                    fType.SelectionChanged += (_, _) =>
                    {
                        if (fType.SelectedItem is ComboBoxItem ci && ci.Tag is string tk && fd.Type != tk)
                        {
                            fd.Type = tk;
                            RenderStep();
                        }
                    };
                    Grid.SetColumn(fType, 1);
                    row.Children.Add(fType);

                    var reqCb = new CheckBox { Content = "必填", IsChecked = fd.Required, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
                    reqCb.Checked += (_, _) => fd.Required = true;
                    reqCb.Unchecked += (_, _) => fd.Required = false;
                    Grid.SetColumn(reqCb, 2);
                    row.Children.Add(reqCb);

                    var delBtn = UiHelpers.QuietButton("删除", p, S(11.5), false, () => { fields.RemoveAt(idx); RenderStep(); });
                    Grid.SetColumn(delBtn, 3);
                    row.Children.Add(delBtn);
                    cardSp.Children.Add(row);

                    if (fd.Type == "select")
                    {
                        var optBox = new TextBox
                        {
                            PlaceholderText = "选项内容（用逗号分隔）",
                            Text = fd.Options != null ? string.Join(",", fd.Options) : ""
                        };
                        optBox.TextChanged += (_, _) =>
                        {
                            fd.Options = optBox.Text
                                .Split([',', '，', '、'], StringSplitOptions.RemoveEmptyEntries)
                                .Select(x => x.Trim())
                                .Where(x => !string.IsNullOrWhiteSpace(x))
                                .Distinct()
                                .ToList();
                        };
                        cardSp.Children.Add(optBox);
                    }

                    list.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(12, 10, 12, 10),
                        Background = UiHelpers.Brush(p.Feed),
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1),
                        Child = cardSp
                    });
                }
            }
            sp.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return sp;
        }

        // --- 步骤 3：审批流程 ---
        UIElement BuildStepFlow()
        {
            var sp = new StackPanel { Spacing = 10, Padding = new Thickness(4, 4, 4, 4) };
            var bar = new Grid();
            bar.Children.Add(new TextBlock
            {
                Text = "按顺序流转，支持会签/或签与大额加签",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Muted),
                VerticalAlignment = VerticalAlignment.Center
            });
            var addNodeBtn = UiHelpers.QuietButton("+ 添加节点", p, S(12), false, () =>
            {
                if (nodes.Count >= 12) { ShowError("最多 12 级节点"); return; }
                nodes.Add(new OaFinanceApprovalNodeDefDto { Name = $"第 {nodes.Count + 1} 级审批", Mode = "AND", Approvers = [] });
                RenderStep();
            });
            addNodeBtn.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Children.Add(addNodeBtn);
            sp.Children.Add(bar);

            var chain = new StackPanel { Spacing = 8 };
            for (var i = 0; i < nodes.Count; i++)
            {
                var idx = i;
                var nd = nodes[idx];
                var inner = new StackPanel { Spacing = 8 };

                var top = new Grid { ColumnSpacing = 8 };
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                top.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(8, 2, 8, 2),
                    Background = UiHelpers.Brush(p.Accent),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = $"第 {idx + 1} 级", FontSize = S(11), FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White) }
                });

                var ndName = new TextBox { PlaceholderText = "节点名称", Text = nd.Name };
                ndName.TextChanged += (_, _) => nd.Name = ndName.Text;
                Grid.SetColumn(ndName, 1);
                top.Children.Add(ndName);

                var modeBtn = UiHelpers.QuietButton(nd.Mode == "OR" ? "或签" : "会签", p, S(11.5), false, () =>
                {
                    nd.Mode = nd.Mode == "OR" ? "AND" : "OR";
                    RenderStep();
                });
                Grid.SetColumn(modeBtn, 2);
                top.Children.Add(modeBtn);

                if (nodes.Count > 1)
                {
                    var rmBtn = UiHelpers.QuietButton("移除", p, S(11.5), false, () => { nodes.RemoveAt(idx); RenderStep(); });
                    Grid.SetColumn(rmBtn, 3);
                    top.Children.Add(rmBtn);
                }
                inner.Children.Add(top);

                var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var ap in nd.Approvers.ToList())
                {
                    var capAp = ap;
                    var chipInner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
                    chipInner.Children.Add(new TextBlock { Text = FormatApproverToken(capAp), FontSize = S(12), Foreground = UiHelpers.Brush(p.Fg), VerticalAlignment = VerticalAlignment.Center });
                    var xBtn = new Button
                    {
                        Content = "×",
                        FontSize = S(11),
                        Padding = new Thickness(3, 0, 3, 0),
                        MinWidth = 0,
                        MinHeight = 0,
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0),
                        Foreground = UiHelpers.Brush(p.Muted)
                    };
                    xBtn.Click += (_, _) => { nd.Approvers.Remove(capAp); RenderStep(); };
                    chipInner.Children.Add(xBtn);
                    chips.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(12),
                        Padding = new Thickness(9, 3, 6, 3),
                        Background = UiHelpers.Brush(p.Card),
                        BorderBrush = UiHelpers.Brush(p.Line),
                        BorderThickness = new Thickness(1),
                        Child = chipInner
                    });
                }
                if (nd.Approvers.Count == 0)
                    chips.Children.Add(new TextBlock { Text = "请选择审批人", FontSize = S(11.5), Foreground = UiHelpers.Brush(p.Bad), VerticalAlignment = VerticalAlignment.Center });
                inner.Children.Add(chips);

                var addRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (!nd.Approvers.Contains("manager"))
                    addRow.Children.Add(UiHelpers.QuietButton("+ 直属主管", p, S(11.5), false, () => { nd.Approvers.Add("manager"); RenderStep(); }));

                var staffPicker = new ComboBox { PlaceholderText = "+ 添加成员", Width = 220 };
                foreach (var st in cachedStaff)
                {
                    var tk = $"fixed:{st.Id}";
                    if (!nd.Approvers.Contains(tk))
                        staffPicker.Items.Add(new ComboBoxItem { Content = $"{st.Name} · {st.Department ?? ""}", Tag = tk });
                }
                staffPicker.SelectionChanged += (_, _) =>
                {
                    if (staffPicker.SelectedItem is ComboBoxItem ci && ci.Tag is string tk && !nd.Approvers.Contains(tk))
                    {
                        nd.Approvers.Add(tk);
                        RenderStep();
                    }
                };
                addRow.Children.Add(staffPicker);
                inner.Children.Add(addRow);

                chain.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 10, 12, 10),
                    Background = UiHelpers.Brush(p.Feed),
                    BorderBrush = UiHelpers.Brush(p.Line),
                    BorderThickness = new Thickness(1),
                    Child = inner
                });
            }

            // 大额自动加签（紧凑一行）
            var extraGrid = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 6, 0, 0) };
            extraGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            extraGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });

            var thresholdBox = new TextBox { Header = "大额加签阈值（元，选填）", PlaceholderText = "如 5000", Text = thresholdYuan };
            thresholdBox.TextChanged += (_, _) => thresholdYuan = thresholdBox.Text;
            extraGrid.Children.Add(thresholdBox);

            var extraPicker = new ComboBox { Header = "超额加签人", PlaceholderText = "不加签", HorizontalAlignment = HorizontalAlignment.Stretch };
            extraPicker.Items.Add(new ComboBoxItem { Content = "不加签", Tag = "" });
            extraPicker.Items.Add(new ComboBoxItem { Content = "直属主管", Tag = "manager" });
            foreach (var st in cachedStaff)
                extraPicker.Items.Add(new ComboBoxItem { Content = $"{st.Name} · {st.Department ?? ""}", Tag = $"fixed:{st.Id}" });
            for (var k = 0; k < extraPicker.Items.Count; k++)
            {
                if (extraPicker.Items[k] is ComboBoxItem ci && (ci.Tag as string) == extraApprover)
                {
                    extraPicker.SelectedIndex = k;
                    break;
                }
            }
            extraPicker.SelectionChanged += (_, _) => { if (extraPicker.SelectedItem is ComboBoxItem ci) extraApprover = ci.Tag as string ?? ""; };
            Grid.SetColumn(extraPicker, 1);
            extraGrid.Children.Add(extraPicker);
            chain.Children.Add(extraGrid);

            sp.Children.Add(new ScrollViewer { Content = chain, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return sp;
        }

        outer.Children.Add(errorBanner);
        outer.Children.Add(stepBarHost);
        outer.Children.Add(stepContentHost);
        RenderStep();

        var saved = false;
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = existing != null ? $"编辑模板 · {existing.Name}" : (preset != null ? $"新建模板 · {preset.Name}" : "新建审批模板"),
            Content = outer,
            PrimaryButtonText = canPublish ? "发布上线" : "保存草稿",
            SecondaryButtonText = canPublish ? "存草稿" : "",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            PrimaryButtonStyle = UiHelpers.BuildDialogPrimaryButtonStyle(p)
        };
        dialog.Resources["ContentDialogMaxWidth"] = 760.0;
        dialog.Resources["ContentDialogMinWidth"] = 720.0;

        async Task<bool> PersistAsync(bool publish)
        {
            ShowError(null);
            if (string.IsNullOrWhiteSpace(name)) { activeStep = 0; RenderStep(); ShowError("请填写模板名称"); return false; }
            if (channels.Count == 0) { activeStep = 0; RenderStep(); ShowError("请至少勾选一种支付方式"); return false; }
            if (string.IsNullOrWhiteSpace(evidence)) { activeStep = 0; RenderStep(); ShowError("请填写凭证提示"); return false; }
            if (fields.Any(f => string.IsNullOrWhiteSpace(f.Name))) { activeStep = 1; RenderStep(); ShowError("请填写完整的字段名称"); return false; }
            if (fields.Any(f => f.Type == "select" && (f.Options == null || f.Options.Count == 0))) { activeStep = 1; RenderStep(); ShowError("单选下拉请至少填写一个选项"); return false; }
            if (nodes.Count == 0 || nodes.Any(n => n.Approvers.Count == 0)) { activeStep = 2; RenderStep(); ShowError("每个审批节点至少需要 1 位审批人"); return false; }

            var thresholdCents = ApprovalComposeModal.ParseYuanToCents(thresholdYuan);
            if (thresholdCents > 0 && string.IsNullOrWhiteSpace(extraApprover))
            {
                activeStep = 2;
                RenderStep();
                ShowError("已填大额阈值，请选择超额加签人");
                return false;
            }

            var persistFieldDefs = fields.Select(f => new OaFinanceFieldDefDto
            {
                Name = f.Name.Trim(),
                Type = f.Type,
                Required = f.Required,
                Options = f.Type == "select" ? f.Options : null
            }).ToList();

            // 向后兼容：同时写入「关联订单号」字段定义，保证尚未新增 order_link_mode 列的后端也能持久化关联策略
            if (orderLinkMode is "optional" or "required")
            {
                persistFieldDefs.Add(new OaFinanceFieldDefDto
                {
                    Name = "关联订单号",
                    Type = "text",
                    Required = orderLinkMode == "required",
                    Placeholder = "输入或粘贴订单号自动匹配"
                });
            }

            var req = new OaFinanceSaveTemplateRequestDto
            {
                Id = string.IsNullOrWhiteSpace(tplId) ? Guid.NewGuid().ToString() : tplId!,
                Name = name.Trim(),
                Type = type,
                Channels = channels.ToList(),
                Evidence = evidence.Trim(),
                Fields = persistFieldDefs.Select(f => f.Name).ToList(),
                Required = persistFieldDefs.Where(f => f.Required).Select(f => f.Name).ToList(),
                FieldDefinitions = persistFieldDefs,
                Nodes = nodes.Select(n => n.Approvers.First()).ToList(),
                ApprovalNodes = nodes.Select((n, idx) => new OaFinanceApprovalNodeDefDto
                {
                    Name = string.IsNullOrWhiteSpace(n.Name) ? $"第 {idx + 1} 级" : n.Name.Trim(),
                    Mode = n.Mode,
                    Approvers = n.Approvers.ToList()
                }).ToList(),
                ThresholdCents = thresholdCents,
                Extra = thresholdCents > 0 ? extraApprover : "",
                CcAfterApproval = ccAfterApproval.Count > 0 ? ccAfterApproval : null,
                CcAfterPayment = ccAfterPayment.Count > 0 ? ccAfterPayment : null,
                OrderLinkMode = orderLinkMode,
                DefaultL1Category = string.IsNullOrWhiteSpace(defaultL1) ? null : defaultL1,
                DefaultL2Category = string.IsNullOrWhiteSpace(defaultL2) ? null : defaultL2,
                Version = tplVersion,
                Publish = publish
            };

            try
            {
                await store.Api.Finance.SaveTemplateAsync(req);
                saved = true;
                store.ShowToast(publish ? $"「{req.Name}」已发布上线" : $"「{req.Name}」已存为草稿", "checkmark");
                await store.RefreshFinanceTemplatesAsync();
                return true;
            }
            catch (YongboApiException ex)
            {
                ShowError(ex.UserFriendlyMessage);
                return false;
            }
            catch (Exception ex)
            {
                ShowError($"保存失败：{ex.Message}");
                return false;
            }
        }

        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            var d = args.GetDeferral();
            try { if (!await PersistAsync(canPublish)) args.Cancel = true; }
            finally { d.Complete(); }
        };

        dialog.SecondaryButtonClick += async (sender, args) =>
        {
            var d = args.GetDeferral();
            try { if (!await PersistAsync(false)) args.Cancel = true; }
            finally { d.Complete(); }
        };

        await UiHelpers.ShowDialogSafeAsync(dialog);
        return saved;
    }

    /// <summary>财务打款登记弹窗。</summary>
    public static async Task<bool> ShowPaymentModalAsync(
        XamlRoot xamlRoot,
        WorkspaceStore store,
        OaFinanceDocumentDto doc)
    {
        var p = store.Settings.CurrentPalette;
        double S(double v) => store.Settings.ScaleUi(v);

        var effectiveCents = doc.ApprovedAmountCents ?? doc.EffectiveAmountCents;
        var dateText = DateTime.Today.ToString("yyyy-MM-dd");
        var amountText = (effectiveCents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
        var bankRefText = "";
        var receiptFileId = "";
        var receiptFileName = "";
        var (payL1, payL2, _) = doc.ResolveAccountingCategory();

        var root = new StackPanel { Spacing = 12, Width = 460 };
        var errTb = new TextBlock { Visibility = Visibility.Collapsed, FontSize = S(12), Foreground = UiHelpers.Brush(p.Bad), TextWrapping = TextWrapping.Wrap };
        root.Children.Add(errTb);

        root.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Background = UiHelpers.Brush(p.Feed),
            Child = new TextBlock
            {
                Text = $"{doc.DisplayTitle}\n收款：{doc.Holder ?? "—"} · {doc.Bank ?? "—"} · {doc.Account ?? "—"}",
                FontSize = S(12),
                Foreground = UiHelpers.Brush(p.Sub),
                TextWrapping = TextWrapping.Wrap
            }
        });

        var datePicker = UiHelpers.CreateDatePicker(
            dateText,
            p,
            header: "实付日期",
            placeholder: "选择实付日期",
            defaultToToday: true,
            onChanged: d => dateText = d);
        root.Children.Add(datePicker);

        var amtBox = new TextBox { Header = "实付金额（元）", Text = amountText, FontFamily = FontCatalog.MonospaceFont };
        amtBox.TextChanged += (_, _) => amountText = amtBox.Text;
        root.Children.Add(amtBox);

        // 入账分类确认（出纳打款前可按需调整）
        var catBox = new StackPanel { Spacing = 6 };
        var changeCategory = new CheckBox { Content = "改判整单入账分类" };
        catBox.Children.Add(changeCategory);
        var catGrid = new Grid { ColumnSpacing = 8 };
        catGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        catGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        var payL1Combo = new ComboBox { PlaceholderText = "费用大类", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var l1 in FinanceTaxonomy.Level1Names) payL1Combo.Items.Add(l1);
        payL1Combo.SelectedItem = FinanceTaxonomy.Level1Names.Contains(payL1) ? payL1 : FinanceTaxonomy.Level1Names[0];
        catGrid.Children.Add(payL1Combo);
        var payL2Combo = new ComboBox { PlaceholderText = "具体分类", HorizontalAlignment = HorizontalAlignment.Stretch };
        void FillPayCatL2(string selL1, string? prefL2)
        {
            payL2Combo.Items.Clear();
            var items = FinanceTaxonomy.GetLevel2ByLevel1(selL1);
            foreach (var it in items) payL2Combo.Items.Add(it);
            var pick = prefL2 != null && items.Contains(prefL2) ? prefL2 : items[0];
            payL2Combo.SelectedItem = pick;
            payL1 = selL1;
            payL2 = pick;
        }
        FillPayCatL2(payL1Combo.SelectedItem?.ToString() ?? "管理费用", payL2);
        payL1Combo.SelectionChanged += (_, _) => { if (payL1Combo.SelectedItem is string s) FillPayCatL2(s, null); };
        payL2Combo.SelectionChanged += (_, _) =>
        {
            if (payL2Combo.SelectedItem is string s)
            {
                payL2 = s;
                if (FinanceTaxonomy.ResolveLevel1(s) is { } locked) payL1 = locked;
            }
        };
        Grid.SetColumn(payL2Combo, 1);
        catGrid.Children.Add(payL2Combo);
        catGrid.Visibility = Visibility.Collapsed;
        changeCategory.Checked += (_, _) => catGrid.Visibility = Visibility.Visible;
        changeCategory.Unchecked += (_, _) => catGrid.Visibility = Visibility.Collapsed;
        catBox.Children.Add(catGrid);
        root.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 8, 10, 8),
            Background = UiHelpers.Brush(p.Feed),
            BorderBrush = UiHelpers.Brush(p.Line),
            BorderThickness = new Thickness(1),
            Child = catBox
        });

        var allocations = new Dictionary<string, TextBox>(StringComparer.Ordinal);
        var orders = doc.LinkedOrders ?? [];
        if (orders.Count > 0)
        {
            root.Children.Add(new TextBlock { Text = "逐单确认实付分摊（元）", FontWeight = FontWeights.SemiBold });
            foreach (var order in orders)
            {
                var field = new TextBox { Header = order.OnlineOrderNo, PlaceholderText = "本单承担金额，可填 0",
                    Text = orders.Count == 1 ? amountText : "" };
                allocations.Add(order.OnlineOrderNo, field);
                root.Children.Add(field);
            }
        }

        var refBox = new TextBox { Header = "交易流水号", PlaceholderText = "填写打款流水号", Text = bankRefText };
        refBox.TextChanged += (_, _) => bankRefText = refBox.Text;
        root.Children.Add(refBox);

        var receiptRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var receiptStatus = new TextBlock { Text = "未上传回单", FontSize = S(12), Foreground = UiHelpers.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center };
        var pickReceiptBtn = UiHelpers.QuietButton("+ 上传回单", p, S(11.5), false, async () =>
        {
            try
            {
                var picker = new FileOpenPicker();
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentApp.MainWindow));
                picker.FileTypeFilter.Add("*");
                var sf = await picker.PickSingleFileAsync();
                if (sf == null) return;
                var bytes = await File.ReadAllBytesAsync(sf.Path);
                var uploaded = await store.Api.Finance.UploadFileAsync(sf.Name, bytes, sf.ContentType);
                if (uploaded != null && !string.IsNullOrWhiteSpace(uploaded.Id))
                {
                    receiptFileId = uploaded.Id;
                    receiptFileName = sf.Name;
                    receiptStatus.Text = $"已上传：{receiptFileName}";
                    receiptStatus.Foreground = UiHelpers.Brush(p.Good);
                }
            }
            catch (Exception ex)
            {
                errTb.Text = $"上传失败：{ex.Message}";
                errTb.Visibility = Visibility.Visible;
            }
        });
        receiptRow.Children.Add(pickReceiptBtn);
        receiptRow.Children.Add(receiptStatus);
        root.Children.Add(receiptRow);

        var paid = false;
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = "登记实付",
            Content = new ScrollViewer { Content = root, MaxHeight = Math.Max(220, xamlRoot.Size.Height * 0.65) },
            PrimaryButtonText = "确认已付款",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            PrimaryButtonStyle = UiHelpers.BuildDialogPrimaryButtonStyle(p)
        };

        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            var d = args.GetDeferral();
            try
            {
                var cents = ApprovalComposeModal.ParseYuanToCents(amountText);
                if (string.IsNullOrWhiteSpace(dateText) || cents <= 0 || string.IsNullOrWhiteSpace(bankRefText) || string.IsNullOrWhiteSpace(receiptFileId))
                {
                    errTb.Text = "请填全实付日期、金额、流水号并上传回单";
                    errTb.Visibility = Visibility.Visible;
                    args.Cancel = true;
                    return;
                }
                var confirmed = new List<OaOrderAllocationDto>();
                foreach (var (number, field) in allocations)
                {
                    if (!decimal.TryParse(field.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var yuan)
                        || yuan < 0 || yuan > effectiveCents / 100m || decimal.Round(yuan, 2) != yuan)
                    {
                        errTb.Text = $"请为订单 {number} 填写有效的分摊金额（最多两位小数）";
                        errTb.Visibility = Visibility.Visible;
                        args.Cancel = true;
                        return;
                    }
                    confirmed.Add(new(number, (long)(yuan * 100m)));
                }
                if (confirmed.Count > 0 && confirmed.Sum(a => a.AmountCents) != cents)
                {
                    errTb.Text = "逐单分摊合计须等于实付金额";
                    errTb.Visibility = Visibility.Visible;
                    args.Cancel = true;
                    return;
                }
                await store.Api.Finance.RecordPaymentAsync(doc.Id, new OaFinancePaymentRequestDto
                {
                    Date = dateText.Trim(),
                    AmountCents = cents,
                    BankReference = bankRefText.Trim(),
                    Receipt = receiptFileId,
                    OrderAllocations = confirmed.Count > 0 ? confirmed : null,
                    L1Category = changeCategory.IsChecked == true ? payL1 : null,
                    L2Category = changeCategory.IsChecked == true ? payL2 : null
                });
                paid = true;
                store.ShowToast("已登记实付", "checkmark");
                _ = store.RefreshLiveFinanceAsync();
            }
            catch (YongboApiException ex)
            {
                errTb.Text = ex.UserFriendlyMessage;
                errTb.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
            catch (Exception ex)
            {
                errTb.Text = $"登记失败：{ex.Message}";
                errTb.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
            finally { d.Complete(); }
        };

        await UiHelpers.ShowDialogSafeAsync(dialog);
        return paid;
    }
}
