import AppKit
import SwiftUI
import YongboCore

/// 设计任务中心（OaModule.tasks，1:1 对齐 Windows TaskCenterView.cs + V8 /v1/tasks 实况契约）：
/// - 左侧固定宽队列（全部 / 我的 / 待审 + 排序 + 关键字搜索 + 状态计数）；
/// - 右侧实况详情工作区（需求/规格/材质、真实高清预览画板、资源组源文件与成稿列表、流转事件时间线、真实审核退回）。
public struct TaskCenterView: View {
    public enum QueueFilter: String, CaseIterable, Identifiable, Sendable {
        case all = "全部"
        case mine = "我的"
        case pendingAudit = "待审"

        public var id: String { rawValue }
        var apiFilter: String? { self == .mine ? "mine" : nil }
        var apiStatus: String? { self == .pendingAudit ? "PendingAudit" : nil }
    }

    @Bindable var coordinator: AppCoordinator

    @State private var queueFilter: QueueFilter = .all
    @State private var sortKey: String = TaskSortCatalog.defaultSort
    @State private var searchText: String = ""
    @State private var tasks: [DesignTask] = []
    @State private var overview: TaskOperationalOverviewDTO?
    @State private var selectedTaskId: String?
    @State private var isLoadingList = false
    @State private var listError: String?

