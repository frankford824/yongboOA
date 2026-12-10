import SwiftUI
import YongboCore

/// 设计任务中心（OaModule.tasks）：任务排序、状态筛选、审核流转与一键原生高清审稿预览。
public struct TaskCenterView: View {
    @Bindable var coordinator: AppCoordinator

    @State private var filterState: String = "全部"
    @State private var sortKey: String = TaskSortCatalog.defaultSort
    @State private var searchText: String = ""
    @State private var tasks: [DesignTask] = []
    @State private var selectedTaskId: String?
    @State private var previewRequest: NativeMediaPreviewRequest?
    @State private var reviewNote: String = ""

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private let states = ["全部", "待审核", "设计中", "已退回", "已完成"]

    private var filteredTasks: [DesignTask] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        return tasks.filter { task in
            let matchState = filterState == "全部" || task.state == filterState
            let matchQuery = q.isEmpty
                || task.title.localizedCaseInsensitiveContains(q)
                || task.id.localizedCaseInsensitiveContains(q)
                || task.shop.localizedCaseInsensitiveContains(q)
                || task.assignee.localizedCaseInsensitiveContains(q)
            return matchState && matchQuery
        }
    }

    private var selectedTask: DesignTask? {
        filteredTasks.first { $0.id == selectedTaskId } ?? filteredTasks.first
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            Divider().overlay(p.lineColor)

            HSplitView {
                leftQueuePane
                    .frame(minWidth: 300, idealWidth: 350, maxWidth: 440)

                rightWorkspacePane
                    .frame(minWidth: 500)
            }
        }
        .background(p.bgColor)
        .onAppear {
            if tasks.isEmpty {
                tasks = coordinator.homeTasks.isEmpty ? DemoDataSeeder.createSnapshot().tasks : coordinator.homeTasks
                selectedTaskId = tasks.first?.id
            }
        }
        .sheet(item: $previewRequest) { req in
            NativeMediaPreviewSheet(request: req, settings: settings) { msg, sym in
                coordinator.showToast(msg, symbol: sym)
            }
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text("设计任务")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                    .foregroundStyle(p.fgColor)
                Text("支持任务池抢单、多版审稿批注与原生高清画板预览")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.mutedColor)
            }
            Spacer()

            Picker("排序", selection: $sortKey) {
                ForEach(TaskSortCatalog.all) { opt in
                    Text(opt.label).tag(opt.key)
                }
            }
            .labelsHidden()
            .frame(width: 125)

            TextField("搜索任务号 / 标题 / 设计师…", text: $searchText)
                .textFieldStyle(.roundedBorder)
                .frame(width: 200)
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 14)
    }

    private var leftQueuePane: some View {
        VStack(spacing: 0) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 6) {
                    ForEach(states, id: \.self) { st in
                        let selected = filterState == st
                        Button(st) {
                            filterState = st
                        }
                        .buttonStyle(.plain)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: selected ? .semibold : .regular))
                        .foregroundStyle(selected ? p.accentColor : p.subColor)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(selected ? p.accentSoftColor : p.cardColor, in: Capsule())
                    }
                }
                .padding(10)
            }

            Divider().overlay(p.lineColor)

            ScrollView {
                LazyVStack(spacing: 8) {
                    ForEach(filteredTasks) { task in
                        let selected = selectedTask?.id == task.id
                        Button {
                            selectedTaskId = task.id
                        } label: {
                            VStack(alignment: .leading, spacing: 6) {
                                HStack {
                                    Text(task.title)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                        .foregroundStyle(p.fgColor)
                                        .lineLimit(1)
                                    Spacer()
                                    YongboStatusPill(task.state, tone: tone(for: task.state), settings: settings)
                                }
                                HStack {
                                    Text("\(task.id) · \(task.shop) · \(task.assignee)")
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                        .foregroundStyle(p.mutedColor)
                                        .lineLimit(1)
                                    Spacer()
                                    Text("v\(task.version) · \(task.dueLabel)")
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                        .foregroundStyle(p.subColor)
                                }
                            }
                            .padding(12)
                            .background(selected ? p.accentSoftColor : p.cardColor, in: RoundedRectangle(cornerRadius: 11))
                            .overlay(
                                RoundedRectangle(cornerRadius: 11)
                                    .strokeBorder(selected ? p.accentColor : p.lineColor, lineWidth: selected ? 1.3 : 0.75)
                            )
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(10)
            }
        }
        .background(p.feedColor.opacity(0.45))
    }

    private var rightWorkspacePane: some View {
        Group {
            if let task = selectedTask {
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) {
                        HStack(alignment: .top) {
                            VStack(alignment: .leading, spacing: 6) {
                                HStack(spacing: 8) {
                                    Text(task.title)
                                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(20), weight: .bold))
                                        .foregroundStyle(p.fgColor)
                                    YongboStatusPill(task.state, tone: tone(for: task.state), settings: settings)
                                    YongboStatusPill("v\(task.version)", tone: .accent, settings: settings)
                                }
                                Text("\(task.id) · \(task.shop) · 负责人 \(task.assignee) · 截止 \(task.dueLabel)")
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                                    .foregroundStyle(p.mutedColor)
                            }
                            Spacer()

                            Button {
                                previewRequest = NativeMediaPreviewRequest(
                                    title: task.title,
                                    fileName: "\(task.shortTitle)-v\(task.version).psd",
                                    previewURL: URL(string: "https://example.invalid/demo"),
                                    fileSize: 25_400_000,
                                    deliveryChannel: settings.lanMediaAccelerationEnabled ? "内网 NAS 加速" : "云端",
                                    cacheKey: "task-\(task.id)-v\(task.version)"
                                )
                            } label: {
                                Label("高清审稿预览", systemImage: "eye.fill")
                            }
                            .buttonStyle(.glassProminent)
                        }

                        VStack(alignment: .leading, spacing: 10) {
                            Text("稿件与源文件")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                .foregroundStyle(p.subColor)

                            let files = [
                                ("主视觉-v\(task.version).psd", Int64(24_800_000), "设计源文件"),
                                ("成品预览图-v\(task.version).png", Int64(4_200_000), "高清预览"),
                                ("印刷刀版-v\(task.version).pdf", Int64(1_850_000), "矢量刀版")
                            ]

                            ForEach(files, id: \.0) { file in
                                HStack {
                                    Image(systemName: "doc.richtext")
                                        .foregroundStyle(p.accentColor)
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(file.0)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .medium))
                                            .foregroundStyle(p.fgColor)
                                        Text("\(file.2) · \(ApiValueHelpers.formatBytes(file.1))")
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                            .foregroundStyle(p.mutedColor)
                                    }
                                    Spacer()
                                    Button("预览") {
                                        previewRequest = NativeMediaPreviewRequest(
                                            title: task.title,
                                            fileName: file.0,
                                            previewURL: file.0.hasSuffix(".pdf") ? nil : URL(string: "https://example.invalid/demo"),
                                            fileSize: file.1,
                                            deliveryChannel: settings.lanMediaAccelerationEnabled ? "内网 NAS 加速" : "云端",
                                            cacheKey: "task-\(task.id)-\(file.0)"
                                        )
                                    }
                                    .buttonStyle(.glass)
                                }
                                .padding(10)
                                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10))
                            }
                        }
                        .padding(16)
                        .yongboSurface(settings: settings, cornerRadius: 14)

                        VStack(alignment: .leading, spacing: 10) {
                            Text("审核流转与意见")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                .foregroundStyle(p.subColor)

                            TextField("输入审稿意见或修改要求…", text: $reviewNote)
                                .textFieldStyle(.roundedBorder)

                            HStack(spacing: 10) {
                                Button {
                                    updateTaskState(task.id, to: "已完成")
                                } label: {
                                    Label("审核通过", systemImage: "checkmark.circle.fill")
                                }
                                .buttonStyle(.glassProminent)

                                Button(role: .destructive) {
                                    updateTaskState(task.id, to: "已退回")
                                } label: {
                                    Label("退回修改", systemImage: "arrow.uturn.backward")
                                }
                                .buttonStyle(.glass)

                                Button {
                                    updateTaskState(task.id, to: "待审核")
                                } label: {
                                    Label("提交新版本", systemImage: "arrow.up.circle")
                                }
                                .buttonStyle(.glass)
                            }
                        }
                        .padding(16)
                        .yongboSurface(settings: settings, cornerRadius: 14)
                    }
                    .padding(24)
                }
            } else {
                YongboEmptyStateCard(
                    symbol: "checklist",
                    title: "暂无设计任务",
                    detail: "请从左侧选择任务或切换筛选条件。",
                    settings: settings
                )
                .padding(28)
            }
        }
        .background(p.bgColor)
    }

    private func tone(for state: String) -> SemanticTone {
        switch state {
        case "已退回": .bad
        case "待审核": .gold
        case "已完成": .good
        default: .accent
        }
    }

    private func updateTaskState(_ id: String, to newState: String) {
        if let idx = tasks.firstIndex(where: { $0.id == id }) {
            tasks[idx].state = newState
            if newState == "待审核" {
                tasks[idx].version += 1
            }
        }
        reviewNote = ""
        coordinator.showToast("任务 \(id) 状态已更新为「\(newState)」", symbol: "checkmark.circle.fill")
    }
}
