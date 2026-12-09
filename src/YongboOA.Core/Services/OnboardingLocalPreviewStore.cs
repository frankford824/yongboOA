using System.Security.Cryptography;
using System.Text.Json;
using YongboOA.Core.Api;

namespace YongboOA.Core.Services;

/// <summary>
/// 员工入职体系本地联调沙盒存储（仅当 OA 后端 /oa-api/onboarding/* 返回 404/501 未上线时自动激活）。
/// 一旦 OA 后端完成接口部署，客户端将直接走线上真实数据，零改动切换。
/// </summary>
public sealed class OnboardingLocalPreviewStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private sealed class Snapshot
    {
        public List<OnboardingCaseDto> Cases { get; set; } = [];
        public List<AccountProvisionPresetDto> Presets { get; set; } = [];
        public Dictionary<long, EmployeeArchiveDto> Archives { get; set; } = [];
        public Dictionary<long, List<EmployeeContractDto>> Contracts { get; set; } = [];
        public Dictionary<long, List<EmployeeCompensationDto>> Compensations { get; set; } = [];
        public int NextEmpNo { get; set; } = 1088;
        public long NextUserId { get; set; } = 9001;
    }

    private readonly string _filePath;
    private readonly object _gate = new();
    private Snapshot? _data;

    public OnboardingLocalPreviewStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? AppPaths.OnboardingPreviewFile : filePath;
    }

    public static bool IsBackendNotImplemented(Exception ex)
    {
        if (ex is YongboApiException apiEx)
            return (int)apiEx.StatusCode is 404 or 405 or 501;
        return false;
    }

    private Snapshot EnsureLoaded()
    {
        if (_data != null) return _data;
        try
        {
            if (File.Exists(_filePath))
            {
                var parsed = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(_filePath), JsonOptions);
                if (parsed is { Cases.Count: > 0 })
                {
                    _data = parsed;
                    return _data;
                }
            }
        }
        catch { /* 损坏时回退至默认种子数据 */ }

        _data = CreateSeedSnapshot();
        SaveLocked();
        return _data;
    }

    private void SaveLocked()
    {
        if (_data == null) return;
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(_data, JsonOptions));
        }
        catch { /* 沙盒落盘失败不影响交互 */ }
    }

    private static T Clone<T>(T source)
        => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(source, JsonOptions), JsonOptions)!;

    private static string Today => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd");
    private static string NowText => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm");

    // ==================== 入职办理单 CRUD & 状态机 ====================

    public OnboardingCasesPageDto ListCases(string? status = null, string? q = null)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["all"] = snap.Cases.Count,
                [OnboardingStatus.Draft] = snap.Cases.Count(x => x.Status == OnboardingStatus.Draft),
                [OnboardingStatus.PendingApproval] = snap.Cases.Count(x => x.Status == OnboardingStatus.PendingApproval),
                [OnboardingStatus.PreOnboarding] = snap.Cases.Count(x => x.Status == OnboardingStatus.PreOnboarding),
                [OnboardingStatus.Provisioning] = snap.Cases.Count(x => x.Status == OnboardingStatus.Provisioning),
                [OnboardingStatus.Completed] = snap.Cases.Count(x => x.Status == OnboardingStatus.Completed),
                [OnboardingStatus.Cancelled] = snap.Cases.Count(x => x.Status is OnboardingStatus.Cancelled or OnboardingStatus.Rejected)
            };

            IEnumerable<OnboardingCaseDto> query = snap.Cases;
            if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(status, OnboardingStatus.Cancelled, StringComparison.OrdinalIgnoreCase))
                    query = query.Where(x => x.Status is OnboardingStatus.Cancelled or OnboardingStatus.Rejected);
                else
                    query = query.Where(x => string.Equals(x.Status, status, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                query = query.Where(x =>
                    x.CandidateName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || x.CaseNo.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || x.Mobile.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || x.JobTitle.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || x.DepartmentName.Contains(term, StringComparison.OrdinalIgnoreCase));
            }

            var items = query
                .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
                .Select(Clone)
                .ToList();

            return new OnboardingCasesPageDto { Items = items, Total = items.Count, Counts = counts };
        }
    }

    public OnboardingCaseDto? GetCase(string caseId)
    {
        lock (_gate)
        {
            var found = EnsureLoaded().Cases.FirstOrDefault(x => x.Id == caseId);
            return found == null ? null : Clone(found);
        }
    }

    public OnboardingCaseDto CreateCase(CreateOnboardingCaseRequestDto req, string actorName)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var id = $"ob-{Guid.NewGuid():N}"[..12];
            var seq = snap.Cases.Count + 1;
            var caseNo = $"RZ-{Today.Replace("-", "")}-{seq:000}";
            var item = new OnboardingCaseDto
            {
                Id = id,
                CaseNo = caseNo,
                Status = req.SubmitImmediately ? OnboardingStatus.PendingApproval : OnboardingStatus.Draft,
                CandidateName = req.CandidateName.Trim(),
                Mobile = req.Mobile.Trim(),
                Email = req.Email?.Trim(),
                DepartmentId = req.DepartmentId,
                DepartmentName = string.IsNullOrWhiteSpace(req.DepartmentName) ? "运营中心" : req.DepartmentName.Trim(),
                TeamId = req.TeamId,
                TeamName = string.IsNullOrWhiteSpace(req.TeamName) ? "默认小组" : req.TeamName.Trim(),
                ManagerId = req.ManagerId,
                ManagerName = string.IsNullOrWhiteSpace(req.ManagerName) ? actorName : req.ManagerName.Trim(),
                JobTitle = req.JobTitle.Trim(),
                JobLevel = req.JobLevel?.Trim(),
                EmploymentType = string.IsNullOrWhiteSpace(req.EmploymentType) ? "full_time" : req.EmploymentType,
                CostCenter = req.CostCenter?.Trim(),
                PlannedJoinDate = string.IsNullOrWhiteSpace(req.PlannedJoinDate) ? Today : req.PlannedJoinDate.Trim(),
                ProbationMonths = Math.Clamp(req.ProbationMonths, 0, 12),
                AccountProvisionMode = string.IsNullOrWhiteSpace(req.AccountProvisionMode) ? "auto" : req.AccountProvisionMode,
                PresetRoles = req.PresetRoles.Count > 0 ? [.. req.PresetRoles] : ["member"],
                PresetShopIds = [.. req.PresetShopIds],
                OfferSalary = Clone(req.OfferSalary),
                Archive = new EmployeeArchiveDto
                {
                    OnboardingCaseId = id,
                    Documents = BuildDefaultDocuments()
                },
                Checklists = BuildDefaultChecklists(),
                ApprovalSteps = BuildApprovalSteps(req.ManagerId, string.IsNullOrWhiteSpace(req.ManagerName) ? actorName : req.ManagerName, req.OfferSalary.RegularTotalCents, req.SubmitImmediately),
                CreatedByName = actorName,
                CreatedAt = NowText,
                UpdatedAt = NowText,
                Remark = req.Remark?.Trim(),
                Version = 1
            };

            snap.Cases.Insert(0, item);
            SaveLocked();
            return Clone(item);
        }
    }

    public OnboardingCaseDto SubmitCase(string caseId)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var c = snap.Cases.FirstOrDefault(x => x.Id == caseId) ?? throw new InvalidOperationException("未找到该入职单。");
            c.Status = OnboardingStatus.PendingApproval;
            if (c.ApprovalSteps.Count > 0)
            {
                c.ApprovalSteps[0].Status = "pending";
                for (int i = 1; i < c.ApprovalSteps.Count; i++) c.ApprovalSteps[i].Status = "waiting";
            }
            c.Version++;
            c.UpdatedAt = NowText;
            SaveLocked();
            return Clone(c);
        }
    }

    public OnboardingCaseDto DecideCase(string caseId, string action, string? comment, string actorName)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var c = snap.Cases.FirstOrDefault(x => x.Id == caseId) ?? throw new InvalidOperationException("未找到该入职单。");
            var current = c.ApprovalSteps.FirstOrDefault(s => s.Status == "pending")
                ?? c.ApprovalSteps.FirstOrDefault(s => s.Status == "waiting");

            if (string.Equals(action, "approve", StringComparison.OrdinalIgnoreCase))
            {
                if (current != null)
                {
                    current.Status = "approved";
                    current.Comment = string.IsNullOrWhiteSpace(comment) ? "同意入职" : comment.Trim();
                    current.DecidedAt = NowText;
                    if (string.IsNullOrWhiteSpace(current.ApproverName)) current.ApproverName = actorName;
                }
                var next = c.ApprovalSteps.FirstOrDefault(s => s.Status == "waiting");
                if (next != null)
                {
                    next.Status = "pending";
                }
                else
                {
                    c.Status = OnboardingStatus.PreOnboarding;
                }
            }
            else if (string.Equals(action, "return", StringComparison.OrdinalIgnoreCase))
            {
                if (current != null)
                {
                    current.Status = "returned";
                    current.Comment = string.IsNullOrWhiteSpace(comment) ? "退回补充资料" : comment.Trim();
                    current.DecidedAt = NowText;
                }
                c.Status = OnboardingStatus.Draft;
            }
            else
            {
                if (current != null)
                {
                    current.Status = "rejected";
                    current.Comment = string.IsNullOrWhiteSpace(comment) ? "审批未通过" : comment.Trim();
                    current.DecidedAt = NowText;
                }
                c.Status = OnboardingStatus.Rejected;
            }

            c.Version++;
            c.UpdatedAt = NowText;
            SaveLocked();
            return Clone(c);
        }
    }

    public OnboardingCaseDto ConfirmArrival(string caseId, string actualJoinDate)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var c = snap.Cases.FirstOrDefault(x => x.Id == caseId) ?? throw new InvalidOperationException("未找到该入职单。");
            c.ActualJoinDate = string.IsNullOrWhiteSpace(actualJoinDate) ? Today : actualJoinDate.Trim();
            c.Status = OnboardingStatus.Provisioning;
            c.Version++;
            c.UpdatedAt = NowText;
            SaveLocked();
            return Clone(c);
        }
    }

    public OnboardingCaseDto CancelCase(string caseId, string reason)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var c = snap.Cases.FirstOrDefault(x => x.Id == caseId) ?? throw new InvalidOperationException("未找到该入职单。");
            c.Status = OnboardingStatus.Cancelled;
            c.Remark = string.IsNullOrWhiteSpace(reason) ? c.Remark : $"取消原因：{reason.Trim()}";
            c.Version++;
            c.UpdatedAt = NowText;
            SaveLocked();
            return Clone(c);
        }
    }

    public OnboardingCaseDto SaveCaseDetails(OnboardingCaseDto updated, string? markChecklistKey, string actorName)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var idx = snap.Cases.FindIndex(x => x.Id == updated.Id);
            if (idx < 0) throw new InvalidOperationException("未找到该入职单。");

            var copy = Clone(updated);
            if (!string.IsNullOrWhiteSpace(copy.Archive.IdNumber))
                copy.Archive.IdNumberMasked = OnboardingCatalog.MaskIdCard(copy.Archive.IdNumber);
            if (!string.IsNullOrWhiteSpace(copy.Archive.BankAccount))
                copy.Archive.BankAccountMasked = OnboardingCatalog.MaskBankAccount(copy.Archive.BankAccount);

            if (!string.IsNullOrWhiteSpace(markChecklistKey))
            {
                var item = copy.Checklists.FirstOrDefault(x => x.ItemKey == markChecklistKey);
                if (item != null)
                {
                    item.Status = "done";
                    item.CompletedBy = actorName;
                    item.CompletedAt = NowText;
                }
            }

            copy.Version++;
            copy.UpdatedAt = NowText;
            snap.Cases[idx] = copy;
            SaveLocked();
            return Clone(copy);
        }
    }

    public AccountProvisionPreviewDto PreviewAccountProvision(string caseId)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var c = snap.Cases.FirstOrDefault(x => x.Id == caseId) ?? throw new InvalidOperationException("未找到该入职单。");
            var preset = snap.Presets.FirstOrDefault(p =>
                p.Enabled && (
                    c.JobTitle.Contains(p.JobTitlePattern, StringComparison.OrdinalIgnoreCase)
                    || c.DepartmentName.Contains(p.DepartmentName, StringComparison.OrdinalIgnoreCase)));

            var empNo = snap.NextEmpNo;
            var username = BuildSuggestedUsername(c.CandidateName, empNo);
            return new AccountProvisionPreviewDto
            {
                SuggestedUsername = username,
                SuggestedEmployeeNo = empNo,
                SuggestedPassword = GenerateStrongPassword(),
                MatchedPresetId = preset?.Id,
                MatchedPresetName = preset?.Name ?? "通用成员默认装配包",
                RecommendedRoles = preset is { DefaultRoles.Count: > 0 } ? [.. preset.DefaultRoles] : [.. c.PresetRoles],
                RecommendedImGroups = preset is { DefaultImGroups.Count: > 0 } ? [.. preset.DefaultImGroups] : ["永箔全体群", $"{c.DepartmentName}工作群"]
            };
        }
    }

    public AccountProvisionResultDto ProvisionAccount(string caseId, AccountProvisionRequestDto req, string actorName)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var c = snap.Cases.FirstOrDefault(x => x.Id == caseId) ?? throw new InvalidOperationException("未找到该入职单。");

            if (string.Equals(req.Mode, "skip", StringComparison.OrdinalIgnoreCase))
            {
                c.AccountProvisionMode = "skip";
                var skipItem = c.Checklists.FirstOrDefault(x => x.ItemKey == "account");
                if (skipItem != null)
                {
                    skipItem.Status = "waived";
                    skipItem.Note = "暂不开通工作台账号";
                    skipItem.CompletedBy = actorName;
                    skipItem.CompletedAt = NowText;
                }
                c.UpdatedAt = NowText;
                SaveLocked();
                return new AccountProvisionResultDto
                {
                    Mode = "skip",
                    Username = "（暂不开通）",
                    ProvisionedBy = actorName,
                    ProvisionedAt = NowText
                };
            }

            var preview = PreviewAccountProvision(caseId);
            var empNo = req.EmployeeNo is > 0 ? req.EmployeeNo.Value : preview.SuggestedEmployeeNo;
            var username = !string.IsNullOrWhiteSpace(req.Username) ? req.Username.Trim() : preview.SuggestedUsername;
            var password = !string.IsNullOrWhiteSpace(req.InitialPassword) ? req.InitialPassword.Trim() : preview.SuggestedPassword;
            var userId = req.ReactivateUserId is > 0 ? req.ReactivateUserId.Value : snap.NextUserId++;
            if (empNo >= snap.NextEmpNo) snap.NextEmpNo = empNo + 1;

            var res = new AccountProvisionResultDto
            {
                Mode = req.Mode,
                UserId = userId,
                Username = username,
                EmployeeNo = empNo,
                OneTimePassword = password,
                AssignedRoles = req.Roles.Count > 0 ? [.. req.Roles] : preview.RecommendedRoles,
                AssignedShopIds = [.. req.ShopIds],
                AssignedImGroups = req.ImGroups.Count > 0 ? [.. req.ImGroups] : preview.RecommendedImGroups,
                ProvisionedBy = actorName,
                ProvisionedAt = NowText
            };

            c.AccountProvisionMode = req.Mode;
            c.ProvisionResult = res;
            c.CreatedUserId = userId;
            var accItem = c.Checklists.FirstOrDefault(x => x.ItemKey == "account");
            if (accItem != null)
            {
                accItem.Status = "done";
                accItem.Note = $"账号 {username}（工号 {empNo}）已开通";
                accItem.CompletedBy = actorName;
                accItem.CompletedAt = NowText;
            }

            // 同步落入员工档案/合同/薪酬台账，便于花名册联动查看
            snap.Archives[userId] = Clone(c.Archive);
            snap.Archives[userId].UserId = userId;
            if (c.Contract != null)
            {
                var contractCopy = Clone(c.Contract);
                contractCopy.UserId = userId;
                contractCopy.Status = "active";
                snap.Contracts[userId] = [contractCopy];
            }
            snap.Compensations[userId] =
            [
                new EmployeeCompensationDto
                {
                    Id = $"cmp-{Guid.NewGuid():N}"[..12],
                    UserId = userId,
                    EffectiveDate = c.ActualJoinDate ?? c.PlannedJoinDate,
                    SourceType = "onboarding",
                    SourceRefId = c.CaseNo,
                    PayMode = c.OfferSalary.PayMode,
                    ProbationBaseCents = c.OfferSalary.ProbationBaseCents,
                    RegularBaseCents = c.OfferSalary.RegularBaseCents,
                    PositionAllowanceCents = c.OfferSalary.PositionAllowanceCents,
                    PerformanceTargetCents = c.OfferSalary.PerformanceTargetCents,
                    MealTransportCents = c.OfferSalary.MealTransportCents,
                    SocialSecurityBaseCents = c.OfferSalary.SocialSecurityBaseCents,
                    HousingFundBaseCents = c.OfferSalary.HousingFundBaseCents,
                    HousingFundRateBp = c.OfferSalary.HousingFundRateBp,
                    VariableRule = c.OfferSalary.VariableRule,
                    Status = "active",
                    Note = $"由入职单 {c.CaseNo} 自动定薪归档",
                    OperatorName = actorName
                }
            ];

            c.Version++;
            c.UpdatedAt = NowText;
            SaveLocked();
            return Clone(res);
        }
    }

    public OnboardingCaseDto CompleteCase(string caseId, string actorName)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var c = snap.Cases.FirstOrDefault(x => x.Id == caseId) ?? throw new InvalidOperationException("未找到该入职单。");
            c.Status = OnboardingStatus.Completed;
            c.ActualJoinDate ??= Today;
            foreach (var item in c.Checklists.Where(x => x.Status == "pending"))
            {
                item.Status = "done";
                item.CompletedBy = actorName;
                item.CompletedAt = NowText;
            }
            c.Version++;
            c.UpdatedAt = NowText;
            SaveLocked();
            return Clone(c);
        }
    }

    // ==================== 在职员工扩展档案 / 合同 / 薪酬台账 ====================

    public EmployeeArchiveDto GetEmployeeArchive(long userId)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            if (!snap.Archives.TryGetValue(userId, out var found))
            {
                found = new EmployeeArchiveDto
                {
                    UserId = userId,
                    IdType = "身份证",
                    SocialSecurityCity = "杭州",
                    HousingFundCity = "杭州",
                    Documents = BuildDefaultDocuments()
                };
                snap.Archives[userId] = found;
                SaveLocked();
            }
            return Clone(found);
        }
    }

    public EmployeeArchiveDto SaveEmployeeArchive(long userId, EmployeeArchiveDto archive)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var copy = Clone(archive);
            copy.UserId = userId;
            if (!string.IsNullOrWhiteSpace(copy.IdNumber))
                copy.IdNumberMasked = OnboardingCatalog.MaskIdCard(copy.IdNumber);
            if (!string.IsNullOrWhiteSpace(copy.BankAccount))
                copy.BankAccountMasked = OnboardingCatalog.MaskBankAccount(copy.BankAccount);
            copy.Version++;
            snap.Archives[userId] = copy;
            SaveLocked();
            return Clone(copy);
        }
    }

    public List<EmployeeContractDto> ListEmployeeContracts(long userId)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            return snap.Contracts.TryGetValue(userId, out var list)
                ? list.OrderByDescending(x => x.SeqNo).Select(Clone).ToList()
                : [];
        }
    }

    public EmployeeContractDto SaveEmployeeContract(long userId, EmployeeContractDto contract)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            if (!snap.Contracts.TryGetValue(userId, out var list))
            {
                list = [];
                snap.Contracts[userId] = list;
            }
            var copy = Clone(contract);
            copy.UserId = userId;
            if (string.IsNullOrWhiteSpace(copy.Id))
            {
                copy.Id = $"ct-{Guid.NewGuid():N}"[..12];
                copy.SeqNo = list.Count + 1;
                if (string.IsNullOrWhiteSpace(copy.ContractNo))
                    copy.ContractNo = $"YB-HT-{Today[..4]}-{userId:000}-{copy.SeqNo:00}";
                copy.Version = 1;
                list.Add(copy);
            }
            else
            {
                var idx = list.FindIndex(x => x.Id == copy.Id);
                copy.Version++;
                if (idx >= 0) list[idx] = copy; else list.Add(copy);
            }
            SaveLocked();
            return Clone(copy);
        }
    }

    public List<EmployeeCompensationDto> ListEmployeeCompensations(long userId)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            return snap.Compensations.TryGetValue(userId, out var list)
                ? list.OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.Id).Select(Clone).ToList()
                : [];
        }
    }

    public EmployeeCompensationDto SaveEmployeeCompensation(long userId, EmployeeCompensationDto compensation, string actorName)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            if (!snap.Compensations.TryGetValue(userId, out var list))
            {
                list = [];
                snap.Compensations[userId] = list;
            }
            foreach (var old in list.Where(x => x.Status == "active"))
            {
                old.Status = "superseded";
                old.EndDate ??= compensation.EffectiveDate;
            }
            var copy = Clone(compensation);
            copy.Id = $"cmp-{Guid.NewGuid():N}"[..12];
            copy.UserId = userId;
            copy.Status = "active";
            copy.OperatorName = actorName;
            list.Insert(0, copy);
            SaveLocked();
            return Clone(copy);
        }
    }

    // ==================== 岗位权限装配包 ====================

    public List<AccountProvisionPresetDto> ListProvisionPresets()
    {
        lock (_gate) return EnsureLoaded().Presets.Select(Clone).ToList();
    }

    public AccountProvisionPresetDto SaveProvisionPreset(AccountProvisionPresetDto preset)
    {
        lock (_gate)
        {
            var snap = EnsureLoaded();
            var copy = Clone(preset);
            if (string.IsNullOrWhiteSpace(copy.Id))
            {
                copy.Id = $"preset-{Guid.NewGuid():N}"[..12];
                snap.Presets.Add(copy);
            }
            else
            {
                var idx = snap.Presets.FindIndex(x => x.Id == copy.Id);
                if (idx >= 0) snap.Presets[idx] = copy; else snap.Presets.Add(copy);
            }
            SaveLocked();
            return Clone(copy);
        }
    }

    // ==================== 工具与默认演示种子 ====================

    public static string BuildSuggestedUsername(string name, int empNo)
    {
        var ascii = new string((name ?? "").Where(ch => ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9')).ToArray()).ToLowerInvariant();
        if (ascii.Length >= 3) return ascii;
        return $"yb{empNo}";
    }

    public static string GenerateStrongPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnpqrstuvwxyz";
        const string digits = "23456789";
        Span<char> chars = stackalloc char[10];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        for (int i = 2; i < 6; i++) chars[i] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        for (int i = 6; i < 9; i++) chars[i] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[9] = '@';
        return new string(chars);
    }

    private static List<OnboardingChecklistItemDto> BuildDefaultChecklists() =>
    [
        new() { ItemKey = "profile", Label = "员工档案与入职材料", Status = "pending", OwnerRole = "HR" },
        new() { ItemKey = "contract", Label = "劳动 / 劳务合同签署", Status = "pending", OwnerRole = "HR" },
        new() { ItemKey = "compensation", Label = "薪酬方案定薪入账", Status = "pending", OwnerRole = "HR / 财务" },
        new() { ItemKey = "account", Label = "运营工作台账号与权限", Status = "pending", OwnerRole = "管理员 / IT" }
    ];

    private static List<EmployeeDocumentDto> BuildDefaultDocuments()
        => OnboardingCatalog.StandardDocuments
            .Select(d => new EmployeeDocumentDto
            {
                Id = $"doc-{d.Key}",
                DocType = d.Key,
                Label = d.Label,
                Status = "pending"
            })
            .ToList();

    private static List<OnboardingApprovalStepDto> BuildApprovalSteps(long managerId, string managerName, long regularTotalCents, bool submitted)
    {
        var steps = new List<OnboardingApprovalStepDto>
        {
            new()
            {
                StepNo = 1,
                NodeName = "用人部门主管审批",
                ApproverId = managerId,
                ApproverName = managerName,
                ApproverRole = "部门负责人",
                Status = submitted ? "pending" : "waiting"
            },
            new()
            {
                StepNo = 2,
                NodeName = "人事合规与编制备案",
                ApproverId = 1,
                ApproverName = "人事主管",
                ApproverRole = "HR",
                Status = "waiting"
            }
        };
        if (regularTotalCents >= 1_200_000) // >= 12,000 元自动增加管理层薪酬复核节点
        {
            steps.Add(new OnboardingApprovalStepDto
            {
                StepNo = 3,
                NodeName = "薪酬与总经办核准",
                ApproverId = 1,
                ApproverName = "总经办",
                ApproverRole = "管理员",
                Status = "waiting"
            });
        }
        return steps;
    }

    private static Snapshot CreateSeedSnapshot()
    {
        var docsDone = BuildDefaultDocuments();
        foreach (var d in docsDone) { d.Status = "verified"; d.FileName = $"{d.Label}_已核验.pdf"; d.VerifiedBy = "系统管理员"; d.VerifiedAt = Today; }

        return new Snapshot
        {
            NextEmpNo = 1089,
            NextUserId = 9010,
            Presets =
            [
                new()
                {
                    Id = "preset-ops",
                    Name = "电商运营专员标准包",
                    DepartmentName = "运营",
                    JobTitlePattern = "运营",
                    DefaultRoles = ["operator"],
                    DefaultModules = ["dashboard", "orders", "reconciliation", "scm"],
                    DefaultImGroups = ["永箔全体群", "电商运营中心群"],
                    UsernameRule = "pinyin"
                },
                new()
                {
                    Id = "preset-design",
                    Name = "视觉设计师标准包",
                    DepartmentName = "设计",
                    JobTitlePattern = "设计",
                    DefaultRoles = ["designer"],
                    DefaultModules = ["tasks", "drive", "resources"],
                    DefaultImGroups = ["永箔全体群", "视觉设计中心群"],
                    UsernameRule = "pinyin"
                },
                new()
                {
                    Id = "preset-scm",
                    Name = "供应链 / 采购标准包",
                    DepartmentName = "供应链",
                    JobTitlePattern = "采购",
                    DefaultRoles = ["purchase", "warehouse"],
                    DefaultModules = ["scm", "warehouse", "purchase"],
                    DefaultImGroups = ["永箔全体群", "供应链协同群"],
                    UsernameRule = "pinyin_empno"
                },
                new()
                {
                    Id = "preset-finance",
                    Name = "财务 / 人事职能标准包",
                    DepartmentName = "职能",
                    JobTitlePattern = "财务",
                    DefaultRoles = ["finance"],
                    DefaultModules = ["finance", "reconciliation"],
                    DefaultImGroups = ["永箔全体群", "职能支持群"],
                    UsernameRule = "pinyin"
                }
            ],
            Cases =
            [
                new()
                {
                    Id = "ob-demo-001",
                    CaseNo = "RZ-20261209-001",
                    Status = OnboardingStatus.Provisioning,
                    CandidateName = "林晓雨",
                    Mobile = "13857104829",
                    Email = "linxiaoyu@yongbo.cloud",
                    DepartmentName = "电商运营部",
                    TeamName = "天猫旗舰一组",
                    ManagerName = "陈志远",
                    JobTitle = "资深天猫运营",
                    JobLevel = "P6",
                    EmploymentType = "full_time",
                    CostCenter = "CC-OPS-01",
                    PlannedJoinDate = Today,
                    ActualJoinDate = Today,
                    ProbationMonths = 3,
                    AccountProvisionMode = "auto",
                    PresetRoles = ["operator"],
                    OfferSalary = new OnboardingOfferSalaryDto
                    {
                        PayMode = "commission_plus_base",
                        ProbationBaseCents = 800_000,
                        RegularBaseCents = 950_000,
                        PositionAllowanceCents = 100_000,
                        PerformanceTargetCents = 250_000,
                        MealTransportCents = 50_000,
                        SocialSecurityBaseCents = 600_000,
                        HousingFundBaseCents = 600_000,
                        HousingFundRateBp = 500,
                        VariableRule = "店铺月净 GMV 达标后按毛利 1.8% 核算提成，次月 15 日随薪发放"
                    },
                    Archive = new EmployeeArchiveDto
                    {
                        OnboardingCaseId = "ob-demo-001",
                        Gender = "女",
                        BirthDate = "1997-06-18",
                        IdType = "身份证",
                        IdNumber = "330106199706184521",
                        IdNumberMasked = "3301**********4521",
                        Education = "本科",
                        School = "浙江工商大学",
                        Major = "电子商务",
                        BankName = "招商银行",
                        BankBranch = "杭州高新支行",
                        BankAccount = "6214830294815520",
                        BankAccountMasked = "6214 **** **** 5520",
                        SocialSecurityCity = "杭州",
                        HousingFundCity = "杭州",
                        EmergencyName = "林建国",
                        EmergencyRelation = "父亲",
                        EmergencyPhone = "13958012345",
                        Documents = docsDone
                    },
                    Contract = new EmployeeContractDto
                    {
                        Id = "ct-demo-001",
                        OnboardingCaseId = "ob-demo-001",
                        ContractNo = "YB-HT-2026-089-01",
                        SeqNo = 1,
                        LegalEntity = "永箔电子商务有限公司",
                        ContractType = "fixed_term",
                        Status = "active",
                        StartDate = Today,
                        EndDate = "2029-12-08",
                        ProbationEndDate = "2027-03-08",
                        SignedDate = Today,
                        AttachmentNames = ["林晓雨_劳动合同扫描件.pdf"]
                    },
                    Checklists =
                    [
                        new() { ItemKey = "profile", Label = "员工档案与入职材料", Status = "done", OwnerRole = "HR", CompletedBy = "人事主管", CompletedAt = NowText },
                        new() { ItemKey = "contract", Label = "劳动 / 劳务合同签署", Status = "done", OwnerRole = "HR", CompletedBy = "人事主管", CompletedAt = NowText },
                        new() { ItemKey = "compensation", Label = "薪酬方案定薪入账", Status = "done", OwnerRole = "HR / 财务", CompletedBy = "系统管理员", CompletedAt = NowText },
                        new() { ItemKey = "account", Label = "运营工作台账号与权限", Status = "pending", OwnerRole = "管理员 / IT", Note = "待分配运营工作台账号与初始负责店铺" }
                    ],
                    ApprovalSteps =
                    [
                        new() { StepNo = 1, NodeName = "用人部门主管审批", ApproverName = "陈志远", ApproverRole = "部门负责人", Status = "approved", Comment = "业务能力扎实，同意按 P6 录用", DecidedAt = "2026-12-07 14:20" },
                        new() { StepNo = 2, NodeName = "人事合规与编制备案", ApproverName = "人事主管", ApproverRole = "HR", Status = "approved", Comment = "编制与背调核验通过", DecidedAt = "2026-12-07 16:05" },
                        new() { StepNo = 3, NodeName = "薪酬与总经办核准", ApproverName = "总经办", ApproverRole = "管理员", Status = "approved", Comment = "同意薪资方案", DecidedAt = "2026-12-08 09:40" }
                    ],
                    CreatedByName = "系统管理员",
                    CreatedAt = "2026-12-07 11:30",
                    UpdatedAt = NowText,
                    Remark = "重点承接天猫旗舰店年货节大促运营",
                    Version = 3
                },
                new()
                {
                    Id = "ob-demo-002",
                    CaseNo = "RZ-20261209-002",
                    Status = OnboardingStatus.PendingApproval,
                    CandidateName = "周明轩",
                    Mobile = "18668190342",
                    Email = "zhoumingxuan@yongbo.cloud",
                    DepartmentName = "视觉设计中心",
                    TeamName = "详情页设计组",
                    ManagerName = "许嘉禾",
                    JobTitle = "高级电商视觉设计师",
                    JobLevel = "P5",
                    EmploymentType = "full_time",
                    CostCenter = "CC-DES-02",
                    PlannedJoinDate = "2026-12-14",
                    ProbationMonths = 3,
                    AccountProvisionMode = "auto",
                    PresetRoles = ["designer"],
                    OfferSalary = new OnboardingOfferSalaryDto
                    {
                        PayMode = "piece_plus_base",
                        ProbationBaseCents = 750_000,
                        RegularBaseCents = 900_000,
                        PositionAllowanceCents = 50_000,
                        PerformanceTargetCents = 200_000,
                        MealTransportCents = 50_000,
                        SocialSecurityBaseCents = 550_000,
                        HousingFundBaseCents = 550_000,
                        HousingFundRateBp = 500,
                        VariableRule = "超出月度基准工分（120 分）部分按每分 35 元计件结算"
                    },
                    Archive = new EmployeeArchiveDto
                    {
                        OnboardingCaseId = "ob-demo-002",
                        Gender = "男",
                        Education = "本科",
                        School = "中国美术学院",
                        Major = "视觉传达设计",
                        SocialSecurityCity = "杭州",
                        HousingFundCity = "杭州",
                        Documents = BuildDefaultDocuments()
                    },
                    Checklists = BuildDefaultChecklists(),
                    ApprovalSteps =
                    [
                        new() { StepNo = 1, NodeName = "用人部门主管审批", ApproverName = "许嘉禾", ApproverRole = "部门负责人", Status = "approved", Comment = "作品集符合品牌调性，建议录用", DecidedAt = "2026-12-08 18:10" },
                        new() { StepNo = 2, NodeName = "人事合规与编制备案", ApproverName = "人事主管", ApproverRole = "HR", Status = "pending" },
                        new() { StepNo = 3, NodeName = "薪酬与总经办核准", ApproverName = "总经办", ApproverRole = "管理员", Status = "waiting" }
                    ],
                    CreatedByName = "许嘉禾",
                    CreatedAt = "2026-12-08 17:45",
                    UpdatedAt = "2026-12-08 18:10",
                    Remark = "到岗需配发设计工作站与素材库权限",
                    Version = 1
                },
                new()
                {
                    Id = "ob-demo-003",
                    CaseNo = "RZ-20261209-003",
                    Status = OnboardingStatus.PreOnboarding,
                    CandidateName = "苏婉清",
                    Mobile = "15988124570",
                    DepartmentName = "供应链中心",
                    TeamName = "采购计划组",
                    ManagerName = "陆振宇",
                    JobTitle = "供应链跟单实习生",
                    JobLevel = "Intern",
                    EmploymentType = "internship",
                    CostCenter = "CC-SCM-01",
                    PlannedJoinDate = "2026-12-11",
                    ProbationMonths = 0,
                    AccountProvisionMode = "manual",
                    PresetRoles = ["purchase"],
                    OfferSalary = new OnboardingOfferSalaryDto
                    {
                        PayMode = "daily",
                        ProbationBaseCents = 22_000, // 日薪 220 元
                        RegularBaseCents = 22_000,
                        MealTransportCents = 30_000,
                        VariableRule = "按实际出勤工作日 220 元/天 核算，每月提供 300 元交通餐补"
                    },
                    Archive = new EmployeeArchiveDto
                    {
                        OnboardingCaseId = "ob-demo-003",
                        Gender = "女",
                        Education = "本科在读",
                        School = "杭州电子科技大学",
                        Major = "物流管理",
                        Documents = BuildDefaultDocuments()
                    },
                    Checklists = BuildDefaultChecklists(),
                    ApprovalSteps =
                    [
                        new() { StepNo = 1, NodeName = "用人部门主管审批", ApproverName = "陆振宇", ApproverRole = "部门负责人", Status = "approved", Comment = "同意实习录用", DecidedAt = "2026-12-06 11:20" },
                        new() { StepNo = 2, NodeName = "人事合规与编制备案", ApproverName = "人事主管", ApproverRole = "HR", Status = "approved", Comment = "已签发电子实习 Offer", DecidedAt = "2026-12-06 15:00" }
                    ],
                    CreatedByName = "系统管理员",
                    CreatedAt = "2026-12-06 10:00",
                    UpdatedAt = "2026-12-06 15:00",
                    Remark = "签署《实习协议》，预计 12 月 11 日上午 10:00 报到",
                    Version = 2
                }
            ]
        };
    }
}
