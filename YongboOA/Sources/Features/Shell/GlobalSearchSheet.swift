import SwiftUI
import YongboCore

/// Spotlight 风格全局搜索与快捷模块跳转弹窗（⌘K）。
public struct GlobalSearchSheet: View {
    @Bindable var coordinator: AppCoordinator
    @FocusState private var searchFocused: Bool

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var matchingModules: [ModuleDescriptor] {
        let q = coordinator.globalSearchQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        let allowed = OaModuleCatalog.all.filter { coordinator.canAccess(module: $0.module) }
        guard !q.isEmpty else { return allowed }
        return allowed.filter {
            $0.title.localizedCaseInsensitiveContains(q)
                || $0.key.localizedCaseInsensitiveContains(q)
                || $0.group.localizedCaseInsensitiveContains(q)
        }
    }

    public var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 16, weight: .medium))
                    .foregroundStyle(p.accentColor)
                TextField("输入模块名称、任务编号或素材文件名…", text: $coordinator.globalSearchQuery)
                    .textFieldStyle(.plain)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(15)))
                    .focused($searchFocused)
                    .onSubmit {
                        if let first = matchingModules.first {
                            jump(to: first.module)
                        }
                    }

                if coordinator.isSearchingGlobal {
                    ProgressView().controlSize(.small)
                }

                Button("Esc") {
                    coordinator.isGlobalSearchPresented = false
                }
                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 14)

            Divider().overlay(p.lineColor)

            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    if !matchingModules.isEmpty {
                        VStack(alignment: .leading, spacing: 6) {
                            Text("快捷直达模块")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .semibold))
                                .foregroundStyle(p.mutedColor)
                                .padding(.horizontal, 6)

                            ForEach(matchingModules) { mod in
                                Button {
                                    jump(to: mod.module)
                                } label: {
                                    HStack(spacing: 10) {
                                        Image(systemName: mod.sfSymbol)
                                            .foregroundStyle(p.accentColor)
                                            .frame(width: 22)
                                        Text(mod.title)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .medium))
                                            .foregroundStyle(p.fgColor)
                                        Spacer()
                                        if !mod.group.isEmpty {
                                            Text(mod.group)
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                                .foregroundStyle(p.mutedColor)
                                        }
                                    }
                                    .padding(.horizontal, 10)
                                    .padding(.vertical, 8)
                                    .background(p.feedColor.opacity(0.6), in: RoundedRectangle(cornerRadius: 8))
                                    .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }

                    if let tasks = coordinator.globalSearchResponse?.results?.tasks, !tasks.isEmpty {
                        VStack(alignment: .leading, spacing: 6) {
                            Text("匹配的设计任务")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .semibold))
                                .foregroundStyle(p.mutedColor)
                                .padding(.horizontal, 6)

                            ForEach(tasks) { task in
                                Button {
                                    jump(to: .tasks)
                                } label: {
                                    HStack {
                                        VStack(alignment: .leading, spacing: 2) {
                                            Text(task.title ?? task.taskNo)
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .medium))
                                                .foregroundStyle(p.fgColor)
                                            Text([task.taskNo, task.skuCode].compactMap { $0 }.joined(separator: " · "))
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                                .foregroundStyle(p.mutedColor)
                                        }
                                        Spacer()
                                        if let status = task.taskStatus {
                                            YongboStatusPill(status, tone: .neutral, settings: settings)
                                        }
                                    }
                                    .padding(.horizontal, 10)
                                    .padding(.vertical, 8)
                                    .background(p.feedColor.opacity(0.6), in: RoundedRectangle(cornerRadius: 8))
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }

                    if let assets = coordinator.globalSearchResponse?.results?.assets, !assets.isEmpty {
                        VStack(alignment: .leading, spacing: 6) {
                            Text("匹配的资产与稿件")
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .semibold))
                                .foregroundStyle(p.mutedColor)
                                .padding(.horizontal, 6)

                            ForEach(assets) { asset in
                                Button {
                                    jump(to: asset.sourceType == "delivery" ? .delivery : .assets)
                                } label: {
                                    HStack {
                                        Image(systemName: "doc.richtext")
                                            .foregroundStyle(p.accentColor)
                                        VStack(alignment: .leading, spacing: 2) {
                                            Text(asset.fileName)
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .medium))
                                                .foregroundStyle(p.fgColor)
                                            Text([asset.sourceType, asset.taskNo].compactMap { $0 }.joined(separator: " · "))
                                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                                .foregroundStyle(p.mutedColor)
                                        }
                                        Spacer()
                                    }
                                    .padding(.horizontal, 10)
                                    .padding(.vertical, 8)
                                    .background(p.feedColor.opacity(0.6), in: RoundedRectangle(cornerRadius: 8))
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }
                }
                .padding(14)
            }
            .frame(maxHeight: 380)
        }
        .frame(width: 560)
        .onAppear {
            searchFocused = true
        }
        .task(id: coordinator.globalSearchQuery) {
            try? await Task.sleep(for: .milliseconds(220))
            if !Task.isCancelled {
                await coordinator.performGlobalSearch(coordinator.globalSearchQuery)
            }
        }
    }

    private func jump(to module: OaModule) {
        coordinator.isGlobalSearchPresented = false
        coordinator.openModule(module)
    }
}
