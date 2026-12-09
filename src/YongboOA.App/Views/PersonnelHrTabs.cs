using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YongboOA.App.Controls;
using YongboOA.App.Platform;
using YongboOA.Core.Api;
using YongboOA.Core.Models;
using YongboOA.Core.Services;

namespace YongboOA.App.Views;

/// <summary>
/// 在职花名册员工详情扩展页签：敏感扩展档案与材料、劳动/劳务合同台账、薪酬体系台账。
/// 优先调用 OA 后端真实接口；若后端尚未上线（404/501），自动无缝切换至本地联调预览沙盒。
/// </summary>
public sealed partial class PersonnelView
{
    private readonly OnboardingLocalPreviewStore onboardingPreview = new();
    private bool onboardingPreviewMode;
    private bool revealEmployeeSensitive;
    private bool revealEmployeeSalary;

    private string CurrentActorName =>
        identity?.User.DisplayName
        ?? identity?.User.Username
        ?? "管理员";

    private async Task<EmployeeArchiveDto> FetchEmployeeArchiveAsync(long userId, bool reveal, CancellationToken ct)
    {
        try
        {
            var data = await store.Api.Onboarding.GetEmployeeArchiveAsync(userId, reveal, ct);
            onboardingPreviewMode = false;
            return data;
        }
        catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
        {
            onboardingPreviewMode = true;
            return onboardingPreview.GetEmployeeArchive(userId);
        }
    }

    private async Task<EmployeeArchiveDto> PersistEmployeeArchiveAsync(long userId, EmployeeArchiveDto archive, CancellationToken ct)
    {
        try
        {
            var data = await store.Api.Onboarding.SaveEmployeeArchiveAsync(userId, archive, ct);
            onboardingPreviewMode = false;
            return data;
        }
        catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
        {
            onboardingPreviewMode = true;
            return onboardingPreview.SaveEmployeeArchive(userId, archive);
        }
    }

    private async Task<List<EmployeeContractDto>> FetchEmployeeContractsAsync(long userId, CancellationToken ct)
    {
        try
        {
            var list = await store.Api.Onboarding.ListEmployeeContractsAsync(userId, ct);
            onboardingPreviewMode = false;
            return list;
        }
        catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
        {
            onboardingPreviewMode = true;
            return onboardingPreview.ListEmployeeContracts(userId);
        }
    }

    private async Task<EmployeeContractDto> PersistEmployeeContractAsync(long userId, EmployeeContractDto contract, CancellationToken ct)
    {
        try
        {
            var saved = await store.Api.Onboarding.SaveEmployeeContractAsync(userId, contract, ct);
            onboardingPreviewMode = false;
            return saved;
        }
        catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
        {
            onboardingPreviewMode = true;
            return onboardingPreview.SaveEmployeeContract(userId, contract);
        }
    }

    private async Task<List<EmployeeCompensationDto>> FetchEmployeeCompensationsAsync(long userId, CancellationToken ct)
    {
        try
        {
            var list = await store.Api.Onboarding.ListEmployeeCompensationsAsync(userId, ct);
            onboardingPreviewMode = false;
            return list;
        }
        catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
        {
            onboardingPreviewMode = true;
            return onboardingPreview.ListEmployeeCompensations(userId);
        }
    }

    private async Task<EmployeeCompensationDto> PersistEmployeeCompensationAsync(long userId, EmployeeCompensationDto compensation, CancellationToken ct)
    {
        try
        {
            var saved = await store.Api.Onboarding.SaveEmployeeCompensationAsync(userId, compensation, ct);
            onboardingPreviewMode = false;
            return saved;
        }
        catch (Exception ex) when (OnboardingLocalPreviewStore.IsBackendNotImplemented(ex))
        {
            onboardingPreviewMode = true;
            return onboardingPreview.SaveEmployeeCompensation(userId, compensation, CurrentActorName);
        }
    }

    // ==================== 1. 档案 Tab 扩展：敏感档案与入职材料 ====================

    private void RenderExtendedArchiveHost(OaPersonDto person, ThemePalette pal)
    {
        var host = Stack(8);
        detail.Children.Add(host);
        _ = LoadExtendedArchiveAsync(person, host, pal);
    }

