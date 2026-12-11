import SwiftUI
import YongboCore

/// 组织与人员工作台（OaModule.people）：
/// - 左侧三视角切换（组织架构 / 店铺责任 / 外包与定级）；
/// - 右侧三页签（基础档案 / 应用授权 AppGrantEditorView / 入职审批流）。
public struct PersonnelView: View {
    public enum LeftMode: String, CaseIterable, Identifiable {
        case org = "组织架构"
        case shop = "店铺责任"
        case outsource = "外包定级"
        public var id: String { rawValue }
    }

    public enum DetailTab: String, CaseIterable, Identifiable {
        case profile = "基本档案"
        case grants = "应用授权"
        case onboarding = "入职审批"
        public var id: String { rawValue }
    }

    @Bindable var coordinator: AppCoordinator

    @State private var leftMode: LeftMode = .org
    @State private var detailTab: DetailTab = .grants
    @State private var searchText: String = ""
    @State private var people: [OaPersonRecordDTO] = []
    @State private var onboardings: [OnboardingApplicationDTO] = []
    @State private var selectedPersonId: Int64?
    @State private var isLoading = false
    @State private var loadError: String?
    @State private var isDecidingOnboarding = false

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var filteredPeople: [OaPersonRecordDTO] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        return people.filter { person in
            let isOutsource = {
                let et = person.employmentType.lowercased()
                return et.contains("outsource") || et.contains("外包")
            }()
            let matchMode: Bool = switch leftMode {
            case .org: !isOutsource
            case .shop: !person.shopNames.isEmpty
            case .outsource: isOutsource
            }
            let matchQuery = q.isEmpty
                || person.displayName.localizedCaseInsensitiveContains(q)
                || person.employeeNo.localizedCaseInsensitiveContains(q)
                || person.department.localizedCaseInsensitiveContains(q)
                || person.jobTitle.localizedCaseInsensitiveContains(q)
            return matchMode && matchQuery
        }
    }

    private var selectedPerson: OaPersonRecordDTO? {
        filteredPeople.first { $0.id == selectedPersonId } ?? filteredPeople.first
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            Divider().overlay(p.lineColor)

            HStack(spacing: 0) {
                leftRosterPane
                    .frame(width: 326)
                    .frame(maxHeight: .infinity)

                Rectangle().fill(p.lineColor).frame(width: 1)

                rightDetailPane
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(p.bgColor)
        .task(id: coordinator.isDemoMode) {
            await loadPeopleAndOnboarding()
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text("组织与人员")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                    .foregroundStyle(p.fgColor)
                Text("组织花名册、店铺责任绑定、外包定级档案、入职审批与 8 大应用授权管理")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }
            Spacer()
            Picker("详情页签", selection: $detailTab) {
                ForEach(DetailTab.allCases) { tab in
                    Text(tab.rawValue).tag(tab)
                }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 260)
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 14)
    }

    private var leftRosterPane: some View {
        VStack(spacing: 0) {
            Picker("视角", selection: $leftMode) {
                ForEach(LeftMode.allCases) { mode in
                    Text(mode.rawValue).tag(mode)
                }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .padding(10)

            HStack {
                Image(systemName: "magnifyingglass").foregroundStyle(p.mutedColor)
                TextField("搜索姓名、工号、部门或职级…", text: $searchText)
                    .textFieldStyle(.plain)
            }
            .padding(.horizontal, 10)
            .padding(.bottom, 10)

            Divider().overlay(p.lineColor)

            if isLoading && people.isEmpty {
                VStack(spacing: 8) {
                    ProgressView()
                    Text("正在拉取组织花名册…")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.mutedColor)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let loadError, people.isEmpty {
                VStack(spacing: 12) {
                    YongboEmptyStateCard(
                        symbol: "exclamationmark.triangle",
                        title: "花名册加载失败",
                        detail: loadError,
                        settings: settings
                    )
                    Button("重新加载") {
                        Task { await loadPeopleAndOnboarding() }
                    }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                }
                .padding(14)
                Spacer()
            } else if filteredPeople.isEmpty {
                YongboEmptyStateCard(
                    symbol: "person.3",
                    title: "当前视图暂无匹配成员",
                    detail: "可切换上方视角或清空搜索关键字。",
                    settings: settings
                )
                .padding(14)
                Spacer()
            } else {
                ScrollView {
                    LazyVStack(spacing: 6) {
                        ForEach(filteredPeople) { person in
                            let selected = selectedPerson?.id == person.id
                            Button {
                                selectedPersonId = person.id
                            } label: {
                                HStack(spacing: 10) {
                                    ZStack {
                                        Circle()
                                            .fill(selected ? p.accentColor : p.accentSoftColor)
                                            .frame(width: 34, height: 34)
                                        Text(String(person.displayName.prefix(1)))
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .bold))
                                            .foregroundStyle(selected ? Color.white : p.accentColor)
                                    }

                                    VStack(alignment: .leading, spacing: 2) {
                                        HStack(spacing: 6) {
                                            Text(person.displayName)
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                                .foregroundStyle(p.fgColor)
                                            if !person.grade.isEmpty {
                                                YongboStatusPill(person.grade, tone: .gold, settings: settings)
                                            }
                                        }
                                        Text("\(person.department.isEmpty ? "未分配部门" : person.department)\(person.jobTitle.isEmpty ? "" : " · \(person.jobTitle)")\(person.employeeNo.isEmpty ? "" : " · #\(person.employeeNo)")")
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                            .foregroundStyle(p.mutedColor)
                                            .lineLimit(1)
                                    }
                                    Spacer()
                                }
                                .padding(10)
                                .background(selected ? p.accentSoftColor : p.cardColor, in: RoundedRectangle(cornerRadius: 10))
                                .overlay(
                                    RoundedRectangle(cornerRadius: 10)
                                        .strokeBorder(selected ? p.accentColor : p.lineColor, lineWidth: selected ? 1.2 : 0.75)
                                )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(10)
                }
            }
        }
        .background(p.feedColor.opacity(0.45))
    }

    private var rightDetailPane: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                if detailTab == .onboarding {
                    onboardingSection
                } else if let person = selectedPerson {
                    if detailTab == .profile {
                        profileSection(person)
                    } else {
                        AppGrantEditorView(
                            userId: person.id,
                            userName: person.displayName,
                            coordinator: coordinator
                        )
                    }
                } else {
                    YongboEmptyStateCard(
                        symbol: "person.3",
                        title: "请选择一位成员",
                        detail: "从左侧花名册、店铺责任或外包定级列表选择成员，即可查看档案或配置 8 大应用权限。",
                        settings: settings
                    )
                }
            }
            .padding(22)
        }
        .background(p.bgColor)
    }

    private func profileSection(_ person: OaPersonRecordDTO) -> some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 14) {
                ZStack {
                    Circle().fill(p.accentSoftColor).frame(width: 56, height: 56)
                    Text(String(person.displayName.prefix(1)))
                        .font(MacFontCatalog.font(settings.font, size: 22, weight: .bold))
                        .foregroundStyle(p.accentColor)
                }
                VStack(alignment: .leading, spacing: 4) {
                    HStack(spacing: 8) {
                        Text(person.displayName)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(20), weight: .bold))
                            .foregroundStyle(p.fgColor)
                        YongboStatusPill(person.status, tone: .good, settings: settings)
                        YongboStatusPill(person.employmentType == "outsource" ? "外包合作" : "内部员工", tone: .accent, settings: settings)
                    }
                    Text("\(person.department) / \(person.team) · \(person.jobTitle) · 工号 \(person.employeeNo)")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                        .foregroundStyle(p.subColor)
                }
                Spacer()
                Button {
                    detailTab = .grants
                } label: {
                    Label("配置应用授权", systemImage: "checkmark.shield")
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
            }
            .padding(18)
            .yongboSurface(settings: settings, cornerRadius: 15)

            VStack(alignment: .leading, spacing: 10) {
                Text("联系与责任店铺")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                    .foregroundStyle(p.subColor)
                infoRow("登录账号", person.username)
                infoRow("联系电话", person.mobile.isEmpty ? "—" : person.mobile)
                infoRow("职级 / 定级", person.grade.isEmpty ? "标准" : person.grade)
                infoRow("负责店铺", person.shopNames.isEmpty ? "无绑定店铺" : person.shopNames.joined(separator: "、"))
            }
            .padding(18)
            .yongboSurface(settings: settings, cornerRadius: 15)
        }
    }

    private var onboardingSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("入职审批与账号预配队列")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(16), weight: .bold))
                .foregroundStyle(p.fgColor)

            ForEach(onboardings) { app in
                HStack(spacing: 12) {
                    VStack(alignment: .leading, spacing: 3) {
                        HStack(spacing: 8) {
                            Text(app.candidateName)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                                .foregroundStyle(p.fgColor)
                            YongboStatusPill(app.state, tone: app.state == "待审批" ? .gold : .good, settings: settings)
                        }
                        Text("\(app.department) · \(app.position) · 预计入职 \(app.plannedJoinDate) · 权限预设：\(app.presetCode)")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                            .foregroundStyle(p.mutedColor)
                    }
                    Spacer()
                    if app.state == "待审批" || app.state == "审批中" {
                        Button(isDecidingOnboarding ? "提交中…" : "通过入职审批") {
                            Task { await approveOnboardingCase(app) }
                        }
                        .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                        .disabled(isDecidingOnboarding)
                    }
                }
                .padding(14)
                .yongboSurface(settings: settings, cornerRadius: 13)
            }
        }
    }

    private func infoRow(_ label: String, _ value: String) -> some View {
        HStack {
            Text(label)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                .foregroundStyle(p.mutedColor)
                .frame(width: 90, alignment: .leading)
            Text(value)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .medium))
                .foregroundStyle(p.fgColor)
            Spacer()
        }
    }

    private func loadPeopleAndOnboarding() async {
        if coordinator.isDemoMode {
            people = [
                OaPersonRecordDTO(id: 1001, username: "shenqing", displayName: "沈青", employeeNo: "0072", department: "总经办", team: "经营管理", jobTitle: "设计总监 / 审核", mobile: "138-0001-0072", employmentType: "internal", grade: "M3", status: "在职", shopNames: ["山野旗舰店", "花间设计店", "漫游工作室"]),
                OaPersonRecordDTO(id: 1002, username: "chenan", displayName: "陈安", employeeNo: "0081", department: "电商运营部", team: "运营一组", jobTitle: "高级店铺运营", mobile: "138-0001-0081", employmentType: "internal", grade: "P6", status: "在职", shopNames: ["山野旗舰店", "漫游工作室"]),
                OaPersonRecordDTO(id: 1003, username: "linhe", displayName: "林禾", employeeNo: "0068", department: "视觉设计部", team: "设计一组", jobTitle: "资深主视觉设计师", mobile: "138-0001-0068", employmentType: "internal", grade: "P6", status: "在职", shopNames: ["山野旗舰店"]),
                OaPersonRecordDTO(id: 1004, username: "zhouning", displayName: "周宁", employeeNo: "0090", department: "财务人事部", team: "结算组", jobTitle: "财务结算主管", mobile: "138-0001-0090", employmentType: "internal", grade: "M1", status: "在职", shopNames: []),
                OaPersonRecordDTO(id: 2001, username: "zhoumo_ext", displayName: "周墨", employeeNo: "EX-014", department: "定制外包池", team: "平面交稿", jobTitle: "外包定制设计师", mobile: "139-8821-1014", employmentType: "outsource", grade: "A级定级", status: "合作中", shopNames: [])
            ]
            onboardings = [
                OnboardingApplicationDTO(id: "501", caseNo: "OB-202612-001", candidateName: "许知微", department: "视觉设计部", position: "电商详情页设计师", plannedJoinDate: "2026-12-15", state: "审批中", presetCode: "designer"),
                OnboardingApplicationDTO(id: "502", caseNo: "OB-202612-002", candidateName: "陆远", department: "电商运营部", position: "小红书渠道运营", plannedJoinDate: "2026-12-18", state: "审批中", presetCode: "operations")
            ]
            selectedPersonId = people.first?.id
            return
        }

        isLoading = true
        loadError = nil
        defer { isLoading = false }

        do {
            async let pTask = coordinator.facade.people.listAllPeople()
            async let obTask: [OnboardingApplicationDTO]? = try? coordinator.facade.people.listOnboardingApplications()
            let (loadedPeople, loadedOnboardings) = try await (pTask, obTask)
            let lookup = coordinator.shopLookup
            people = loadedPeople.map { person in
                var copy = person
                if !copy.shopNames.isEmpty {
                    copy.shopNames = copy.shopNames.map { raw in
                        lookup[raw]?.shopName ?? raw
                    }
                }
                return copy
            }
            onboardings = loadedOnboardings ?? []
            if selectedPersonId == nil || !people.contains(where: { $0.id == selectedPersonId }) {
                selectedPersonId = people.first?.id
            }
        } catch let apiErr as YongboAPIError {
            let detail = "[\(apiErr.statusCode) \(apiErr.errorCode)] \(apiErr.userFriendlyMessage)"
            loadError = detail
            coordinator.showToast("花名册加载失败：\(detail)", symbol: "exclamationmark.triangle.fill")
        } catch {
            loadError = error.localizedDescription
            coordinator.showToast("花名册加载失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func approveOnboardingCase(_ app: OnboardingApplicationDTO) async {
        if coordinator.isDemoMode {
            if let idx = onboardings.firstIndex(where: { $0.id == app.id }) {
                onboardings[idx].state = "待报到"
            }
            coordinator.showToast("已通过「\(app.candidateName)」入职审批（演示）", symbol: "checkmark.seal.fill")
            return
        }
        isDecidingOnboarding = true
        defer { isDecidingOnboarding = false }
        do {
            if let updated = try await coordinator.facade.people.decideOnboardingCase(
                id: app.id, action: "approve", comment: "同意入职", version: app.version
            ), let idx = onboardings.firstIndex(where: { $0.id == app.id }) {
                onboardings[idx] = updated
            }
            coordinator.showToast("已通过「\(app.candidateName)」入职审批", symbol: "checkmark.seal.fill")
        } catch {
            coordinator.showToast("入职审批提交失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}
