import SwiftUI
import YongboCore

/// 应用授权编辑器（对齐 origin/windows AppGrantEditorControl）：
/// - 6 类岗位一键预设套用；
/// - 8 大业务应用多级权限分段选择器；
/// - 数据可见范围（shop_scope_mode / can_view_cost / settlement_visible / people_scope）；
/// - 支持脏状态追踪、撤销与调用 /oa-api/people/{userId}/app-grants 保存。
public struct AppGrantEditorView: View {
    let userId: Int64
    let userName: String
    @Bindable var coordinator: AppCoordinator

    @State private var catalog: AppCatalogDTO = AppGrantsCatalogDefaults.buildDefault()
    @State private var apps: [String: String] = [:]
    @State private var visibility: DataVisibilityDTO = DataVisibilityDTO()
    @State private var originalApps: [String: String] = [:]
    @State private var originalVisibility: DataVisibilityDTO = DataVisibilityDTO()
    @State private var isLoading = false
    @State private var isSaving = false

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var isDirty: Bool {
        apps != originalApps || visibility != originalVisibility
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    HStack(spacing: 8) {
                        Text("应用授权矩阵 · \(userName)")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(15.5), weight: .bold))
                            .foregroundStyle(p.fgColor)
                        if isDirty {
                            YongboStatusPill("有未保存修改", tone: .gold, settings: settings)
                        }
                    }
                    Text("由 8 大应用权限 × 4 项数据可见范围统一驱动侧边栏与模块操作权限")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                        .foregroundStyle(p.mutedColor)
                }

                Spacer()

                if isDirty {
                    Button("撤销") {
                        apps = originalApps
                        visibility = originalVisibility
                    }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                }

                Button {
                    Task { await saveGrants() }
                } label: {
                    Label(isSaving ? "保存中…" : "保存授权", systemImage: "checkmark.shield.fill")
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                .disabled(isSaving || !isDirty)
            }

            if isLoading {
                ProgressView("正在读取应用目录与人员授权…")
                    .padding(24)
            } else {
                presetsSection
                appsMatrixSection
                visibilitySection
            }
        }
        .task(id: userId) {
            await loadGrants()
        }
    }

    private var presetsSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("6 类岗位一键预设")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                .foregroundStyle(p.subColor)

            LazyVGrid(columns: [GridItem(.adaptive(minimum: 170), spacing: 10)], spacing: 10) {
                ForEach(catalog.presets) { preset in
                    Button {
                        withAnimation(.snappy(duration: 0.2)) {
                            applyPresetLocal(preset)
                        }
                    } label: {
                        VStack(alignment: .leading, spacing: 4) {
                            HStack {
                                Text(preset.name)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                    .foregroundStyle(p.fgColor)
                                Spacer()
                                Image(systemName: "wand.and.stars")
                                    .font(.caption)
                                    .foregroundStyle(p.accentColor)
                            }
                            Text(preset.description)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                                .foregroundStyle(p.mutedColor)
                                .lineLimit(2)
                                .multilineTextAlignment(.leading)
                        }
                        .padding(11)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10))
                        .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(p.lineColor, lineWidth: 0.75))
                    }
                    .buttonStyle(.plain)
                }
            }
        }
        .padding(16)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private var appsMatrixSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("8 大业务应用权限等级")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                .foregroundStyle(p.subColor)

            ForEach(catalog.apps) { app in
                let currentLevel = apps[app.appCode] ?? AppGrantLevels.none
                let levelBinding = Binding<String>(
                    get: { apps[app.appCode] ?? AppGrantLevels.none },
                    set: { apps[app.appCode] = $0 }
                )

                VStack(alignment: .leading, spacing: 8) {
                    HStack(alignment: .center, spacing: 12) {
                        VStack(alignment: .leading, spacing: 2) {
                            HStack(spacing: 6) {
                                Text(app.name)
                                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .semibold))
                                    .foregroundStyle(p.fgColor)
                                if !app.group.isEmpty {
                                    YongboStatusPill(app.group, tone: .neutral, settings: settings)
                                }
                                if AppGrantCodes.isGranted(currentLevel) {
                                    YongboStatusPill("已开启", tone: .good, settings: settings)
                                }
                            }
                            Text(app.description)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                .foregroundStyle(p.mutedColor)
                        }

                        Spacer()

                        Picker(app.name, selection: levelBinding) {
                            ForEach(app.levels) { option in
                                Text(option.label).tag(option.value)
                            }
                        }
                        .pickerStyle(.segmented)
                        .labelsHidden()
                        .frame(maxWidth: 340)
                    }

                    if let desc = app.levels.first(where: { $0.value == currentLevel })?.description, !desc.isEmpty {
                        Text("当前等级说明：\(desc)")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                            .foregroundStyle(p.accentColor)
                    }
                }
                .padding(12)
                .background(p.feedColor.opacity(0.65), in: RoundedRectangle(cornerRadius: 10))
            }
        }
        .padding(16)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private var visibilitySection: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("数据可见范围")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                .foregroundStyle(p.subColor)

            HStack {
                Text("店铺可见范围（shop_scope_mode）")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Picker("", selection: $visibility.shopScopeMode) {
                    Text("不看店铺").tag("none")
                    Text("仅负责店铺").tag("assigned")
                    Text("全部店铺").tag("all")
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 280)
            }

            HStack {
                Text("人员可见范围（people_scope）")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Picker("", selection: $visibility.peopleScope) {
                    Text("仅本人").tag("self")
                    Text("本部门").tag("department")
                    Text("全公司").tag("company")
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 280)
            }

            Toggle("允许查看成本、毛利与净盈亏字段（can_view_cost）", isOn: $visibility.canViewCost)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
            Toggle("允许查看计件单价与结算金额（settlement_visible）", isOn: $visibility.settlementVisible)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
        }
        .padding(16)
        .yongboSurface(settings: settings, cornerRadius: 14)
    }

    private func applyPresetLocal(_ preset: AppGrantPresetDTO) {
        var next: [String: String] = [:]
        for code in AppGrantCodes.all {
            next[code] = preset.apps[code] ?? AppGrantLevels.none
        }
        apps = next
        visibility = preset.dataVisibility
        coordinator.showToast("已套用「\(preset.name)」预设，请点击保存授权生效", symbol: "wand.and.stars")
    }

    private func loadGrants() async {
        if coordinator.isDemoMode {
            catalog = AppGrantsCatalogDefaults.buildDefault()
            let presetIndex = Int(abs(userId)) % max(1, catalog.presets.count)
            let preset = catalog.presets[presetIndex]
            var map: [String: String] = [:]
            for code in AppGrantCodes.all { map[code] = preset.apps[code] ?? AppGrantLevels.none }
            apps = map
            visibility = preset.dataVisibility
            originalApps = map
            originalVisibility = preset.dataVisibility
            return
        }

        isLoading = true
        defer { isLoading = false }
        catalog = await coordinator.facade.appGrants.getCatalog()
        do {
            if let dto = try await coordinator.facade.appGrants.getUserGrants(userId: userId) {
                var map: [String: String] = [:]
                for code in AppGrantCodes.all {
                    map[code] = dto.apps[code] ?? AppGrantLevels.none
                }
                apps = map
                visibility = dto.dataVisibility
                originalApps = map
                originalVisibility = dto.dataVisibility
            }
        } catch {
            coordinator.showToast("读取人员授权失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func saveGrants() async {
        isSaving = true
        defer { isSaving = false }

        if coordinator.isDemoMode {
            originalApps = apps
            originalVisibility = visibility
            coordinator.showToast("已保存「\(userName)」的应用授权配置", symbol: "checkmark.shield.fill")
            return
        }

        do {
            let req = SaveUserAppGrantsRequestDTO(apps: apps, dataVisibility: visibility)
            if let saved = try await coordinator.facade.appGrants.saveUserGrants(userId: userId, request: req) {
                originalApps = saved.apps
                originalVisibility = saved.dataVisibility
                apps = saved.apps
                visibility = saved.dataVisibility
            } else {
                originalApps = apps
                originalVisibility = visibility
            }
            coordinator.showToast("已保存「\(userName)」的实时授权配置", symbol: "checkmark.shield.fill")
        } catch {
            coordinator.showToast("保存授权失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
        }
    }
}