    private async Task LoadExtendedArchiveAsync(OaPersonDto person, StackPanel host, ThemePalette pal)
    {
        host.Children.Clear();
        host.Children.Add(Eyebrow("个人敏感档案与入职材料"));
        host.Children.Add(Text("正在加载扩展档案…", 12, false, true));

        EmployeeArchiveDto archive;
        try
        {
            archive = await FetchEmployeeArchiveAsync(person.Id, revealEmployeeSensitive, lifetime.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            host.Children.Clear();
            host.Children.Add(Eyebrow("个人敏感档案与入职材料"));
            host.Children.Add(Text($"扩展档案加载失败：{ex.Message}", 12, false, true));
            return;
        }

        if (!active || selected?.Id != person.Id || detailSection != "档案") return;

        host.Children.Clear();
        var topBar = new Grid { ColumnSpacing = 8 };
        topBar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var leftTitle = Row(8);
        leftTitle.VerticalAlignment = VerticalAlignment.Center;
        leftTitle.Children.Add(Eyebrow("个人敏感档案与入职材料"));
        if (onboardingPreviewMode)
            leftTitle.Children.Add(MakePreviewModePill(pal));
        topBar.Children.Add(leftTitle);

        var rightBtns = Row(6);
        var eyeBtn = UiHelpers.GhostButton(revealEmployeeSensitive ? "隐藏明文" : "查看明文", pal, S(11.5), () =>
        {
            revealEmployeeSensitive = !revealEmployeeSensitive;
            _ = LoadExtendedArchiveAsync(person, host, pal);
        });
        rightBtns.Children.Add(eyeBtn);
        if (Manager)
        {
            var editArchiveBtn = UiHelpers.QuietButton("补充扩展档案", pal, S(11.5), false, () =>
                Run(() => EditEmployeeArchiveDialogAsync(person, archive), "正在保存员工扩展档案…"));
            rightBtns.Children.Add(editArchiveBtn);
        }
        Grid.SetColumn(rightBtns, 1);
        topBar.Children.Add(rightBtns);
        host.Children.Add(topBar);

        var idDisplay = revealEmployeeSensitive
            ? Show(archive.IdNumber)
            : (!string.IsNullOrWhiteSpace(archive.IdNumberMasked) ? archive.IdNumberMasked! : OnboardingCatalog.MaskIdCard(archive.IdNumber));
        var bankDisplay = revealEmployeeSensitive
            ? Show(archive.BankAccount)
            : (!string.IsNullOrWhiteSpace(archive.BankAccountMasked) ? archive.BankAccountMasked! : OnboardingCatalog.MaskBankAccount(archive.BankAccount));
        var eduParts = new[] { archive.Education, archive.School, archive.Major }.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        var verifiedDocs = archive.Documents.Count(d => d.Status is "verified" or "waived");
        var totalDocs = archive.Documents.Count;

        var fields = new (string Label, string Value, bool Mono)[]
        {
            ("证件号码", $"{archive.IdType} · {idDisplay}", true),
            ("学历与院校", eduParts.Count > 0 ? string.Join(" · ", eduParts) : "—", false),
            ("工资卡号", string.IsNullOrWhiteSpace(archive.BankName) ? bankDisplay : $"{archive.BankName} · {bankDisplay}", true),
            ("社保 / 公积金地", $"{Show(archive.SocialSecurityCity)} / {Show(archive.HousingFundCity)}", false),
            ("现居住地址", Show(archive.CurrentAddress), false),
            ("入职材料核验", totalDocs > 0 ? $"已核验 {verifiedDocs} / {totalDocs} 项" : "暂未登记材料", false)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        int rowCount = (fields.Length + 1) / 2;
        for (int r = 0; r < rowCount; r++) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });

        for (int i = 0; i < fields.Length; i++)
        {
            var (lbl, val, mono) = fields[i];
            int r = i / 2, c = i % 2;
            var cell = Stack(3);
            cell.Children.Add(Text(lbl, 11.5, false, true));
            cell.Children.Add(new TextBlock
            {
                Text = val,
                FontFamily = mono ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
                FontSize = S(13),
                FontWeight = val == "—" ? FontWeights.Normal : FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(val == "—" ? pal.Muted : pal.Fg),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            });
            var wrap = new Border
            {
                Padding = new Thickness(16, 10, 16, 10),
                BorderBrush = UiHelpers.Brush(pal.Line),
                BorderThickness = new Thickness(c == 1 ? 1 : 0, 0, 0, r < rowCount - 1 ? 1 : 0),
                Child = cell
            };
            Grid.SetRow(wrap, r);
            Grid.SetColumn(wrap, c);
            grid.Children.Add(wrap);
        }

        host.Children.Add(UiHelpers.Card(grid, pal, new Thickness(0), 10));
    }

