import SwiftUI
import YongboCore

public struct AuthLandingView: View {
    @Bindable var coordinator: AppCoordinator

    @State private var username: String = ""
    @State private var password: String = ""
    @State private var rememberInKeychain: Bool = false
    @State private var showServerConfig: Bool = false
    @State private var showAppearance: Bool = false
    @State private var selectedDemoPreset: String = "executive"

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        ZStack {
            LinearGradient(
                colors: [p.bgColor, p.feedColor.opacity(0.9)],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            .ignoresSafeArea()

            VStack(spacing: 0) {
                HStack {
                    Spacer()
                    Button {
                        showAppearance.toggle()
                    } label: {
                        Label("外观", systemImage: "paintpalette")
                    }
                    .buttonStyle(.glass)
                    .popover(isPresented: $showAppearance, arrowEdge: .bottom) {
                        AppearancePopoverView(settings: settings)
                    }
                }
                .padding(.horizontal, 24)
                .padding(.top, 16)

                Spacer()

                HStack(spacing: 36) {
                    brandShowcaseColumn
                        .frame(maxWidth: 360)

                    loginCard
                        .frame(width: 400)
                }
                .padding(.horizontal, 36)

                Spacer()

                HStack(spacing: 16) {
                    Text("永箔工作台 macOS v1.0.3 (build 4)")
                    Text("·")
                    Text("业务基线同步 6023fe7")
                }
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                .foregroundStyle(p.mutedColor)
                .padding(.bottom, 18)
            }
        }
        .onAppear {
            if username.isEmpty {
                username = settings.lastLoginUsername
            }
            rememberInKeychain = settings.autoLoginEnabled
        }
        .sheet(item: $coordinator.mandatoryPasswordChange) { ctx in
            MustChangePasswordSheet(
                context: ctx,
                settings: settings,
                rememberInKeychain: rememberInKeychain
            ) { newPassword in
                await coordinator.submitMandatoryPasswordChange(
                    newPassword: newPassword,
                    rememberInKeychain: rememberInKeychain
                )
            } onCancel: {
                coordinator.mandatoryPasswordChange = nil
            }
        }
    }

    private var brandShowcaseColumn: some View {
        VStack(alignment: .leading, spacing: 18) {
            ZStack {
                RoundedRectangle(cornerRadius: 20, style: .continuous)
                    .fill(p.accentSoftColor)
                    .frame(width: 68, height: 68)
                Image(systemName: "building.2.crop.circle.fill")
                    .font(.system(size: 38))
                    .foregroundStyle(p.accentColor)
                    .symbolRenderingMode(.hierarchical)
            }

            VStack(alignment: .leading, spacing: 8) {
                Text("永箔工作台")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(30), weight: .bold))
                    .foregroundStyle(p.fgColor)
                Text("电商运营、视觉素材、定制交稿与中台审批的一体化原生桌面工作空间。")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5)))
                    .foregroundStyle(p.subColor)
                    .lineSpacing(4)
            }

            VStack(alignment: .leading, spacing: 10) {
                featureRow(icon: "checkmark.shield", title: "8 大应用权限矩阵", detail: "按岗位自动裁剪工作台、店铺范围与成本字段")
                featureRow(icon: "bell.badge", title: "三路分级通知中心", detail: "实时 WebSocket 推送 + 紧急/重要/普通分级预览直达")
                featureRow(icon: "macwindow.on.rectangle", title: "macOS 26 原生体验", detail: "Liquid Glass 液态玻璃、Keychain 安全登录与菜单栏常驻")
            }
            .padding(.top, 6)
        }
    }

    private func featureRow(icon: String, title: String, detail: String) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: icon)
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(p.accentColor)
                .frame(width: 24, height: 24)
                .background(p.accentSoftColor, in: RoundedRectangle(cornerRadius: 7))

            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5), weight: .semibold))
                    .foregroundStyle(p.fgColor)
                Text(detail)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                    .foregroundStyle(p.mutedColor)
            }
        }
    }

    private var loginCard: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                VStack(alignment: .leading, spacing: 4) {
                    Text("账号登录")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(19), weight: .semibold))
                        .foregroundStyle(p.fgColor)
                    Text(YongboHTTPTransport.normalizeBaseURL(settings.apiBaseURL).host ?? settings.apiBaseURL)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                        .foregroundStyle(p.mutedColor)
                }
                Spacer()
                Button {
                    withAnimation(.snappy(duration: 0.2)) {
                        showServerConfig.toggle()
                    }
                } label: {
                    Image(systemName: showServerConfig ? "chevron.up.circle" : "gearshape")
                        .foregroundStyle(p.subColor)
                }
                .buttonStyle(.glass)
                .help("服务器与认证模式配置")
            }

            if showServerConfig {
                VStack(alignment: .leading, spacing: 10) {
                    TextField("服务器地址", text: Binding(
                        get: { settings.apiBaseURL },
                        set: { settings.apiBaseURL = $0 }
                    ))
                    .textFieldStyle(.roundedBorder)

                    Picker("认证模式", selection: Binding(
                        get: { settings.apiAuthMode },
                        set: { settings.apiAuthMode = $0 }
                    )) {
                        Text("统一 OA 工作台 (Cookie)").tag(ApiAuthMode.unifiedOaCookie)
                        Text("主站模式 (Bearer)").tag(ApiAuthMode.mainBearer)
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                }
                .padding(12)
                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10))
                .transition(.opacity.combined(with: .move(edge: .top)))
            }

            VStack(alignment: .leading, spacing: 10) {
                TextField("用户名 / 手机号 / 工号", text: $username)
                    .textFieldStyle(.roundedBorder)
                    .onSubmit { triggerLogin() }

                SecureField("登录密码", text: $password)
                    .textFieldStyle(.roundedBorder)
                    .onSubmit { triggerLogin() }
            }

            Toggle(isOn: $rememberInKeychain) {
                Text("通过 macOS 钥匙串安全记住并自动登录")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.subColor)
            }
            .toggleStyle(.checkbox)

            if let err = coordinator.loginErrorMessage, !err.isEmpty {
                HStack(alignment: .top, spacing: 8) {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .foregroundStyle(p.badColor)
                    Text(err)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.badColor)
                        .textSelection(.enabled)
                }
                .padding(10)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(p.badBgColor, in: RoundedRectangle(cornerRadius: 10))
            }

            Button {
                triggerLogin()
            } label: {
                HStack {
                    if coordinator.isLoggingIn {
                        ProgressView()
                            .controlSize(.small)
                    }
                    Text(coordinator.isLoggingIn ? "正在安全登录…" : "登录工作台")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .semibold))
                }
                .frame(maxWidth: .infinity)
                .padding(.vertical, 6)
            }
            .buttonStyle(.glassProminent)
            .disabled(coordinator.isLoggingIn || username.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || password.isEmpty)

            Divider().overlay(p.lineColor)

            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text("离线体验 / 权限矩阵预览")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5), weight: .medium))
                        .foregroundStyle(p.subColor)
                    Spacer()
                    Picker("", selection: $selectedDemoPreset) {
                        ForEach(AppGrantsCatalogDefaults.buildDefault().presets) { preset in
                            Text(preset.name).tag(preset.code)
                        }
                    }
                    .labelsHidden()
                    .frame(width: 140)
                }

                Button {
                    coordinator.enterDemoMode(presetCode: selectedDemoPreset)
                } label: {
                    Label("以演示身份进入工作台", systemImage: "sparkles")
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 4)
                }
                .buttonStyle(.glass)
            }
        }
        .padding(24)
        .yongboSurface(settings: settings, cornerRadius: 20)
    }

    private func triggerLogin() {
        guard !coordinator.isLoggingIn else { return }
        Task {
            await coordinator.login(
                username: username,
                password: password,
                rememberInKeychain: rememberInKeychain
            )
        }
    }
}

