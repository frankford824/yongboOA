import AppKit
import SwiftUI
import UniformTypeIdentifiers
import YongboCore

/// Finder 风格三栏资产工作台（对齐 48a1aa5 & a251e4f 全部 11 项服务端新接口）：
/// - 双模式复用：`.materialLibrary`（成品素材库 OaModule.assets）与 `.customDelivery`（定制交稿台 OaModule.delivery）；
/// - 左侧支持多目录筛选（`dir_ids`），中间支持网格/列表视图 + 面包屑 + 补录日期/来源/删除溯源切换；
/// - 右侧集成详情面板、本地文件/整文件夹拖拽上传（`DriveUploadPlanner` 计件分组 + 单条独立难度等级）与原生多媒体预览。
public struct AssetWorkbenchView: View {
    public enum LayoutMode: String, CaseIterable, Identifiable {
        case grid = "网格"
        case list = "列表"
        public var id: String { rawValue }
    }

    public enum MaterialBrowseTab: String, CaseIterable, Identifiable {
        case browse = "目录浏览"
        case systemSearch = "系统检索"
        case clientMaterials = "客户端素材"
        public var id: String { rawValue }
    }

    let mode: AssetWorkbenchMode
    @Bindable var coordinator: AppCoordinator

    @State private var layoutMode: LayoutMode = .grid
    @State private var materialBrowseTab: MaterialBrowseTab = .browse
    @State private var directories: [AssetDirectoryNodeDTO] = []
    @State private var selectedDirIds: Set<Int64> = []
    @State private var items: [AssetExplorerItemDTO] = []
    @State private var selectedItemId: Int64?
    @State private var searchText: String = ""
    @State private var operationSourceFilter: String = "all"
    @State private var supplementDateFilter: String = ""
    @State private var showDeletionsOnly: Bool = false
    @State private var uploadQueue: [LocalUploadCandidate] = []
    @State private var isUploading = false
    @State private var previewRequest: NativeMediaPreviewRequest?
    @State private var isDropTargeted = false
    @State private var isLoading = false
    @State private var loadError: String?
    @State private var materialFolderPath: String = ""

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var filteredItems: [AssetExplorerItemDTO] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        let dateQ = supplementDateFilter.trimmingCharacters(in: .whitespacesAndNewlines)
        return items.filter { item in
            let matchDelete = showDeletionsOnly ? item.isDeleted : !item.isDeleted
            let matchDir: Bool = {
                if mode == .materialLibrary || showDeletionsOnly { return true }
                return selectedDirIds.isEmpty || selectedDirIds.contains(item.directoryId)
            }()
            let matchSource = mode == .materialLibrary || operationSourceFilter == "all" || item.operationSource == operationSourceFilter
            let matchDate = dateQ.isEmpty || (item.supplementDate?.contains(dateQ) == true)
            let matchSearch = q.isEmpty
                || item.fileName.localizedCaseInsensitiveContains(q)
                || item.uploaderName.localizedCaseInsensitiveContains(q)
                || item.directoryName.localizedCaseInsensitiveContains(q)
            return matchDelete && matchDir && matchSource && matchDate && matchSearch
        }
    }

    private var selectedItem: AssetExplorerItemDTO? {
        filteredItems.first { $0.id == selectedItemId } ?? filteredItems.first
    }

    private var shouldShowRightInspector: Bool {
        selectedItem != nil || (mode == .customDelivery && !uploadQueue.isEmpty)
    }

    private var breadcrumbPath: String {
        if mode == .materialLibrary {
            if materialBrowseTab != .browse {
                return "\(mode.title) / \(materialBrowseTab.rawValue)"
            }
            return materialFolderPath.isEmpty ? "\(mode.title) / 根目录" : "\(mode.title) / \(materialFolderPath)"
        }
        if showDeletionsOnly {
            return "\(mode.title) / 删除溯源记录"
        }
        if selectedDirIds.isEmpty {
            return "\(mode.title) / 全部目录"
        }
        let names = directories.filter { selectedDirIds.contains($0.id) }.map(\.name)
        return "\(mode.title) / \(names.joined(separator: " + "))"
    }

    private var loadTriggerId: String {
        let dirKey = selectedDirIds.sorted().map(String.init).joined(separator: ",")
        return "\(mode.rawValue)|\(coordinator.isDemoMode)|\(materialBrowseTab.rawValue)|\(materialFolderPath)|\(showDeletionsOnly)|\(operationSourceFilter)|\(dirKey)"
    }

    public var body: some View {
        VStack(spacing: 0) {
            explorerToolbar
            filterSubbar
            Divider().overlay(p.lineColor)

            HStack(spacing: 0) {
                if mode == .customDelivery || materialBrowseTab == .browse {
                    directoryTreeSidebar
                        .frame(width: 224)
                        .frame(maxHeight: .infinity)

                    Rectangle().fill(p.lineColor).frame(width: 1)
                }

                centerExplorerPane
                    .frame(maxWidth: .infinity, maxHeight: .infinity)

                if shouldShowRightInspector {
                    Rectangle().fill(p.lineColor).frame(width: 1)

                    rightInspectorPane
                        .frame(width: 320)
                        .frame(maxHeight: .infinity)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(p.bgColor)
        .task(id: loadTriggerId) {
            await loadExplorerData()
        }
        .sheet(item: $previewRequest) { req in
            NativeMediaPreviewSheet(request: req, settings: settings) { msg, sym in
                coordinator.showToast(msg, symbol: sym)
            }
        }
    }

    private var explorerToolbar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 8) {
                    Text(mode.title)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .bold))
                        .foregroundStyle(p.fgColor)
                    YongboStatusPill(
                        settings.lanMediaAccelerationEnabled ? "内网 NAS 加速" : "云端直连",
                        tone: settings.lanMediaAccelerationEnabled ? .good : .accent,
                        settings: settings,
                        icon: settings.lanMediaAccelerationEnabled ? "bolt.horizontal.fill" : "icloud.fill"
                    )
                }
                Text(breadcrumbPath)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            Picker("视图", selection: $layoutMode) {
                Image(systemName: "square.grid.2x2").tag(LayoutMode.grid)
                Image(systemName: "list.bullet").tag(LayoutMode.list)
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 84)

            TextField("搜索文件名 / 上传人…", text: $searchText)
                .textFieldStyle(.roundedBorder)
                .frame(width: 175)
                .onSubmit {
                    Task { await loadExplorerData() }
                }

            Button {
                Task { await loadExplorerData() }
            } label: {
                Label(isLoading ? "同步中…" : "刷新", systemImage: "arrow.clockwise")
            }
            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
            .disabled(isLoading)

            if mode == .customDelivery {
                Button {
                    pickLocalFilesOrFolders()
                } label: {
                    Label("上传文件/目录", systemImage: "arrow.up.doc.fill")
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
            }

            Button {
                exportLedgerXlsx()
            } label: {
                Label("导出台账", systemImage: "tablecells")
            }
            .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
        }
        .padding(.horizontal, 20)
        .padding(.top, 14)
        .padding(.bottom, 8)
    }

    private var filterSubbar: some View {
        HStack(spacing: 10) {
            if mode == .materialLibrary {
                Picker("浏览方式", selection: $materialBrowseTab) {
                    ForEach(MaterialBrowseTab.allCases) { tab in
                        Text(tab.rawValue).tag(tab)
                    }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 260)

                if materialBrowseTab == .browse && !materialFolderPath.isEmpty {
                    Button {
                        let parent = (materialFolderPath as NSString).deletingLastPathComponent
                        materialFolderPath = parent == "/" || parent == "." ? "" : parent
                    } label: {
                        Label("返回上级", systemImage: "arrow.up.left")
                    }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                }
            } else {
                Picker("来源", selection: $operationSourceFilter) {
                    Text("全部来源").tag("all")
                    Text("客户端直传").tag("client_upload")
                    Text("员工自助补录").tag("self_supplement")
                    Text("任务归档").tag("task_archive")
                }
                .labelsHidden()
                .frame(width: 130)

                TextField("补录日期（如 2026-12）", text: $supplementDateFilter)
                    .textFieldStyle(.roundedBorder)
                    .frame(width: 165)
                    .onSubmit { Task { await loadExplorerData() } }

                Toggle("仅看删除溯源", isOn: $showDeletionsOnly)
                    .toggleStyle(.switch)
                    .controlSize(.small)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
            }

            Spacer()

            if mode == .customDelivery && !selectedDirIds.isEmpty {
                Button("清除多目录筛选（\(selectedDirIds.count)）") {
                    selectedDirIds.removeAll()
                }
                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
            }
        }
        .padding(.horizontal, 20)
        .padding(.bottom, 10)
    }

    private var directoryTreeSidebar: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text(mode == .materialLibrary ? "素材目录" : "目录筛选（支持多选）")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .semibold))
                    .foregroundStyle(p.mutedColor)
                Spacer()
            }
            .padding(.horizontal, 12)
            .padding(.top, 10)

            ScrollView {
                VStack(spacing: 4) {
                    let isRootActive = mode == .materialLibrary ? materialFolderPath.isEmpty : selectedDirIds.isEmpty
                    Button {
                        if mode == .materialLibrary {
                            materialFolderPath = ""
                        } else {
                            selectedDirIds.removeAll()
                        }
                    } label: {
                        HStack {
                            Image(systemName: "folder.fill")
                                .foregroundStyle(isRootActive ? p.accentColor : p.subColor)
                            Text(mode == .materialLibrary ? "根目录" : "全部目录")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: isRootActive ? .semibold : .regular))
                                .foregroundStyle(p.fgColor)
                            Spacer()
                            Text("\(items.count)")
                                .font(.caption)
                                .foregroundStyle(p.mutedColor)
                        }
                        .padding(.horizontal, 10)
                        .padding(.vertical, 7)
                        .background(isRootActive ? p.accentSoftColor : Color.clear, in: RoundedRectangle(cornerRadius: 8))
                    }
                    .buttonStyle(.plain)

                    ForEach(directories) { dir in
                        let checked = mode == .materialLibrary
                            ? materialFolderPath == dir.path
                            : selectedDirIds.contains(dir.id)
                        Button {
                            if mode == .materialLibrary {
                                materialFolderPath = dir.path
                            } else {
                                if checked { selectedDirIds.remove(dir.id) } else { selectedDirIds.insert(dir.id) }
                            }
                        } label: {
                            HStack(spacing: 8) {
                                if mode == .customDelivery {
                                    Image(systemName: checked ? "checkmark.square.fill" : "square")
                                        .foregroundStyle(checked ? p.accentColor : p.mutedColor)
                                }
                                Image(systemName: "folder")
                                    .foregroundStyle(checked ? p.accentColor : p.subColor)
                                Text(dir.name)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: checked ? .semibold : .regular))
                                    .foregroundStyle(p.fgColor)
                                    .lineLimit(1)
                                Spacer()
                                Text("\(dir.itemCount)")
                                    .font(.caption)
                                    .foregroundStyle(p.mutedColor)
                            }
                            .padding(.horizontal, 10)
                            .padding(.vertical, 7)
                            .background(checked ? p.accentSoftColor : Color.clear, in: RoundedRectangle(cornerRadius: 8))
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.horizontal, 8)
            }
        }
        .background(p.feedColor.opacity(0.5))
    }

    private var centerExplorerPane: some View {
        ScrollView {
            if isLoading && items.isEmpty {
                VStack(spacing: 12) {
                    ProgressView()
                    Text("正在同步\(mode.title)数据…")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                        .foregroundStyle(p.mutedColor)
                }
                .frame(maxWidth: .infinity)
                .padding(60)
            } else if let loadError, items.isEmpty {
                VStack(spacing: 14) {
                    YongboEmptyStateCard(
                        symbol: "exclamationmark.triangle.fill",
                        title: "\(mode.title)加载失败",
                        detail: loadError,
                        settings: settings
                    )
                    Button {
                        Task { await loadExplorerData() }
                    } label: {
                        Label("重新加载", systemImage: "arrow.clockwise")
                    }
                    .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                }
                .padding(28)
            } else if filteredItems.isEmpty {
                YongboEmptyStateCard(
                    symbol: showDeletionsOnly ? "trash.slash" : "folder",
                    title: showDeletionsOnly ? "暂无删除溯源记录" : "当前目录下暂无文件",
                    detail: mode == .customDelivery
                        ? "可将本地作品文件夹直接拖入此处，或点击右上角「上传文件/目录」，系统会自动过滤 .DS_Store 并按顶层作品分组上传。"
                        : "请切换上方「目录浏览 / 系统检索 / 客户端素材」或输入关键词检索。",
                    settings: settings
                )
                .padding(28)
            } else if layoutMode == .grid {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 168), spacing: 14)], spacing: 14) {
                    ForEach(filteredItems) { item in
                        gridCard(item)
                    }
                }
                .padding(18)
            } else {
                LazyVStack(spacing: 0) {
                    ForEach(filteredItems) { item in
                        listRow(item)
                        Divider().overlay(p.lineColor.opacity(0.5))
                    }
                }
                .padding(14)
            }
        }
        .background(isDropTargeted ? p.accentSoftColor.opacity(0.5) : p.bgColor)
        .onDrop(of: [.fileURL], isTargeted: $isDropTargeted) { providers in
            handleFileDrop(providers)
            return true
        }
    }

    private func gridCard(_ item: AssetExplorerItemDTO) -> some View {
        let selected = selectedItem?.id == item.id
        return Button {
            selectedItemId = item.id
        } label: {
            VStack(alignment: .leading, spacing: 8) {
                ZStack {
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .fill(p.feedColor)
                        .frame(height: 108)

                    VStack(spacing: 6) {
                        Image(systemName: symbolForExt(item.fileExt))
                            .font(.system(size: 32))
                            .foregroundStyle(item.isDeleted ? p.badColor : p.accentColor)
                            .symbolRenderingMode(.hierarchical)
                        Text(item.fileExt.uppercased())
                            .font(.system(size: 10, weight: .bold, design: .monospaced))
                            .foregroundStyle(p.mutedColor)
                    }
                }

                Text(item.fileName)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                    .lineLimit(1)

                HStack {
                    YongboStatusPill(item.difficultyLevel, tone: item.difficultyLevel == "高难" ? .gold : .neutral, settings: settings)
                    Spacer()
                    Text(ApiValueHelpers.formatBytes(item.fileSize))
                        .font(.caption2)
                        .foregroundStyle(p.mutedColor)
                }
            }
            .padding(10)
            .background(selected ? p.accentSoftColor : p.cardColor, in: RoundedRectangle(cornerRadius: 13))
            .overlay(
                RoundedRectangle(cornerRadius: 13)
                    .strokeBorder(selected ? p.accentColor : p.lineColor, lineWidth: selected ? 1.5 : 0.75)
            )
        }
        .buttonStyle(.plain)
        .simultaneousGesture(TapGesture(count: 2).onEnded {
            openPreview(item)
        })
    }

    private func listRow(_ item: AssetExplorerItemDTO) -> some View {
        let selected = selectedItem?.id == item.id
        return Button {
            selectedItemId = item.id
        } label: {
            HStack(spacing: 10) {
                Image(systemName: symbolForExt(item.fileExt))
                    .foregroundStyle(p.accentColor)
                    .frame(width: 22)
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.fileName)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .medium))
                        .foregroundStyle(p.fgColor)
                        .lineLimit(1)
                    Text("\(item.directoryName) · \(item.uploaderName) · \(item.uploadedAt)")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                        .foregroundStyle(p.mutedColor)
                }
                Spacer()
                YongboStatusPill(item.difficultyLevel, tone: .neutral, settings: settings)
                Text(ApiValueHelpers.formatBytes(item.fileSize))
                    .font(.system(size: 11.5, design: .monospaced))
                    .foregroundStyle(p.subColor)
                    .frame(width: 72, alignment: .trailing)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 8)
            .background(selected ? p.accentSoftColor : Color.clear, in: RoundedRectangle(cornerRadius: 8))
        }
        .buttonStyle(.plain)
    }

    private var rightInspectorPane: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                if let item = selectedItem {
                    VStack(alignment: .leading, spacing: 10) {
                        HStack {
                            Image(systemName: symbolForExt(item.fileExt))
                                .font(.title2)
                                .foregroundStyle(p.accentColor)
                            Text(item.fileName)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .bold))
                                .foregroundStyle(p.fgColor)
                                .lineLimit(2)
                        }

                        HStack(spacing: 8) {
                            Button {
                                openPreview(item)
                            } label: {
                                Label("原生高清预览", systemImage: "eye.fill")
                                    .frame(maxWidth: .infinity)
                            }
                            .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                        }

                        VStack(spacing: 6) {
                            metaRow("所属目录", item.directoryName)
                            metaRow("文件大小", ApiValueHelpers.formatBytes(item.fileSize))
                            metaRow("难度等级", item.difficultyLevel)
                            metaRow("来源渠道", sourceLabel(item.operationSource))
                            metaRow("上传人员", item.uploaderName)
                            if let sup = item.supplementDate, !sup.isEmpty {
                                metaRow("补录日期", sup)
                            }
                            if item.isDeleted {
                                metaRow("删除操作人", item.deletedBy ?? "—")
                                metaRow("删除原因", item.deleteReason ?? "—")
                            }
                        }
                        .padding(12)
                        .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10))
                    }
                }

                if mode == .customDelivery {
                    Divider().overlay(p.lineColor)
                    uploadQueueSection
                }
            }
            .padding(16)
        }
        .background(p.cardColor)
    }

    private var uploadQueueSection: some View {
        let groups = DriveUploadPlanner.groupByTopLevelWork(uploadQueue)
        return VStack(alignment: .leading, spacing: 10) {
            HStack {
                Label("传输与计件分组队列", systemImage: "tray.and.arrow.up.fill")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .bold))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Text("\(groups.count) 组作品")
                    .font(.caption)
                    .foregroundStyle(p.accentColor)
            }

            if uploadQueue.isEmpty {
                Text("拖拽文件或整文件夹到中间区域，自动按顶层作品分组并支持单条独立设置难度等级。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                    .foregroundStyle(p.mutedColor)
                    .padding(12)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10))
            } else {
                ForEach($uploadQueue) { $candidate in
                    VStack(alignment: .leading, spacing: 6) {
                        Text(candidate.relativePath)
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .medium))
                            .foregroundStyle(p.fgColor)
                            .lineLimit(1)
                        HStack {
                            Text(ApiValueHelpers.formatBytes(candidate.sizeBytes))
                                .font(.caption2)
                                .foregroundStyle(p.mutedColor)
                            Spacer()
                            Picker("难度", selection: $candidate.difficultyLevel) {
                                Text("简单").tag("简单")
                                Text("标准").tag("标准")
                                Text("高难").tag("高难")
                            }
                            .pickerStyle(.segmented)
                            .labelsHidden()
                            .frame(width: 145)
                        }
                    }
                    .padding(10)
                    .background(p.feedColor, in: RoundedRectangle(cornerRadius: 9))
                }

                Button {
                    Task { await commitUploadQueue() }
                } label: {
                    Label(
                        isUploading ? "正在上传并提交…" : "提交上传（\(uploadQueue.count) 文件 / \(groups.count) 组）",
                        systemImage: isUploading ? "arrow.triangle.2.circlepath" : "icloud.and.arrow.up.fill"
                    )
                    .frame(maxWidth: .infinity)
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                .disabled(isUploading)
            }
        }
    }

    private func metaRow(_ k: String, _ v: String) -> some View {
        HStack {
            Text(k)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                .foregroundStyle(p.mutedColor)
            Spacer()
            Text(v)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .medium))
                .foregroundStyle(p.fgColor)
                .lineLimit(1)
        }
    }

    private func symbolForExt(_ ext: String) -> String {
        switch ext.lowercased() {
        case "psd", "ai", "psb": "paintbrush.pointed.fill"
        case "pdf": "doc.richtext.fill"
        case "mp4", "mov": "film.fill"
        case "png", "jpg", "jpeg", "webp": "photo.fill"
        default: "doc.fill"
        }
    }

    private func sourceLabel(_ src: String) -> String {
        switch src {
        case "client_upload": "客户端直传"
        case "self_supplement": "员工自助补录"
        case "task_archive": "任务归档"
        default: src
        }
    }

    private func openPreview(_ item: AssetExplorerItemDTO) {
        if coordinator.isDemoMode {
            previewRequest = NativeMediaPreviewRequest(
                title: item.fileName,
                fileName: item.fileName,
                previewURL: nil,
                downloadURL: nil,
                fileSize: item.fileSize,
                deliveryChannel: "演示模式",
                cacheKey: "demo-asset-\(item.id)-\(item.fileName)"
            )
            return
        }

        Task {
            var prevStr = item.previewUrl
            var dlStr = item.downloadUrl
            if mode == .customDelivery {
                if let pInfo = try? await coordinator.facade.tasksAndAssets.getDriveFilePreview(fileId: item.id) {
                    prevStr = pInfo.previewUrl ?? pInfo.downloadUrl ?? prevStr
                }
                if let dInfo = try? await coordinator.facade.tasksAndAssets.getDriveFileDownload(fileId: item.id) {
                    dlStr = dInfo.downloadUrl ?? dlStr
                }
            } else {
                if let pInfo = try? await coordinator.facade.tasksAndAssets.getSystemAssetPreview(assetId: item.id) {
                    prevStr = pInfo.previewUrl ?? pInfo.downloadUrl ?? prevStr
                }
                if let dInfo = try? await coordinator.facade.tasksAndAssets.getSystemAssetDownload(assetId: item.id) {
                    dlStr = dInfo.downloadUrl ?? dlStr
                }
            }
            let base = await coordinator.facade.transport.baseURL
            func absURL(_ raw: String?) -> URL? {
                guard let s = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !s.isEmpty else { return nil }
                if s.hasPrefix("http://") || s.hasPrefix("https://") { return URL(string: s) }
                return URL(string: s, relativeTo: base)?.absoluteURL
            }
            previewRequest = NativeMediaPreviewRequest(
                title: item.fileName,
                fileName: item.fileName,
                previewURL: absURL(prevStr),
                downloadURL: absURL(dlStr),
                fileSize: item.fileSize,
                deliveryChannel: settings.lanMediaAccelerationEnabled ? "内网 NAS 优先" : "云端直连",
                cacheKey: "\(mode.rawValue)-\(item.id)-\(item.fileName)"
            )
        }
    }

    private func pickLocalFilesOrFolders() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = true
        if panel.runModal() == .OK {
            let scanned = DriveUploadPlanner.scanLocalURLs(panel.urls)
            uploadQueue.append(contentsOf: scanned)
            coordinator.showToast("已扫描加入 \(scanned.count) 个有效文件（已过滤系统杂项）", symbol: "folder.badge.plus")
        }
    }

    private func handleFileDrop(_ providers: [NSItemProvider]) {
        for provider in providers {
            _ = provider.loadObject(ofClass: URL.self) { url, _ in
                guard let url else { return }
                let scanned = DriveUploadPlanner.scanLocalURLs([url])
                Task { @MainActor in
                    uploadQueue.append(contentsOf: scanned)
                    coordinator.showToast("拖入解析 \(scanned.count) 个文件", symbol: "tray.and.arrow.down.fill")
                }
            }
        }
    }

    private func commitUploadQueue() async {
        guard !uploadQueue.isEmpty else { return }
        if coordinator.isDemoMode {
            let nowId = (items.map(\.id).max() ?? 1000) + 1
            for (idx, candidate) in uploadQueue.enumerated() {
                let ext = candidate.fullURL.pathExtension
                items.insert(
                    AssetExplorerItemDTO(
                        id: nowId + Int64(idx),
                        directoryId: selectedDirIds.first ?? (directories.first?.id ?? 1),
                        directoryName: directories.first(where: { $0.id == (selectedDirIds.first ?? 1) })?.name ?? "默认目录",
                        fileName: candidate.displayName,
                        fileExt: ext.isEmpty ? "bin" : ext,
                        fileSize: candidate.sizeBytes,
                        uploaderName: coordinator.currentUserDisplayName,
                        difficultyLevel: candidate.difficultyLevel,
                        operationSource: "client_upload",
                        uploadedAt: "刚刚"
                    ),
                    at: 0
                )
            }
            let uploadedCount = uploadQueue.count
            uploadQueue.removeAll()
            coordinator.showToast("演示模式：已完成 \(uploadedCount) 个文件上传与计件归档", symbol: "checkmark.circle.fill")
            return
        }

        isUploading = true
        defer { isUploading = false }
        let targetDirId = selectedDirIds.first(where: { $0 > 0 })
        do {
            let count = try await coordinator.facade.tasksAndAssets.uploadAndSubmitCandidates(
                uploadQueue,
                uploadDirectoryId: targetDirId
            )
            uploadQueue.removeAll()
            coordinator.showToast("已上传并提交 \(count) 个文件至服务器", symbol: "checkmark.circle.fill")
            await loadExplorerData()
        } catch {
            coordinator.showToast("上传失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }

    private func exportLedgerXlsx() {
        let headers = ["文件ID", "文件名", "目录", "大小(字节)", "难度等级", "来源", "上传人", "补录日期", "上传时间"]
        let rows = filteredItems.map {
            ["\($0.id)", $0.fileName, $0.directoryName, "\($0.fileSize)", $0.difficultyLevel, sourceLabel($0.operationSource), $0.uploaderName, $0.supplementDate ?? "", $0.uploadedAt]
        }
        do {
            let data = try SpreadsheetExportHelper.buildXlsx(sheets: [
                SheetSpec(name: showDeletionsOnly ? "删除溯源" : "\(mode.title)台账", headers: headers, rows: rows)
            ])
            let panel = NSSavePanel()
            panel.nameFieldStringValue = "\(mode.title)台账.xlsx"
            if let ut = UTType(filenameExtension: "xlsx") { panel.allowedContentTypes = [ut] }
            if panel.runModal() == .OK, let url = panel.url {
                try data.write(to: url, options: .atomic)
                coordinator.showToast("台账已导出至 \(url.lastPathComponent)", symbol: "checkmark.circle.fill")
            }
        } catch {
            coordinator.showToast("导出失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }

    private func loadExplorerData() async {
        loadError = nil
        if coordinator.isDemoMode {
            directories = [
                AssetDirectoryNodeDTO(id: 1, name: "山野旗舰店 · 2026 春季", path: "/山野旗舰店/2026春季", itemCount: 3),
                AssetDirectoryNodeDTO(id: 2, name: "花间设计店 · 婚礼定制", path: "/花间设计店/婚礼定制", itemCount: 2),
                AssetDirectoryNodeDTO(id: 3, name: "漫游工作室 · 露营周边", path: "/漫游工作室/露营周边", itemCount: 1)
            ]
            items = [
                AssetExplorerItemDTO(id: 101, directoryId: 1, directoryName: "山野旗舰店 · 2026 春季", fileName: "山野春季主视觉-v4.psd", fileExt: "psd", fileSize: 25_400_000, uploaderName: "林禾", difficultyLevel: "高难", operationSource: "task_archive", uploadedAt: "今天 14:18"),
                AssetExplorerItemDTO(id: 102, directoryId: 1, directoryName: "山野旗舰店 · 2026 春季", fileName: "春季主图成片.png", fileExt: "png", fileSize: 4_820_000, uploaderName: "林禾", difficultyLevel: "标准", operationSource: "client_upload", uploadedAt: "今天 13:50"),
                AssetExplorerItemDTO(id: 103, directoryId: 2, directoryName: "花间设计店 · 婚礼定制", fileName: "婚礼迎宾牌印刷刀版.pdf", fileExt: "pdf", fileSize: 2_140_000, uploaderName: "周墨", difficultyLevel: "标准", operationSource: "self_supplement", supplementDate: "2026-12-09", uploadedAt: "昨天 17:30"),
                AssetExplorerItemDTO(id: 104, directoryId: 2, directoryName: "花间设计店 · 婚礼定制", fileName: "迎宾牌展示短视频.mp4", fileExt: "mp4", fileSize: 18_600_000, uploaderName: "沈青", difficultyLevel: "高难", operationSource: "client_upload", uploadedAt: "昨天 11:05"),
                AssetExplorerItemDTO(id: 105, directoryId: 3, directoryName: "漫游工作室 · 露营周边", fileName: "露营指引牌-精修.ai", fileExt: "ai", fileSize: 9_310_000, uploaderName: "周墨", difficultyLevel: "简单", operationSource: "client_upload", uploadedAt: "12-07 16:40"),
                AssetExplorerItemDTO(id: 106, directoryId: 1, directoryName: "山野旗舰店 · 2026 春季", fileName: "旧版作废草稿-v1.psd", fileExt: "psd", fileSize: 14_200_000, uploaderName: "林禾", difficultyLevel: "标准", operationSource: "client_upload", uploadedAt: "12-05 10:12", isDeleted: true, deletedBy: "沈青", deleteReason: "已由 v4 定稿替换")
            ]
            selectedItemId = items.first?.id
            return
        }

        isLoading = true
        defer { isLoading = false }
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)

        do {
            if mode == .customDelivery {
                if showDeletionsOnly {
                    let deleted = try await coordinator.facade.tasksAndAssets.listDeletionItems(
                        date: supplementDateFilter.trimmingCharacters(in: .whitespacesAndNewlines)
                    )
                    items = deleted
                } else {
                    var dirsLoaded: [AssetDirectoryNodeDTO] = directories
                    if let d = try? await coordinator.facade.tasksAndAssets.listDriveDirectories() {
                        dirsLoaded = d
                    }
                    let files = try await coordinator.facade.tasksAndAssets.listDriveItems(
                        dirIds: Array(selectedDirIds),
                        operationSource: operationSourceFilter == "all" ? nil : operationSourceFilter,
                        supplementDate: supplementDateFilter.isEmpty ? nil : supplementDateFilter,
                        query: q.isEmpty ? nil : q
                    )
                    directories = dirsLoaded
                    items = files
                }
            } else {
                func mapMaterialRows(_ rows: [SystemAssetRowDTO]) -> [AssetExplorerItemDTO] {
                    rows.map { row in
                        let name = row.displayName
                        let ext = (name as NSString).pathExtension.lowercased()
                        return AssetExplorerItemDTO(
                            id: row.id,
                            directoryId: 0,
                            directoryName: row.sourceLabel ?? row.originPath ?? "成品素材库",
                            fileName: name,
                            fileExt: ext.isEmpty ? "file" : ext,
                            fileSize: 0,
                            uploaderName: row.createdByName ?? "成员",
                            difficultyLevel: row.primarySkuCode ?? row.skuCode ?? "标准",
                            operationSource: row.sourceType ?? "task_archive",
                            uploadedAt: TaskMapper.formatShortTime(TaskMapper.parseDate(row.createdAt)),
                            previewUrl: row.previewUrl,
                            downloadUrl: row.downloadUrl,
                            isDeleted: false
                        )
                    }
                }

                switch materialBrowseTab {
                case .browse:
                    let res = try await coordinator.facade.tasksAndAssets.browseMaterials(
                        path: materialFolderPath
                    )
                    directories = res.folders.enumerated().map { idx, folder in
                        AssetDirectoryNodeDTO(
                            id: Int64(idx + 1),
                            name: folder.name.isEmpty ? folder.path : folder.name,
                            path: folder.path,
                            itemCount: folder.fileCount
                        )
                    }
                    items = mapMaterialRows(res.files)
                case .systemSearch:
                    let rows = try await coordinator.facade.tasksAndAssets.searchSystemAssets(
                        query: q.isEmpty ? nil : q
                    )
                    items = mapMaterialRows(rows)
                case .clientMaterials:
                    let rows = try await coordinator.facade.tasksAndAssets.searchClientMaterials(
                        query: q.isEmpty ? nil : q
                    )
                    items = mapMaterialRows(rows)
                }
            }
            selectedItemId = items.first?.id
        } catch {
            loadError = error.localizedDescription
            items = []
            coordinator.showToast("\(mode.title)加载失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }
}