    private async Task EditEmployeeArchiveDialogAsync(OaPersonDto person, EmployeeArchiveDto current)
    {
        var form = Stack(12);
        var idInput = MakeInput("身份证 / 证件号码", current.IdNumber, 32, "如 330106199706184521");
        var genderInput = MakeInput("性别", current.Gender, 12, "男 / 女");
        form.Children.Add(TwoCol(idInput, genderInput));

        var eduInput = MakeInput("最高学历", current.Education, 32, "本科 / 硕士 / 大专");
        var schoolInput = MakeInput("毕业院校", current.School, 64, "学校全称");
        form.Children.Add(TwoCol(eduInput, schoolInput));

        var majorInput = MakeInput("专业", current.Major, 64, "所学专业");
        var prevCompanyInput = MakeInput("上家任职单位", current.PreviousCompany, 64, "可选");
        form.Children.Add(TwoCol(majorInput, prevCompanyInput));

        var bankNameInput = MakeInput("工资卡开户行", current.BankName, 48, "如 招商银行");
        var bankBranchInput = MakeInput("开户支行", current.BankBranch, 64, "如 杭州高新支行");
        form.Children.Add(TwoCol(bankNameInput, bankBranchInput));

        var bankAccountInput = Field(form, "工资卡银行账号", current.BankAccount, 36);
        var ssCityInput = MakeInput("社保缴纳地", current.SocialSecurityCity, 32, "如 杭州");
        var hfCityInput = MakeInput("公积金缴纳地", current.HousingFundCity, 32, "如 杭州");
        form.Children.Add(TwoCol(ssCityInput, hfCityInput));

        var addrInput = Field(form, "现居住地址", current.CurrentAddress, 128);
        var emName = MakeInput("紧急联系人", current.EmergencyName, 32);
        var emPhone = MakeInput("紧急联系电话", current.EmergencyPhone, 24);
        form.Children.Add(TwoCol(emName, emPhone));

        bool ok = await Form($"完善扩展档案 · {person.Name}", form, "保存档案",
            onSubmit: async () =>
            {
                current.IdNumber = idInput.Text.Trim();
                current.Gender = genderInput.Text.Trim();
                current.Education = eduInput.Text.Trim();
                current.School = schoolInput.Text.Trim();
                current.Major = majorInput.Text.Trim();
                current.PreviousCompany = prevCompanyInput.Text.Trim();
                current.BankName = bankNameInput.Text.Trim();
                current.BankBranch = bankBranchInput.Text.Trim();
                current.BankAccount = bankAccountInput.Text.Trim();
                current.SocialSecurityCity = ssCityInput.Text.Trim();
                current.HousingFundCity = hfCityInput.Text.Trim();
                current.CurrentAddress = addrInput.Text.Trim();
                current.EmergencyName = emName.Text.Trim();
                current.EmergencyPhone = emPhone.Text.Trim();
                await PersistEmployeeArchiveAsync(person.Id, current, lifetime.Token);
            },
            minWidth: 540);

        if (ok)
        {
            notice.Text = $"已更新 {person.Name} 的扩展敏感档案。";
            RenderDetail();
        }
    }

    // ==================== 2. 合同 Tab：劳动 / 劳务合同档案 ====================

    private void RenderContractsTab(OaPersonDto person, ThemePalette pal)
    {
        var host = Stack(12);
        detail.Children.Add(host);
        _ = LoadContractsTabAsync(person, host, pal);
    }