private struct MustChangePasswordSheet: View {
    let context: MandatoryPasswordChangeContext
    let settings: AppSettings
    let rememberInKeychain: Bool
    let onSubmit: (String) async -> String?
    let onCancel: () -> Void

    @State private var newPassword: String = ""
    @State private var confirmPassword: String = ""
    @State private var errorText: String?
    @State private var isSubmitting = false

    private var p: ThemePalette { settings.currentPalette }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 10) {
                Image(systemName: "key.fill")
                    .font(.title2)
                    .foregroundStyle(p.goldColor)
                VStack(alignment: .leading, spacing: 2) {
                    Text("首次登录需要修改初始密码")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(16), weight: .semibold))
                        .foregroundStyle(p.fgColor)
                    Text("账号：\(context.displayName)（\(context.username)）")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.subColor)
                }
            }

            Text("为保障企业数据安全，请设置长度不少于 8 位的新密码。修改完成后将自动使用新密码进入工作台。")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                .foregroundStyle(p.subColor)

            VStack(spacing: 10) {
                SecureField("新密码（至少 8 位）", text: $newPassword)
                    .textFieldStyle(.roundedBorder)
                SecureField("再次确认新密码", text: $confirmPassword)
                    .textFieldStyle(.roundedBorder)
            }

            if let errorText {
                Text(errorText)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                    .foregroundStyle(p.badColor)
            }

            HStack {
                Spacer()
                Button("取消", action: onCancel)
                    .buttonStyle(.glass)
                Button {
                    submit()
                } label: {
                    if isSubmitting {
                        ProgressView().controlSize(.small)
                    } else {
                        Text("确认修改并登录")
                    }
                }
                .buttonStyle(.glassProminent)
                .disabled(isSubmitting || newPassword.isEmpty || confirmPassword.isEmpty)
            }
        }
        .padding(24)
        .frame(width: 420)
    }

    private func submit() {
        guard newPassword == confirmPassword else {
            errorText = "两次输入的新密码不一致。"
            return
        }
        isSubmitting = true
        errorText = nil
        Task {
            let err = await onSubmit(newPassword)
            isSubmitting = false
            if let err {
                errorText = err
            }
        }
    }
}