    // 选中任务实况详情缓存
    @State private var isLoadingDetail = false
    @State private var loadedBundle: ResourceBundleDTO?
    @State private var taskFiles: [TaskFileEntry] = []
    @State private var taskTimeline: [TaskTimelineEntry] = []
    @State private var previewImage: NSImage?
    @State private var previewImageLoading = false
    @State private var activePreviewFile: TaskFileEntry?
    @State private var previewRequest: NativeMediaPreviewRequest?
    @State private var reviewNote: String = ""
    @State private var isSubmittingDecision = false
    @State private var showNewTaskSheet = false

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var visibleTasks: [DesignTask] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !q.isEmpty else { return tasks }
        return tasks.filter { task in
            task.title.localizedCaseInsensitiveContains(q)
                || task.id.localizedCaseInsensitiveContains(q)
                || task.skuCode.localizedCaseInsensitiveContains(q)
                || task.shop.localizedCaseInsensitiveContains(q)
                || task.assignee.localizedCaseInsensitiveContains(q)
        }
    }

    private var selectedTask: DesignTask? {
        visibleTasks.first { $0.id == selectedTaskId } ?? visibleTasks.first
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            Rectangle().fill(p.lineColor).frame(height: 1)

            HStack(spacing: 0) {
                leftQueuePane
                    .frame(width: 328)
                    .frame(maxHeight: .infinity)

                Rectangle().fill(p.lineColor).frame(width: 1)

                rightWorkspacePane
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(p.bgColor)
        .task(id: "\(queueFilter.rawValue)-\(sortKey)-\(coordinator.isDemoMode)") {
            await loadTasks()
        }
        .task(id: "\(selectedTask?.backendId ?? 0)-\(selectedTask?.id ?? "")-\(coordinator.isDemoMode)") {
            if let task = selectedTask {
                await loadTaskDetail(for: task)
            } else {
                clearDetailState()
            }
        }
        .sheet(item: $previewRequest) { req in
            NativeMediaPreviewSheet(request: req, settings: settings) { msg, sym in
                coordinator.showToast(msg, symbol: sym)
            }
        }
        .sheet(isPresented: $showNewTaskSheet) {
            NewDesignTaskSheet(coordinator: coordinator) {
                Task { await loadTasks() }
            }
        }
    }

    // MARK: - 顶栏

    private var headerBar: some View {
        HStack(spacing: 12) {
            HStack(spacing: 8) {
                Text("设计任务")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                    .foregroundStyle(p.fgColor)
                if let ov = overview, ov.totalCount > 0 {
                    YongboStatusPill("共 \(ov.totalCount.formatted()) 项 · 待审 \(ov.pendingAuditCount.formatted())", tone: .neutral, settings: settings)
                } else if !tasks.isEmpty {
                    YongboStatusPill("\(tasks.count.formatted()) 项", tone: .neutral, settings: settings)
                }
            }

            Spacer()

            Picker("排序", selection: $sortKey) {
                ForEach(TaskSortCatalog.all) { opt in
                    Text(opt.label).tag(opt.key)
                }
            }
            .labelsHidden()
            .frame(width: 126)

            TextField("搜索任务号 / SKU / 标题 / 设计师…", text: $searchText)
                .textFieldStyle(.roundedBorder)
                .frame(width: 210)
                .onSubmit { Task { await loadTasks() } }

            Button {
                showNewTaskSheet = true
            } label: {
                Label("发起新任务", systemImage: "plus.circle.fill")
            }
            .buttonStyle(YongboButtonStyle(.primary, settings: settings))

            Button {
                Task { await loadTasks() }
            } label: {
                Label(isLoadingList ? "同步中…" : "刷新", systemImage: "arrow.clockwise")
            }
            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
            .disabled(isLoadingList)
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 13)
    }

    // MARK: - 左侧任务队列（固定 328pt，无 HSplitView 折叠风险）

    private var leftQueuePane: some View {
        VStack(spacing: 0) {
            HStack(spacing: 6) {
                ForEach(QueueFilter.allCases) { f in
                    let active = queueFilter == f
                    Button {
                        queueFilter = f
                    } label: {
                        Text(f.rawValue)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: active ? .semibold : .regular))
                            .foregroundStyle(active ? p.accentColor : p.subColor)
                            .frame(maxWidth: .infinity)
                            .padding(.vertical, 6)
                            .background(active ? p.accentSoftColor : p.cardColor, in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                            .overlay(
                                RoundedRectangle(cornerRadius: 7, style: .continuous)
                                    .strokeBorder(active ? p.accentColor : p.lineColor, lineWidth: active ? 1.1 : 0.75)
                            )
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 10)

            Rectangle().fill(p.lineColor).frame(height: 1)

            if isLoadingList && tasks.isEmpty {
                VStack(spacing: 10) {
                    ProgressView()
                    Text("正在拉取设计任务列表…")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.mutedColor)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let listError, tasks.isEmpty {
                YongboEmptyStateCard(
                    symbol: "exclamationmark.triangle",
                    title: "任务列表加载失败",
                    detail: listError,
                    settings: settings
                )
                .padding(14)
                Spacer()
            } else if visibleTasks.isEmpty {
                YongboEmptyStateCard(
                    symbol: "checklist",
                    title: "当前筛选下暂无设计任务",
                    detail: "可切换上方「全部 / 我的 / 待审」或清空搜索条件。",
                    settings: settings
                )
                .padding(14)
                Spacer()
            } else {
                ScrollView {
                    LazyVStack(spacing: 6) {
                        ForEach(visibleTasks) { task in
                            let selected = selectedTask?.id == task.id
                            let timeText = TaskSortCatalog.cardTimeLabel(
                                createdLabel: task.createdLabel,
                                updatedLabel: task.updatedLabel,
                                dueLabel: task.dueLabel,
                                sort: sortKey
                            )
                            Button {
                                selectedTaskId = task.id
                            } label: {
                                HStack(spacing: 0) {
                                    RoundedRectangle(cornerRadius: 2)
                                        .fill(selected ? p.accentColor : Color.clear)
                                        .frame(width: 3)
                                        .padding(.vertical, 6)

                                    VStack(alignment: .leading, spacing: 5) {
                                        HStack(spacing: 6) {
                                            Text(task.id)
                                                .font(.system(size: settings.scaleUI(11), weight: .semibold, design: .monospaced))
                                                .foregroundStyle(selected ? p.accentColor : p.mutedColor)
                                                .lineLimit(1)
                                            Spacer()
                                            YongboStatusPill(task.state, tone: tone(for: task.state), settings: settings)
                                        }

                                        Text(task.title)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                            .foregroundStyle(p.fgColor)
                                            .lineLimit(2)
                                            .multilineTextAlignment(.leading)

                                        HStack(spacing: 6) {
                                            Text("\(task.shop) · \(task.assignee)")
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                                .foregroundStyle(p.mutedColor)
                                                .lineLimit(1)
                                            Spacer()
                                            Text(timeText)
                                                .font(.system(size: settings.scaleUI(10.5), design: .monospaced))
                                                .foregroundStyle(p.subColor)
                                        }
                                    }
                                    .padding(.leading, 8)
                                    .padding(.trailing, 10)
                                    .padding(.vertical, 9)
                                }
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .background(selected ? p.accentSoftColor : p.cardColor, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                                .overlay(
                                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                                        .strokeBorder(selected ? p.accentColor.opacity(0.75) : p.lineColor, lineWidth: selected ? 1.2 : 0.75)
                                )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(10)
                }
            }
        }
        .background(p.feedColor.opacity(0.55))
    }

    // MARK: - 右侧实况详情工作区

    private var rightWorkspacePane: some View {
        Group {
            if let task = selectedTask {
                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        // 头部标题与元信息
                        HStack(alignment: .top, spacing: 12) {
                            VStack(alignment: .leading, spacing: 6) {
                                HStack(spacing: 8) {
                                    Text(task.title)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                                        .foregroundStyle(p.fgColor)
                                    YongboStatusPill(task.state, tone: tone(for: task.state), settings: settings)
                                    if !task.skuCode.isEmpty {
                                        YongboStatusPill(task.skuCode, tone: .neutral, settings: settings)
                                    }
                                }
                                Text("编号 \(task.id) · \(task.shop) · 负责人 \(task.assignee) · 更新 \(task.updatedLabel) · 截止 \(task.dueLabel)")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                    .foregroundStyle(p.mutedColor)
                            }
                            Spacer()

                            if let file = activePreviewFile ?? taskFiles.first {
                                Button {
                                    Task { await openNativePreview(for: file, task: task) }
                                } label: {
                                    Label("高清原图预览", systemImage: "eye.fill")
                                }
                                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                            }
                        }

                        // 需求与规格参数卡片
                        if !task.demandText.isEmpty || !task.specText.isEmpty || !task.materialText.isEmpty || !task.categoryName.isEmpty {
                            VStack(alignment: .leading, spacing: 8) {
                                Text("需求与规格参数")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                    .foregroundStyle(p.subColor)
                                if !task.categoryName.isEmpty {
                                    kvRow("商品类目", task.categoryName)
                                }
                                if !task.specText.isEmpty {
                                    kvRow("尺寸规格", task.specText)
                                }
                                if !task.materialText.isEmpty {
                                    kvRow("材质工艺", task.materialText)
                                }
                                if !task.demandText.isEmpty {
                                    kvRow("设计要求", task.demandText)
                                }
                            }
                            .padding(16)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .yongboSurface(settings: settings, cornerRadius: 14)
                        }

                        // 实况预览画板
                        previewStageCard(for: task)

                        // 资源组文件列表（成稿 / 源文件 / 参考图）
                        filesSection(for: task)

                        // 审核流转操作区
                        if canReturnAudit(task) || coordinator.isDemoMode {
                            auditActionCard(for: task)
                        }

                        // 事件流转时间线
                        timelineSection
                    }
                    .padding(22)
                }
            } else {
                VStack {
                    YongboEmptyStateCard(
                        symbol: "checklist",
                        title: isLoadingList ? "正在加载任务…" : "请选择一条设计任务",
                        detail: "从左侧队列选择任务即可查看高清设计稿、源文件与审核流转记录。",
                        settings: settings
                    )
                    .frame(maxWidth: 460)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .background(p.bgColor)
    }

    private func previewStageCard(for task: DesignTask) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("设计稿预览画板")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                    .foregroundStyle(p.subColor)
                if let af = activePreviewFile {
                    Text("· \(af.name)")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                        .foregroundStyle(p.mutedColor)
                        .lineLimit(1)
                }
                Spacer()
                if isLoadingDetail || previewImageLoading {
                    ProgressView().controlSize(.small)
                }
            }

            ZStack {
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .fill(p.feedColor)
                    .frame(height: 260)

                if let nsImage = previewImage {
                    Image(nsImage: nsImage)
                        .resizable()
                        .scaledToFit()
                        .frame(maxHeight: 248)
                        .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
                        .padding(6)
                        .onTapGesture {
                            if let file = activePreviewFile ?? taskFiles.first {
                                Task { await openNativePreview(for: file, task: task) }
                            }
                        }
                } else if previewImageLoading || isLoadingDetail {
                    VStack(spacing: 8) {
                        ProgressView()
                        Text("正在加载实况设计稿预览…")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                            .foregroundStyle(p.mutedColor)
                    }
                } else {
                    VStack(spacing: 6) {
                        Image(systemName: taskFiles.isEmpty ? "photo.badge.exclamationmark" : "doc.richtext")
                            .font(.system(size: 28))
                            .foregroundStyle(p.mutedColor)
                        Text(taskFiles.isEmpty ? "该任务暂未上传设计稿或参考图" : "当前文件为源文件，点击下方文件行即可调用原生预览器查看")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                            .foregroundStyle(p.mutedColor)
                    }
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private func filesSection(for task: DesignTask) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("任务文件与稿件（\(taskFiles.count)）")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                    .foregroundStyle(p.subColor)
                Spacer()
            }

            if taskFiles.isEmpty {
                Text(isLoadingDetail ? "正在读取资源组…" : "暂无可展示的文件记录。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            } else {
                ForEach(taskFiles) { file in
                    let isSelected = activePreviewFile?.id == file.id
                    HStack(spacing: 10) {
                        Text(file.ext)
                            .font(.system(size: 10.5, weight: .bold, design: .monospaced))
                            .foregroundStyle(p.accentColor)
                            .frame(width: 42, height: 26)
                            .background(p.accentSoftColor, in: RoundedRectangle(cornerRadius: 6, style: .continuous))

                        VStack(alignment: .leading, spacing: 2) {
                            HStack(spacing: 6) {
                                Text(file.name)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .medium))
                                    .foregroundStyle(p.fgColor)
                                    .lineLimit(1)
                                YongboStatusPill(
                                    file.roleLabel,
                                    tone: file.roleLabel == "成稿" ? .good : (file.roleLabel == "缺失" ? .bad : .neutral),
                                    settings: settings
                                )
                            }
                            Text(file.sizeLabel)
                                .font(.system(size: settings.scaleUI(11), design: .monospaced))
                                .foregroundStyle(p.mutedColor)
                        }

                        Spacer()

                        if file.isPreviewableImage {
                            Button("画板查看") {
                                Task { await loadPreviewImage(for: file, taskId: task.id) }
                            }
                            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                        }

                        let isArchive = ["RAR", "ZIP", "7Z", "TAR", "GZ"].contains(file.ext.uppercased())
                        Button(isArchive ? "下载文件" : "原生预览") {
                            Task { await openNativePreview(for: file, task: task) }
                        }
                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    }
                    .padding(10)
                    .background(isSelected ? p.accentSoftColor.opacity(0.6) : p.feedColor, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private func auditActionCard(for task: DesignTask) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("审稿操作与退回说明")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                .foregroundStyle(p.subColor)

            TextField("填写审稿意见（退回修改时必填原因）…", text: $reviewNote)
                .textFieldStyle(.roundedBorder)

            HStack(spacing: 10) {
                Button {
                    Task { await handleApproveAudit(task: task) }
                } label: {
                    Label(isSubmittingDecision ? "提交中…" : "审核通过", systemImage: "checkmark.seal.fill")
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                .disabled(isSubmittingDecision)

                Button(role: .destructive) {
                    Task { await handleReturnToDesign(task: task) }
                } label: {
                    Label(isSubmittingDecision ? "提交中…" : "退回修改", systemImage: "arrow.uturn.backward")
                }
                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                .disabled(isSubmittingDecision || reviewNote.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)

                Spacer()
                Text("当前版本 Revision #\(task.workflowRevision)")
                    .font(.system(size: 11, design: .monospaced))
                    .foregroundStyle(p.mutedColor)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private var timelineSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("流转记录与动态（\(taskTimeline.count)）")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                .foregroundStyle(p.subColor)

            if taskTimeline.isEmpty {
                Text(isLoadingDetail ? "正在加载任务动态…" : "暂无流转记录。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            } else {
                VStack(alignment: .leading, spacing: 8) {
                    ForEach(taskTimeline) { entry in
                        HStack(alignment: .top, spacing: 10) {
                            Circle()
                                .fill(p.accentColor)
                                .frame(width: 7, height: 7)
                                .padding(.top, 5)
                            VStack(alignment: .leading, spacing: 2) {
                                HStack(spacing: 6) {
                                    Text(entry.operatorName)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                                        .foregroundStyle(p.fgColor)
                                    Text(entry.actionLabel)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                        .foregroundStyle(p.subColor)
                                    Spacer()
                                    Text(entry.timeLabel)
                                        .font(.system(size: settings.scaleUI(11), design: .monospaced))
                                        .foregroundStyle(p.mutedColor)
                                }
                                if !entry.summary.isEmpty {
                                    Text(entry.summary)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                        .foregroundStyle(p.mutedColor)
                                }
                            }
                        }
                        .padding(.vertical, 3)
                    }
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private func kvRow(_ key: String, _ value: String) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Text(key)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                .foregroundStyle(p.mutedColor)
                .frame(width: 68, alignment: .leading)
            Text(value)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                .foregroundStyle(p.fgColor)
                .textSelection(.enabled)
            Spacer()
        }
    }

    private func canReturnAudit(_ task: DesignTask) -> Bool {
        task.state == "待审核"
            || task.allowedActions.contains(where: { $0.localizedCaseInsensitiveContains("return") || $0.localizedCaseInsensitiveContains("audit") })
    }

    private func tone(for state: String) -> SemanticTone {
        switch state {
        case "已退回", "已阻塞", "已取消": .bad
        case "待审核": .gold
        case "已完成", "已归档": .good
        default: .accent
        }
    }

    // MARK: - 实况数据加载

    private func loadTasks() async {
        listError = nil
        if coordinator.isDemoMode {
            let demo = DemoDataSeeder.createSnapshot().tasks
            tasks = switch queueFilter {
            case .all: demo
            case .mine: demo
            case .pendingAudit: demo.filter { $0.state == "待审核" }
            }
            if selectedTaskId == nil || !tasks.contains(where: { $0.id == selectedTaskId }) {
                selectedTaskId = tasks.first?.id
            }
            return
        }

        isLoadingList = true
        defer { isLoadingList = false }

        let kw = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        do {
            async let pageTask = coordinator.facade.tasks.listTasks(
                filter: queueFilter.apiFilter,
                status: queueFilter.apiStatus,
                keyword: kw.isEmpty ? nil : kw,
                sort: sortKey,
                page: 1,
                pageSize: 30
            )
            async let ovTask: TaskOperationalOverviewDTO? = try? coordinator.facade.tasks.getBoardOverview()
            let (page, ov) = try await (pageTask, ovTask)
            let mapped = page.data.map(TaskMapper.mapTaskItem)
            overview = ov
            tasks = mapped
            if queueFilter == .all && kw.isEmpty {
                coordinator.homeTasks = mapped
            }
            if selectedTaskId == nil || !mapped.contains(where: { $0.id == selectedTaskId }) {
                selectedTaskId = mapped.first?.id
            }
        } catch {
            listError = error.localizedDescription
            coordinator.showToast("任务列表加载失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func clearDetailState() {
        loadedBundle = nil
        taskFiles = []
        taskTimeline = []
        previewImage = nil
        activePreviewFile = nil
    }

    private func loadTaskDetail(for task: DesignTask) async {
        clearDetailState()
        if coordinator.isDemoMode {
            taskFiles = [
                TaskFileEntry(ext: "PNG", name: "\(task.shortTitle)-v\(task.version).png", sizeLabel: "4.2 MB", fileSize: 4_200_000, roleLabel: "成稿"),
                TaskFileEntry(ext: "PSD", name: "\(task.shortTitle)-v\(task.version).psd", sizeLabel: "24.8 MB", fileSize: 24_800_000, roleLabel: "源文件")
            ]
            taskTimeline = [
                TaskTimelineEntry(id: "demo-1", operatorName: task.assignee, actionLabel: "提交了设计稿待审", summary: "v\(task.version) 精修稿已上传", timeLabel: task.updatedLabel)
            ]
            return
        }

        guard task.backendId > 0 else { return }
        isLoadingDetail = true
        defer { isLoadingDetail = false }

        async let detailReq: TaskAggregateDetailDTO? = try? coordinator.facade.tasks.getTaskDetail(taskId: task.backendId)
        async let bundleReq: ResourceBundleDTO? = try? coordinator.facade.tasks.getResourceBundle(taskId: task.backendId)
        async let eventsReq: [TaskEventDTO]? = try? coordinator.facade.tasks.listTaskEvents(taskId: task.backendId)

        let (detail, bundle, events) = await (detailReq, bundleReq, eventsReq)

        if let idx = tasks.firstIndex(where: { $0.id == task.id }) {
            if let hdr = detail?.task {
                tasks[idx].workflowRevision = max(tasks[idx].workflowRevision, hdr.workflowRevision)
                tasks[idx].state = TaskMapper.mapTaskStatus(hdr.taskStatus)
                if let acts = hdr.allowedActions, !acts.isEmpty {
                    tasks[idx].allowedActions = acts
                }
            }
            if let td = detail?.taskDetail {
                tasks[idx].demandText = td.demandText ?? td.designRequirement ?? td.remark ?? td.note ?? ""
                tasks[idx].specText = td.specText ?? td.sizeText ?? ""
                tasks[idx].materialText = [td.material, td.craftText].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: " · ")
                tasks[idx].categoryName = td.categoryName ?? ""
            }
            tasks[idx].detailLoaded = true
        }

        loadedBundle = bundle
        let extractedFiles = TaskMapper.extractFiles(from: bundle)
        taskFiles = extractedFiles
        taskTimeline = TaskMapper.mapEvents(events ?? [])

        // 优先加载成稿图片用于画板首屏展示
        let preferred = extractedFiles.first(where: { $0.isPreviewableImage && $0.roleLabel == "成稿" })
            ?? extractedFiles.first(where: { $0.isPreviewableImage })
        if let preferred {
            await loadPreviewImage(for: preferred, taskId: task.id)
        }
    }

    private func loadPreviewImage(for file: TaskFileEntry, taskId: String) async {
        activePreviewFile = file
        previewImageLoading = true
        defer { previewImageLoading = false }

        let cacheKey = "task-thumb-\(file.taskAssetId ?? 0)-\(file.name)"
        if let cached = await LocalMediaCache.shared.thumb(forKey: cacheKey) {
            let decoded = await Task.detached(priority: .userInitiated) {
                ImageDownsampler.decodeImage(from: cached, maxPixelSize: 1200)
            }.value
            if selectedTask?.id == taskId {
                previewImage = decoded
            }
            return
        }

        var urlStr: String? = file.previewUrl ?? file.downloadUrl
        if let assetId = file.taskAssetId, assetId > 0 {
            if let info = try? await coordinator.facade.tasks.getTaskAssetPreview(taskAssetId: assetId) {
                urlStr = info.previewUrl ?? info.downloadUrl ?? urlStr
            }
        }
        guard let urlStr, !urlStr.isEmpty else { return }
        if let data = try? await coordinator.facade.tasks.downloadBytes(urlString: urlStr), !data.isEmpty {
            await LocalMediaCache.shared.putThumb(key: cacheKey, data: data)
            let decoded = await Task.detached(priority: .userInitiated) {
                ImageDownsampler.decodeImage(from: data, maxPixelSize: 1200)
            }.value
            if selectedTask?.id == taskId {
                previewImage = decoded
            }
        }
    }

    private func openNativePreview(for file: TaskFileEntry, task: DesignTask) async {
        if coordinator.isDemoMode {
            previewRequest = NativeMediaPreviewRequest(
                title: task.title,
                fileName: file.name,
                previewURL: nil,
                fileSize: file.fileSize,
                deliveryChannel: "演示模式",
                cacheKey: "demo-task-\(task.id)-\(file.name)"
            )
            return
        }

        var previewStr = file.previewUrl
        var downloadStr = file.downloadUrl
        var fileSize = file.fileSize

        if let assetId = file.taskAssetId, assetId > 0 {
            if let prev = try? await coordinator.facade.tasks.getTaskAssetPreview(taskAssetId: assetId) {
                previewStr = prev.previewUrl ?? prev.downloadUrl ?? previewStr
                if let fs = prev.fileSize, fs > 0 { fileSize = fs }
            }
            if let dl = try? await coordinator.facade.tasks.getTaskAssetDownload(taskAssetId: assetId) {
                downloadStr = dl.downloadUrl ?? downloadStr
                if let fs = dl.fileSize, fs > 0 { fileSize = fs }
            }
        }

        let resolvedPreviewURL = await resolveAbsoluteURL(previewStr)
        let resolvedDownloadURL = await resolveAbsoluteURL(downloadStr)
        previewRequest = NativeMediaPreviewRequest(
            title: task.title,
            fileName: file.name,
            previewURL: resolvedPreviewURL,
            downloadURL: resolvedDownloadURL,
            fileSize: fileSize,
            deliveryChannel: settings.lanMediaAccelerationEnabled ? "设计任务（NAS 优先）" : "设计任务",
            cacheKey: "task-asset-\(file.taskAssetId ?? 0)-\(file.name)"
        )
    }

    private func resolveAbsoluteURL(_ raw: String?) async -> URL? {
        guard let raw = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !raw.isEmpty else { return nil }
        if raw.hasPrefix("http://") || raw.hasPrefix("https://") {
            return URL(string: raw)
        }
        let base = await coordinator.facade.transport.baseURL
        return URL(string: raw, relativeTo: base)?.absoluteURL
    }

    private func handleApproveAudit(task: DesignTask) async {
        if coordinator.isDemoMode {
            if let idx = tasks.firstIndex(where: { $0.id == task.id }) {
                tasks[idx].state = "已完成"
            }
            reviewNote = ""
            coordinator.showToast("任务 \(task.id) 已审核通过并定稿", symbol: "checkmark.seal.fill")
            return
        }

        isSubmittingDecision = true
        defer { isSubmittingDecision = false }
        do {
            _ = try await coordinator.facade.tasks.approveTaskAudit(
                taskId: task.backendId,
                expectedWorkflowRevision: task.workflowRevision,
                bundle: loadedBundle
            )
            reviewNote = ""
            coordinator.showToast("任务 \(task.id) 审核通过并定稿", symbol: "checkmark.seal.fill")
            await loadTasks()
        } catch {
            coordinator.showToast("审核通过失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }

    private func handleReturnToDesign(task: DesignTask) async {
        let reason = reviewNote.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !reason.isEmpty else { return }

        if coordinator.isDemoMode {
            if let idx = tasks.firstIndex(where: { $0.id == task.id }) {
                tasks[idx].state = "已退回"
            }
            reviewNote = ""
            coordinator.showToast("已退回任务 \(task.id)", symbol: "arrow.uturn.backward.circle.fill")
            return
        }

        isSubmittingDecision = true
        defer { isSubmittingDecision = false }
        do {
            _ = try await coordinator.facade.tasks.returnTaskToDesign(
                taskId: task.backendId,
                expectedWorkflowRevision: task.workflowRevision,
                reason: reason
            )
            reviewNote = ""
            coordinator.showToast("任务 \(task.id) 已退回修改", symbol: "checkmark.circle.fill")
            await loadTasks()
        } catch {
            coordinator.showToast("退回失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}

private struct NewDesignTaskSheet: View {
    @Bindable var coordinator: AppCoordinator
    let onCreated: () -> Void
    @Environment(\.dismiss) private var dismiss

    @State private var skuCode: String = ""
    @State private var productName: String = ""
    @State private var taskType: String = "new_design"
    @State private var specText: String = ""
    @State private var material: String = ""
    @State private var demandText: String = ""
    @State private var isSubmitting = false

    private var settings: AppSettings { coordinator.settings }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("发起新设计任务")
                .font(.title3.bold())

            Form {
                TextField("商品 SKU 编码", text: $skuCode, prompt: Text("例如 YB-CJB-001"))
                    .textFieldStyle(.roundedBorder)
                TextField("商品 / 任务名称", text: $productName, prompt: Text("请输入商品或设计主题名称"))
                    .textFieldStyle(.roundedBorder)
                Picker("任务类型", selection: $taskType) {
                    Text("新品设计").tag("new_design")
                    Text("改稿优化").tag("revision")
                    Text("详情页 / 主图").tag("detail_page")
                }
                TextField("尺寸规格", text: $specText, prompt: Text("可选，例如 800×800px / 印刷尺寸"))
                    .textFieldStyle(.roundedBorder)
                TextField("材质工艺", text: $material, prompt: Text("可选，例如 铜版纸 / UV 覆膜"))
                    .textFieldStyle(.roundedBorder)
                TextField("设计要求", text: $demandText, prompt: Text("请填写详细设计需求与注意事项"))
                    .textFieldStyle(.roundedBorder)
            }
            .formStyle(.grouped)
            .frame(height: 290)

            HStack {
                Spacer()
                Button("取消") { dismiss() }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                Button(isSubmitting ? "创建中…" : "创建任务") {
                    Task { await submit() }
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                .disabled(
                    isSubmitting
                    || productName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                    || demandText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                )
            }
        }
        .padding(22)
        .frame(width: 480)
    }

    private func submit() async {
        let sku = skuCode.trimmingCharacters(in: .whitespacesAndNewlines)
        let name = productName.trimmingCharacters(in: .whitespacesAndNewlines)
        let demand = demandText.trimmingCharacters(in: .whitespacesAndNewlines)

        if coordinator.isDemoMode {
            coordinator.showToast("演示模式：已创建设计任务「\(name)」", symbol: "checkmark.circle.fill")
            onCreated()
            dismiss()
            return
        }

        isSubmitting = true
        defer { isSubmitting = false }
        do {
            _ = try await coordinator.facade.tasks.createTask(
                skuCode: sku.isEmpty ? "CUSTOM" : sku,
                productName: name,
                taskType: taskType,
                demandText: demand,
                specText: specText.trimmingCharacters(in: .whitespacesAndNewlines),
                material: material.trimmingCharacters(in: .whitespacesAndNewlines)
            )
            coordinator.showToast("设计任务「\(name)」已创建", symbol: "checkmark.circle.fill")
            onCreated()
            dismiss()
        } catch {
            coordinator.showToast("创建任务失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}