    private async Task LoadContractsTabAsync(OaPersonDto person, StackPanel host, ThemePalette pal)
    {
        host.Children.Clear();
        host.Children.Add(Text("正在加载劳动 / 劳务合同台账…", 12.5, false, true));

        List<EmployeeContractDto> contracts;
        try
        {
            contracts = await FetchEmployeeContractsAsync(person.Id, lifetime.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            host.Children.Clear();
            host.Children.Add(Text($"合同记录加载失败：{ex.Message}", 12.5, false, true));
            return;
        }

        if (!active || selected?.Id != person.Id || detailSection != "合同") return;

        host.Children.Clear();
        if (onboardingPreviewMode)
            host.Children.Add(MakePreviewModeBanner(pal, "当前展示本地联调合同台账，OA 后端上线 /oa-api/people/{id}/contracts 后自动切真。"));

        if (contracts.Count == 0)
        {
            var emptyStack = Stack(10);
            emptyStack.HorizontalAlignment = HorizontalAlignment.Center;
            emptyStack.Padding = new Thickness(24, 30, 24, 30);
            emptyStack.Children.Add(Text("尚未登记劳动 / 劳务合同", 14, true));
            emptyStack.Children.Add(Text("支持维护首签、续签劳动合同、劳务协议、实习协议及到期预警日期。", 12.5, false, true));
            if (Manager)
                emptyStack.Children.Add(UiHelpers.PrimaryButton("+ 登记首份合同", pal, S(12.5), () =>
                    Run(() => OpenContractDialogAsync(person, null), "正在保存合同档案…")));
            host.Children.Add(UiHelpers.Card(emptyStack, pal, new Thickness(0), 10));
            return;
        }

        foreach (var ct in contracts)
        {
            var cardBody = Stack(10);
            var head = new Grid { ColumnSpacing = 10 };
            head.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

            var left = Row(8);
            left.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(MakeSeqBadge($"第 {ct.SeqNo} 签", pal));
            left.Children.Add(Text(OnboardingCatalog.ContractTypeLabel(ct.ContractType), 14, true));
            left.Children.Add(new TextBlock
            {
                Text = Show(ct.ContractNo),
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(12),
                Foreground = UiHelpers.Brush(pal.Muted),
                VerticalAlignment = VerticalAlignment.Center,
                IsTextSelectionEnabled = true
            });
            head.Children.Add(left);

            var right = Row(8);
            right.Children.Add(UiHelpers.StatusPill(OnboardingCatalog.ContractStatusLabel(ct.Status), pal, S(11)));
            if (Manager)
            {
                var captured = ct;
                right.Children.Add(UiHelpers.GhostButton("编辑", pal, S(11.5), () =>
                    Run(() => OpenContractDialogAsync(person, captured), "正在保存合同档案…")));
            }
            Grid.SetColumn(right, 1);
            head.Children.Add(right);
            cardBody.Children.Add(head);

            var metaGrid = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
            metaGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            metaGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            metaGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            metaGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            metaGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });

            void AddMeta(int rowIdx, int colIdx, string k, string v, bool mono = false)
            {
                var box = Stack(2);
                box.Children.Add(Text(k, 11, false, true));
                box.Children.Add(new TextBlock
                {
                    Text = v,
                    FontFamily = mono ? FontCatalog.MonospaceFont : FontCatalog.Resolve(store.Settings.Font),
                    FontSize = S(12.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(pal.Fg),
                    TextWrapping = TextWrapping.Wrap
                });
                Grid.SetRow(box, rowIdx);
                Grid.SetColumn(box, colIdx);
                metaGrid.Children.Add(box);
            }

            AddMeta(0, 0, "签约主体公司", Show(ct.LegalEntity));
            AddMeta(0, 1, "合同期限", $"{Show(ct.StartDate)} 至 {(string.IsNullOrWhiteSpace(ct.EndDate) ? "无固定期限" : ct.EndDate)}", true);
            AddMeta(0, 2, "试用期截止", Show(ct.ProbationEndDate), true);
            AddMeta(1, 0, "实际签署日", Show(ct.SignedDate), true);
            AddMeta(1, 1, "归档附件", ct.AttachmentNames.Count > 0 ? string.Join("、", ct.AttachmentNames) : "未上传扫描件");
            AddMeta(1, 2, "备注", Show(ct.Remark));

            cardBody.Children.Add(metaGrid);
            host.Children.Add(UiHelpers.Card(cardBody, pal, new Thickness(16, 14, 16, 14), 10));
        }
    }

    private async Task OpenContractDialogAsync(OaPersonDto person, EmployeeContractDto? editing)
    {
        var form = Stack(12);
        var entitySelect = new ThemedSelect(this, "选择签约主体公司");
        entitySelect.SetOptions(
            OnboardingCatalog.DefaultLegalEntities.Select(x => new KeyValuePair<string, string>(x, x)),
            string.IsNullOrWhiteSpace(editing?.LegalEntity) ? OnboardingCatalog.DefaultLegalEntities[0] : editing.LegalEntity);
        var typeSelect = new ThemedSelect(this, "选择合同类型");
        typeSelect.SetOptions(
            OnboardingCatalog.ContractTypes.Select(x => new KeyValuePair<string, string>(x.Key, x.Label)),
            string.IsNullOrWhiteSpace(editing?.ContractType) ? "fixed_term" : editing.ContractType);
        form.Children.Add(TwoCol(LabeledBox("签约主体公司", entitySelect.View), LabeledBox("合同类型", typeSelect.View)));

        var noInput = MakeInput("合同编号", editing?.ContractNo ?? "", 48, "留空则自动编号");
        var statusSelect = new ThemedSelect(this, "合同状态");
        statusSelect.SetOptions(
            new KeyValuePair<string, string>[]
            {
                new("active", "生效中"),
                new("draft", "待签署"),
                new("expiring", "即将到期"),
                new("renewed", "已续签"),
                new("terminated", "已解除")
            },
            string.IsNullOrWhiteSpace(editing?.Status) ? "active" : editing.Status);
        form.Children.Add(TwoCol(noInput, LabeledBox("合同状态", statusSelect.View)));

        var startPicker = MakeDayInput("合同开始日期", string.IsNullOrWhiteSpace(editing?.StartDate) ? Today : editing.StartDate);
        var endPicker = MakeDayInput("合同结束日期（无固定期限可留空）", editing?.EndDate);
        form.Children.Add(TwoCol(startPicker, endPicker));

        var probPicker = MakeDayInput("试用期截止日（可选）", editing?.ProbationEndDate);
        var signPicker = MakeDayInput("实际签署日期", string.IsNullOrWhiteSpace(editing?.SignedDate) ? Today : editing.SignedDate);
        form.Children.Add(TwoCol(probPicker, signPicker));

        var attachInput = Field(form, "合同扫描件文件名（多个用逗号分隔）", editing != null ? string.Join(", ", editing.AttachmentNames) : "", 180);
        var remarkInput = Field(form, "备注", editing?.Remark ?? "", 160);

        bool ok = await Form(
            editing == null ? $"新增 / 续签合同 · {person.Name}" : $"编辑合同档案 · {person.Name}",
            form,
            "保存合同",
            validate: () => string.IsNullOrWhiteSpace(DayText(startPicker)) ? "请选择合同开始日期。" : null,
            onSubmit: async () =>
            {
                var payload = new EmployeeContractDto
                {
                    Id = editing?.Id ?? "",
                    UserId = person.Id,
                    SeqNo = editing?.SeqNo ?? 0,
                    ContractNo = noInput.Text.Trim(),
                    LegalEntity = entitySelect.SelectedKey,
                    ContractType = typeSelect.SelectedKey,
                    Status = statusSelect.SelectedKey,
                    StartDate = DayText(startPicker),
                    EndDate = string.IsNullOrWhiteSpace(DayText(endPicker)) ? null : DayText(endPicker),
                    ProbationEndDate = string.IsNullOrWhiteSpace(DayText(probPicker)) ? null : DayText(probPicker),
                    SignedDate = string.IsNullOrWhiteSpace(DayText(signPicker)) ? null : DayText(signPicker),
                    AttachmentNames = attachInput.Text.Split([',', '，', '、'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                    Remark = remarkInput.Text.Trim(),
                    Version = editing?.Version ?? 0
                };
                await PersistEmployeeContractAsync(person.Id, payload, lifetime.Token);
            },
            minWidth: 540);

        if (ok)
        {
            notice.Text = $"已保存 {person.Name} 的合同档案。";
            RenderDetail();
        }
    }

    // ==================== 3. 薪酬 Tab：结构化薪酬体系与历史调薪台账 ====================

    private void RenderCompensationTab(OaPersonDto person, ThemePalette pal)
    {
        var host = Stack(12);
        detail.Children.Add(host);
        _ = LoadCompensationTabAsync(person, host, pal);
    }

    private async Task LoadCompensationTabAsync(OaPersonDto person, StackPanel host, ThemePalette pal)
    {
        host.Children.Clear();
        host.Children.Add(Text("正在加载薪酬体系台账…", 12.5, false, true));

        List<EmployeeCompensationDto> items;
        try
        {
            items = await FetchEmployeeCompensationsAsync(person.Id, lifetime.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            host.Children.Clear();
            host.Children.Add(Text($"薪酬记录加载失败：{ex.Message}", 12.5, false, true));
            return;
        }

        if (!active || selected?.Id != person.Id || detailSection != "薪酬") return;

        host.Children.Clear();
        if (onboardingPreviewMode)
            host.Children.Add(MakePreviewModeBanner(pal, "当前展示本地联调薪酬台账，OA 后端上线 /oa-api/people/{id}/compensations 后自动切真。"));

        var activeComp = items.FirstOrDefault(x => x.Status == "active") ?? items.FirstOrDefault();
        if (activeComp == null)
        {
            var emptyStack = Stack(10);
            emptyStack.HorizontalAlignment = HorizontalAlignment.Center;
            emptyStack.Padding = new Thickness(24, 30, 24, 30);
            emptyStack.Children.Add(Text("尚未配置员工薪酬方案", 14, true));
            emptyStack.Children.Add(Text("支持固定月薪、运营底薪+店铺提成、设计底薪+计件、实习日薪及社保公积金基数。", 12.5, false, true));
            if (Manager)
                emptyStack.Children.Add(UiHelpers.PrimaryButton("+ 配置初始定薪", pal, S(12.5), () =>
                    Run(() => OpenCompensationDialogAsync(person, null), "正在保存薪酬方案…")));
            host.Children.Add(UiHelpers.Card(emptyStack, pal, new Thickness(0), 10));
            return;
        }

        // 顶部隐私控制条
        var maskBar = new Grid { ColumnSpacing = 8 };
        maskBar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        maskBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var titleLeft = Row(8);
        titleLeft.VerticalAlignment = VerticalAlignment.Center;
        titleLeft.Children.Add(Eyebrow("当前生效薪酬方案"));
        titleLeft.Children.Add(UiHelpers.StatusPill(OnboardingCatalog.PayModeLabel(activeComp.PayMode), pal, S(10.5)));
        maskBar.Children.Add(titleLeft);

        var maskToggle = UiHelpers.GhostButton(revealEmployeeSalary ? "隐藏金额" : "显示明文金额", pal, S(11.5), () =>
        {
            revealEmployeeSalary = !revealEmployeeSalary;
            _ = LoadCompensationTabAsync(person, host, pal);
        });
        Grid.SetColumn(maskToggle, 1);
        maskBar.Children.Add(maskToggle);
        host.Children.Add(maskBar);

        bool masked = !revealEmployeeSalary;

        // 核心月包对比卡
        var heroGrid = new Grid { ColumnSpacing = 12 };
        heroGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        heroGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        heroGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });

        void AddMetricCard(int col, string label, string value, string sub, bool highlight = false)
        {
            var box = Stack(4);
            box.Children.Add(Text(label, 11.5, false, true));
            box.Children.Add(new TextBlock
            {
                Text = value,
                FontFamily = FontCatalog.MonospaceFont,
                FontSize = S(20),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(highlight ? pal.AccentFg : pal.Fg)
            });
            box.Children.Add(Text(sub, 11, false, true));
            var b = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(14, 12, 14, 12),
                Background = highlight ? UiHelpers.Brush(pal.AccentSoft) : (pal.IsDark ? UiHelpers.Brush(12, 255, 255, 255) : UiHelpers.Brush(8, 0, 0, 0)),
                BorderBrush = UiHelpers.Brush(highlight ? pal.AccentLine : pal.Line),
                BorderThickness = new Thickness(1),
                Child = box
            };
            Grid.SetColumn(b, col);
            heroGrid.Children.Add(b);
        }

        AddMetricCard(0, "转正期月度总包", OnboardingCatalog.FormatCentsShort(activeComp.RegularTotalCents, masked), $"底薪 {OnboardingCatalog.FormatCentsShort(activeComp.RegularBaseCents, masked)}", true);
        AddMetricCard(1, "试用期月度总包", OnboardingCatalog.FormatCentsShort(activeComp.ProbationTotalCents, masked), $"试用底薪 {OnboardingCatalog.FormatCentsShort(activeComp.ProbationBaseCents, masked)}");
        AddMetricCard(2, "社保 / 公积金基数", OnboardingCatalog.FormatCentsShort(activeComp.SocialSecurityBaseCents, masked), $"公积金 {OnboardingCatalog.FormatCentsShort(activeComp.HousingFundBaseCents, masked)} · {activeComp.HousingFundRateBp / 100.0:0.##}%");
        host.Children.Add(heroGrid);

        // 结构明细卡
        var detailRows = Stack(0);
        var breakdown = new (string K, string V)[]
        {
            ("生效日期", activeComp.EffectiveDate),
            ("岗位津贴", OnboardingCatalog.FormatCentsShort(activeComp.PositionAllowanceCents, masked)),
            ("绩效考核基数", OnboardingCatalog.FormatCentsShort(activeComp.PerformanceTargetCents, masked)),
            ("交通 / 餐补", OnboardingCatalog.FormatCentsShort(activeComp.MealTransportCents, masked)),
            ("浮动提成 / 计件规则", Show(activeComp.VariableRule)),
            ("调薪说明", Show(activeComp.Note))
        };
        for (int i = 0; i < breakdown.Length; i++)
        {
            var g = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 9, 16, 9) };
            g.ColumnDefinitions.Add(new() { Width = new(132) });
            g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            g.Children.Add(Text(breakdown[i].K, 12, false, true));
            var vTb = Text(breakdown[i].V, 13, i < 4);
            Grid.SetColumn(vTb, 1);
            g.Children.Add(vTb);
            detailRows.Children.Add(new Border
            {
                BorderBrush = UiHelpers.Brush(pal.Line),
                BorderThickness = new Thickness(0, 0, 0, i < breakdown.Length - 1 ? 1 : 0),
                Child = g
            });
        }
        host.Children.Add(UiHelpers.Card(detailRows, pal, new Thickness(0), 10));

        // 历史台账
        if (items.Count > 1)
        {
            var histSection = Stack(8);
            histSection.Children.Add(Eyebrow($"薪酬调整历史（{items.Count}）"));
            var list = Stack(0);
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
                row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

                var l = Stack(2);
                var topLine = Row(8);
                topLine.Children.Add(new TextBlock
                {
                    Text = item.EffectiveDate,
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(12),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(pal.Fg)
                });
                topLine.Children.Add(UiHelpers.StatusPill(item.Status == "active" ? "生效中" : "历史方案", pal, S(10)));
                topLine.Children.Add(Text(OnboardingCatalog.PayModeLabel(item.PayMode), 12, false, true));
                l.Children.Add(topLine);
                if (!string.IsNullOrWhiteSpace(item.Note))
                    l.Children.Add(Text(item.Note, 12, false, true));
                row.Children.Add(l);

                var amt = new TextBlock
                {
                    Text = OnboardingCatalog.FormatCentsShort(item.RegularTotalCents, masked),
                    FontFamily = FontCatalog.MonospaceFont,
                    FontSize = S(13.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(item.Status == "active" ? pal.AccentFg : pal.Muted),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(amt, 1);
                row.Children.Add(amt);

                list.Children.Add(new Border
                {
                    BorderBrush = UiHelpers.Brush(pal.Line),
                    BorderThickness = new Thickness(0, 0, 0, i < items.Count - 1 ? 1 : 0),
                    Child = row
                });
            }
            histSection.Children.Add(UiHelpers.Card(list, pal, new Thickness(0), 10));
            host.Children.Add(histSection);
        }
    }

    private async Task OpenCompensationDialogAsync(OaPersonDto person, EmployeeCompensationDto? latest)
    {
        var form = Stack(12);
        var modeSelect = new ThemedSelect(this, "选择薪酬模式");
        modeSelect.SetOptions(
            OnboardingCatalog.PayModes.Select(x => new KeyValuePair<string, string>(x.Key, x.Label)),
            latest?.PayMode ?? "monthly");
        var effPicker = MakeDayInput("生效日期", Today);
        form.Children.Add(TwoCol(LabeledBox("薪酬模式", modeSelect.View), effPicker));

        static string YuanText(long cents) => cents > 0 ? (cents / 100m).ToString("0.##", CultureInfo.InvariantCulture) : "";

        var probBase = MakeInput("试用期基本薪资（元）", YuanText(latest?.ProbationBaseCents ?? 0), 16, "如 8000");
        var regBase = MakeInput("转正基本薪资（元）", YuanText(latest?.RegularBaseCents ?? 0), 16, "如 9500");
        form.Children.Add(TwoCol(probBase, regBase));

        var allowance = MakeInput("岗位津贴（元）", YuanText(latest?.PositionAllowanceCents ?? 0), 16, "如 1000");
        var perf = MakeInput("绩效考核基数（元）", YuanText(latest?.PerformanceTargetCents ?? 0), 16, "如 2000");
        form.Children.Add(TwoCol(allowance, perf));

        var meal = MakeInput("交通 / 餐补（元）", YuanText(latest?.MealTransportCents ?? 0), 16, "如 500");
        var ssBase = MakeInput("社保缴纳基数（元）", YuanText(latest?.SocialSecurityBaseCents ?? 550_000), 16, "如 5500");
        form.Children.Add(TwoCol(meal, ssBase));

        var hfBase = MakeInput("公积金基数（元）", YuanText(latest?.HousingFundBaseCents ?? 550_000), 16, "如 5500");
        var hfRate = MakeInput("公积金比例（%）", ((latest?.HousingFundRateBp ?? 500) / 100.0).ToString("0.##", CultureInfo.InvariantCulture), 8, "如 5");
        form.Children.Add(TwoCol(hfBase, hfRate));

        var liveSummary = new TextBlock
        {
            FontFamily = FontCatalog.MonospaceFont,
            FontSize = S(12.5),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(P.AccentFg)
        };
        void RefreshTotal()
        {
            var pb = ParseYuanToCents(probBase.Text);
            var rb = ParseYuanToCents(regBase.Text);
            var al = ParseYuanToCents(allowance.Text);
            var pf = ParseYuanToCents(perf.Text);
            var ml = ParseYuanToCents(meal.Text);
            liveSummary.Text = $"实时测算：试用期月总包 {OnboardingCatalog.FormatCentsShort(pb + al + pf + ml)}  ·  转正期月总包 {OnboardingCatalog.FormatCentsShort(rb + al + pf + ml)}";
        }
        foreach (var box in new[] { probBase, regBase, allowance, perf, meal })
            box.TextChanged += (_, _) => RefreshTotal();
        RefreshTotal();
        form.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Background = UiHelpers.Brush(P.AccentSoft),
            BorderBrush = UiHelpers.Brush(P.AccentLine),
            BorderThickness = new Thickness(1),
            Child = liveSummary
        });

        var ruleInput = Field(form, "浮动提成 / 计件规则说明（可选）", latest?.VariableRule ?? "", 220);
        var noteInput = Field(form, "定薪 / 调薪原因说明", latest == null ? "入职定薪" : "薪酬调整", 160);

        bool ok = await Form(
            $"定薪 / 调薪 · {person.Name}",
            form,
            "保存薪酬方案",
            validate: () =>
            {
                if (string.IsNullOrWhiteSpace(DayText(effPicker))) return "请选择生效日期。";
                if (ParseYuanToCents(regBase.Text) <= 0) return "请输入大于 0 的转正基本薪资。";
                return null;
            },
            onSubmit: async () =>
            {
                double.TryParse(hfRate.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ratePct);
                var dto = new EmployeeCompensationDto
                {
                    UserId = person.Id,
                    EffectiveDate = DayText(effPicker),
                    SourceType = latest == null ? "onboarding" : "adjustment",
                    PayMode = modeSelect.SelectedKey,
                    ProbationBaseCents = ParseYuanToCents(probBase.Text),
                    RegularBaseCents = ParseYuanToCents(regBase.Text),
                    PositionAllowanceCents = ParseYuanToCents(allowance.Text),
                    PerformanceTargetCents = ParseYuanToCents(perf.Text),
                    MealTransportCents = ParseYuanToCents(meal.Text),
                    SocialSecurityBaseCents = ParseYuanToCents(ssBase.Text),
                    HousingFundBaseCents = ParseYuanToCents(hfBase.Text),
                    HousingFundRateBp = (int)Math.Round(Math.Clamp(ratePct, 0, 24) * 100),
                    VariableRule = ruleInput.Text.Trim(),
                    Note = noteInput.Text.Trim()
                };
                await PersistEmployeeCompensationAsync(person.Id, dto, lifetime.Token);
            },
            minWidth: 540);

        if (ok)
        {
            notice.Text = $"已保存 {person.Name} 的最新薪酬方案。";
            RenderDetail();
        }
    }

    // ==================== 公共 UI 辅助 ====================

    private static long ParseYuanToCents(string? raw)
    {
        var s = (raw ?? "").Replace(",", "").Replace("¥", "").Trim();
        return decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var yuan) && yuan > 0
            ? (long)Math.Round(yuan * 100m, MidpointRounding.AwayFromZero)
            : 0L;
    }

    private StackPanel LabeledBox(string label, FrameworkElement control)
    {
        var s = Stack(5);
        s.Children.Add(Text(label, 12.5, false, false));
        s.Children.Add(control);
        return s;
    }

    private Border MakeSeqBadge(string text, ThemePalette pal) => new()
    {
        CornerRadius = new CornerRadius(5),
        Padding = new Thickness(7, 2, 7, 2),
        Background = UiHelpers.Brush(pal.AccentSoft),
        BorderBrush = UiHelpers.Brush(pal.AccentLine),
        BorderThickness = new Thickness(1),
        Child = new TextBlock
        {
            Text = text,
            FontSize = S(11),
            FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(pal.AccentFg)
        }
    };

    private Border MakePreviewModePill(ThemePalette pal)
    {
        var pill = new Border
        {
            CornerRadius = new CornerRadius(99),
            Padding = new Thickness(8, 2, 8, 2),
            Background = pal.IsDark ? UiHelpers.Brush(32, pal.Gold.R, pal.Gold.G, pal.Gold.B) : UiHelpers.Brush(24, pal.Gold.R, pal.Gold.G, pal.Gold.B),
            BorderBrush = UiHelpers.Brush(pal.IsDark ? (byte)96 : (byte)80, pal.Gold.R, pal.Gold.G, pal.Gold.B),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "前端联调预览",
                FontSize = S(10.5),
                FontWeight = FontWeights.SemiBold,
                Foreground = UiHelpers.Brush(pal.Gold)
            }
        };
        ToolTipService.SetToolTip(pill, "OA 后端尚未部署 /oa-api/onboarding/* 与扩展档案接口，当前使用本地沙盒持久化；后端上线后将自动切换为线上真实数据。");
        return pill;
    }

    private Border MakePreviewModeBanner(ThemePalette pal, string message) => new()
    {
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12, 8, 12, 8),
        Background = pal.IsDark ? UiHelpers.Brush(22, pal.Gold.R, pal.Gold.G, pal.Gold.B) : UiHelpers.Brush(18, pal.Gold.R, pal.Gold.G, pal.Gold.B),
        BorderBrush = UiHelpers.Brush(pal.IsDark ? (byte)78 : (byte)64, pal.Gold.R, pal.Gold.G, pal.Gold.B),
        BorderThickness = new Thickness(1),
        Child = Text(message, 12, false, false)
    };
}
