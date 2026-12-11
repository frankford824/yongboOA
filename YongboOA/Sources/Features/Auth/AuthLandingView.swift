import SwiftUI
import YongboCore

/// 一体化建筑画报风登录页（1:1 对齐 origin/windows AuthLandingView.cs）：
/// - 左侧 388pt 纯几何箔艺品牌画幅（建筑坐标网格、十字准星、错落旋转箔片、暗纹 Y 箔标、底部画报大字与三段色标）；
/// - 右侧 452pt 精工一体化交互表单（一体化内嵌图标输入槽、内置明文密码切换、Keychain 自动登录、按需展开的轻量连接设置）；
/// - 窄屏（< 860pt）自动切换为紧凑顶横幅 + 表单单栏；完整联动 6 皮肤 × 3 点睛色 × 字体 × 缩放。
public struct AuthLandingView: View {
    private enum FieldFocus: Hashable {
        case username
        case password
    }

    @Bindable var coordinator: AppCoordinator

    @State private var username: String = ""
    @State private var password: String = ""
    @State private var showPassword: Bool = false
    @State private var rememberInKeychain: Bool = false
    @State private var advancedOpen: Bool = false
    @State private var draftURL: String = "https://oa.yongbo.cloud"
    @State private var selectedMode: ApiAuthMode = .unifiedOaCookie
    @State private var showAppearance: Bool = false
    @State private var selectedDemoPreset: String = "executive"
    @FocusState private var focusedField: FieldFocus?

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private var greeting: String {
        let hour = Calendar.current.component(.hour, from: Date())
        switch hour {
        case 0..<11: return "上午好"
        case 11..<14: return "中午好"
        case 14..<18: return "下午好"
        default: return "晚上好"
        }
    }

    private var editorialDateString: String {
        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.dateFormat = "yyyy · MM · dd"
        return df.string(from: Date())
    }

    public var body: some View {
        GeometryReader { geo in
            let isNarrow = geo.size.width < 860
            ZStack {
                // 背景渐变（p.Main -> p.Bg）
                LinearGradient(
                    colors: [p.mainColor, p.bgColor],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                )
                .ignoresSafeArea()

                // 外围环境氛围双色柔光
                ambientGlowLayer
                    .allowsHitTesting(false)

                ScrollView {
                    VStack(spacing: 14) {
                        // 右上角轻量 Aa 外观入口
                        HStack {
                            Spacer()
                            Button {
                                showAppearance.toggle()
                            } label: {
                                Text("Aa")
                                    .font(.system(size: 12.5, weight: .bold))
                                    .foregroundStyle(p.subColor)
                                    .padding(.horizontal, 10)
                                    .padding(.vertical, 5)
                                    .background(p.cardColor.opacity(0.9), in: RoundedRectangle(cornerRadius: 8))
                                    .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(p.lineColor, lineWidth: 1))
                            }
                            .buttonStyle(.plain)
                            .help("外观与排版（皮肤 / 点睛色 / 字体 / 缩放）")
                            .popover(isPresented: $showAppearance, arrowEdge: .bottom) {
                                AppearancePopoverView(settings: settings)
                            }
                        }

                        Spacer(minLength: 8)

                        // 中央一体化双拼悬浮主面板
                        unifiedShell(isNarrow: isNarrow)

                        Spacer(minLength: 8)
                    }
                    .padding(.horizontal, 28)
                    .padding(.vertical, 20)
                    .frame(minHeight: geo.size.height)
                }
            }
        }
        .onAppear {
            selectedMode = settings.apiAuthMode == .mainBearer ? .mainBearer : .unifiedOaCookie
            draftURL = settings.apiBaseURL.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                ? "https://oa.yongbo.cloud"
                : settings.apiBaseURL
            if username.isEmpty {
                username = settings.lastLoginUsername
            }
            rememberInKeychain = settings.autoLoginEnabled
            if username.isEmpty {
                focusedField = .username
            } else {
                focusedField = .password
            }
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

    // MARK: - 外围环境双色柔光

    private var ambientGlowLayer: some View {
        ZStack {
            Ellipse()
                .fill(
                    RadialGradient(
                        colors: [p.accentColor.opacity(p.isDark ? 0.14 : 0.09), .clear],
                        center: .center,
                        startRadius: 10,
                        endRadius: 300
                    )
                )
                .frame(width: 640, height: 460)
                .offset(x: -180, y: -90)

            Ellipse()
                .fill(
                    RadialGradient(
                        colors: [p.goldColor.opacity(p.isDark ? 0.10 : 0.07), .clear],
                        center: .center,
                        startRadius: 10,
                        endRadius: 260
                    )
                )
                .frame(width: 540, height: 400)
                .offset(x: 190, y: 110)
        }
    }

    // MARK: - 中央一体化双拼主面板（841×504 / 窄屏 408）

    @ViewBuilder
    private func unifiedShell(isNarrow: Bool) -> some View {
        Group {
            if isNarrow {
                VStack(spacing: 0) {
                    compactBrandBanner
                    Divider().overlay(p.lineColor)
                    formPane(isNarrow: true)
                }
                .frame(width: 408)
            } else {
                HStack(spacing: 0) {
                    artBrandPane
                        .frame(width: 388)
                    Rectangle()
                        .fill(p.lineColor)
                        .frame(width: 1)
                    formPane(isNarrow: false)
                        .frame(width: 452)
                }
                .frame(width: 841)
                .frame(minHeight: 504)
            }
        }
        .background(p.cardColor)
        .clipShape(RoundedRectangle(cornerRadius: 20, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 20, style: .continuous)
                .strokeBorder(p.lineStrongColor, lineWidth: 1)
        )
        .shadow(color: Color.black.opacity(p.isDark ? 0.36 : 0.10), radius: 28, y: 12)
    }

    // MARK: - 左侧纯几何箔艺品牌画幅（388×504，1:1 复刻 Windows BuildArtBrandPane）

    private var artBrandPane: some View {
        let artBgTop: Color = p.isDark
            ? Color(.sRGB, red: (18 + Double(p.accent.r) / 10.0) / 255.0, green: (15 + Double(p.accent.g) / 14.0) / 255.0, blue: (18 + Double(p.accent.b) / 14.0) / 255.0, opacity: 1)
            : Color(.sRGB, red: min(1.0, (248 + Double(p.accent.r) / 40.0) / 255.0), green: min(1.0, (245 + Double(p.accent.g) / 45.0) / 255.0), blue: min(1.0, (244 + Double(p.accent.b) / 45.0) / 255.0), opacity: 1)

        return ZStack {
            LinearGradient(colors: [artBgTop, p.feedColor], startPoint: .topLeading, endPoint: .bottomTrailing)

            // 1. 几何光晕 + 制版网格 + 错落箔片 + 印艺十字准星 + 暗纹 Y 箔标
            ZStack(alignment: .topLeading) {
                // 径向光晕 1
                Circle()
                    .fill(RadialGradient(colors: [p.accentColor.opacity(p.isDark ? 0.25 : 0.14), .clear], center: .center, startRadius: 5, endRadius: 160))
                    .frame(width: 320, height: 320)
                    .offset(x: -70, y: 80)

                // 径向光晕 2
                Circle()
                    .fill(RadialGradient(colors: [p.goldColor.opacity(p.isDark ? 0.16 : 0.11), .clear], center: .center, startRadius: 5, endRadius: 130))
                    .frame(width: 260, height: 260)
                    .offset(x: 165, y: -45)

                // 极细建筑坐标网格 + 十字准星
                Canvas { context, size in
                    let strokeColor = p.fgColor.opacity(0.06)
                    for x in [34.0, 194.0, 354.0] {
                        var path = Path()
                        path.move(to: CGPoint(x: x, y: 0))
                        path.addLine(to: CGPoint(x: x, y: size.height))
                        context.stroke(path, with: .color(strokeColor), lineWidth: 1)
                    }
                    for y in [92.0, 252.0, 412.0] {
                        var path = Path()
                        path.move(to: CGPoint(x: 0, y: y))
                        path.addLine(to: CGPoint(x: size.width, y: y))
                        context.stroke(path, with: .color(strokeColor), lineWidth: 1)
                    }

                    let crosshairs: [(CGFloat, CGFloat, Color)] = [
                        (34, 92, p.accentColor.opacity(p.isDark ? 0.26 : 0.22)),
                        (354, 92, p.fgColor.opacity(p.isDark ? 0.18 : 0.16)),
                        (354, 412, p.goldColor.opacity(p.isDark ? 0.22 : 0.18))
                    ]
                    for (cx, cy, color) in crosshairs {
                        var h = Path()
                        h.move(to: CGPoint(x: cx - 5, y: cy))
                        h.addLine(to: CGPoint(x: cx + 5, y: cy))
                        context.stroke(h, with: .color(color), lineWidth: 1)

                        var v = Path()
                        v.move(to: CGPoint(x: cx, y: cy - 5))
                        v.addLine(to: CGPoint(x: cx, y: cy + 5))
                        context.stroke(v, with: .color(color), lineWidth: 1)
                    }
                }

                // 错落几何箔片 1 (-11°)
                RoundedRectangle(cornerRadius: 18, style: .continuous)
                    .fill(
                        LinearGradient(
                            colors: [p.accentColor.opacity(p.isDark ? 0.14 : 0.10), p.goldColor.opacity(0.04)],
                            startPoint: .topLeading,
                            endPoint: .bottomTrailing
                        )
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 18, style: .continuous)
                            .strokeBorder(p.accentColor.opacity(0.16), lineWidth: 1)
                    )
                    .frame(width: 176, height: 224)
                    .rotationEffect(.degrees(-11))
                    .offset(x: 148, y: 96)

                // 错落几何箔片 2 (+7°)
                RoundedRectangle(cornerRadius: 16, style: .continuous)
                    .fill(
                        LinearGradient(
                            colors: [p.fgColor.opacity(p.isDark ? 0.10 : 0.08), p.fgColor.opacity(0.02)],
                            startPoint: .topLeading,
                            endPoint: .bottomTrailing
                        )
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 16, style: .continuous)
                            .strokeBorder(p.fgColor.opacity(0.10), lineWidth: 1)
                    )
                    .frame(width: 152, height: 192)
                    .rotationEffect(.degrees(7))
                    .offset(x: 186, y: 134)

                // 暗纹大号 Y 箔标
                YongboBrandMark(size: 112)
                    .opacity(p.isDark ? 0.14 : 0.12)
                    .rotationEffect(.degrees(7))
                    .offset(x: 206, y: 174)
            }
            .clipped()
            .allowsHitTesting(false)

            // 2. 前景极简画报排印层
            VStack(alignment: .leading) {
                HStack(spacing: 11) {
                    YongboBrandMark(size: 34)
                    VStack(alignment: .leading, spacing: 1) {
                        Text("YONGBO")
                            .font(.system(size: settings.scaleUI(11), weight: .bold, design: .monospaced))
                            .tracking(1.6)
                            .foregroundStyle(p.fgColor)
                        Text("DESKTOP · OA")
                            .font(.system(size: settings.scaleUI(9.5), design: .monospaced))
                            .tracking(1.1)
                            .foregroundStyle(p.mutedColor)
                    }
                }

                Spacer()

                VStack(alignment: .leading, spacing: 10) {
                    Text(editorialDateString)
                        .font(.system(size: settings.scaleUI(11), design: .monospaced))
                        .tracking(1.2)
                        .foregroundStyle(p.accentFgColor)

                    Text("永箔工作台")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(28), weight: .bold))
                        .foregroundStyle(p.fgColor)

                    Text("DESIGN · SUPPLY · WORKSPACE")
                        .font(.system(size: settings.scaleUI(10), design: .monospaced))
                        .tracking(1.4)
                        .foregroundStyle(p.mutedColor)

                    HStack(spacing: 6) {
                        RoundedRectangle(cornerRadius: 2).fill(p.accentColor).frame(width: 32, height: 3.5)
                        RoundedRectangle(cornerRadius: 2).fill(p.goldColor).frame(width: 14, height: 3.5)
                        RoundedRectangle(cornerRadius: 2).fill(p.lineStrongColor).frame(width: 8, height: 3.5)
                    }
                    .padding(.top, 6)
                }
            }
            .padding(.horizontal, 34)
            .padding(.vertical, 32)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        }
        .clipped()
    }

    private var compactBrandBanner: some View {
        HStack(spacing: 12) {
            YongboBrandMark(size: 34)
            VStack(alignment: .leading, spacing: 1) {
                Text("永箔工作台")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(16.5), weight: .bold))
                    .foregroundStyle(p.fgColor)
                Text("YONGBO · WORKSPACE")
                    .font(.system(size: settings.scaleUI(9.5), design: .monospaced))
                    .tracking(1.1)
                    .foregroundStyle(p.mutedColor)
            }
            Spacer()
        }
        .padding(.horizontal, 28)
        .padding(.vertical, 16)
        .background(
            LinearGradient(
                colors: [p.accentColor.opacity(p.isDark ? 0.14 : 0.08), p.feedColor],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
        )
    }

    // MARK: - 右侧精工一体化表单区（452pt）

    private func formPane(isNarrow: Bool) -> some View {
        VStack(alignment: .leading, spacing: 18) {
            VStack(alignment: .leading, spacing: 5) {
                Text("\(greeting)，请登录")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(22), weight: .bold))
                    .foregroundStyle(p.fgColor)
                Text("使用永箔账号进入工作台")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.mutedColor)
            }
            .padding(.bottom, 2)

            // 1. 账号一体化输入槽
            VStack(alignment: .leading, spacing: 7) {
                Text("账号")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .semibold))
                    .foregroundStyle(p.subColor)

                HStack(spacing: 10) {
                    Image(systemName: "person")
                        .font(.system(size: 13.5))
                        .foregroundStyle(p.mutedColor)
                        .frame(width: 18)
                    TextField("用户名或工号", text: $username)
                        .textFieldStyle(.plain)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5)))
                        .focused($focusedField, equals: .username)
                        .onSubmit { focusedField = .password }
                        .disabled(coordinator.isLoggingIn)
                }
                .padding(.horizontal, 12)
                .frame(height: 42)
                .background(p.isDark ? p.mainColor : p.feedColor, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .strokeBorder(focusedField == .username ? p.accentColor : p.lineStrongColor, lineWidth: focusedField == .username ? 1.4 : 1)
                )
            }

            // 2. 密码一体化输入槽（含内嵌明文/密文切换眼睛按钮）
            VStack(alignment: .leading, spacing: 7) {
                Text("密码")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .semibold))
                    .foregroundStyle(p.subColor)

                HStack(spacing: 10) {
                    Image(systemName: "lock")
                        .font(.system(size: 13.5))
                        .foregroundStyle(p.mutedColor)
                        .frame(width: 18)

                    Group {
                        if showPassword {
                            TextField("输入登录密码", text: $password)
                        } else {
                            SecureField("输入登录密码", text: $password)
                        }
                    }
                    .textFieldStyle(.plain)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5)))
                    .focused($focusedField, equals: .password)
                    .onSubmit { triggerLogin() }
                    .disabled(coordinator.isLoggingIn)

                    Button {
                        showPassword.toggle()
                        focusedField = .password
                    } label: {
                        Image(systemName: showPassword ? "eye.slash" : "eye")
                            .font(.system(size: 13.5))
                            .foregroundStyle(showPassword ? p.accentFgColor : p.mutedColor)
                            .frame(width: 30, height: 28)
                            .background(showPassword ? p.accentSoftColor : Color.clear, in: RoundedRectangle(cornerRadius: 7))
                    }
                    .buttonStyle(.plain)
                    .help(showPassword ? "隐藏密码" : "显示密码")
                    .disabled(coordinator.isLoggingIn)
                }
                .padding(.leading, 12)
                .padding(.trailing, 6)
                .frame(height: 42)
                .background(p.isDark ? p.mainColor : p.feedColor, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .strokeBorder(focusedField == .password ? p.accentColor : p.lineStrongColor, lineWidth: focusedField == .password ? 1.4 : 1)
                )
            }

            // 3. 选项行：左侧「自动登录」 + 右侧「连接设置 ⌄」
            HStack {
                Toggle(isOn: $rememberInKeychain) {
                    Text("自动登录")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                        .foregroundStyle(p.subColor)
                }
                .toggleStyle(.checkbox)
                .disabled(coordinator.isLoggingIn)
                .onChange(of: rememberInKeychain) { _, enabled in
                    if !enabled {
                        KeychainVault.clear()
                        settings.autoLoginEnabled = false
                    }
                }

                Spacer()

                Button {
                    withAnimation(.snappy(duration: 0.2)) {
                        advancedOpen.toggle()
                    }
                } label: {
                    HStack(spacing: 4) {
                        Text("连接设置")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        Image(systemName: advancedOpen ? "chevron.up" : "chevron.down")
                            .font(.system(size: 9.5, weight: .semibold))
                    }
                    .foregroundStyle(p.mutedColor)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 4)
                }
                .buttonStyle(.plain)
            }
            .padding(.top, -4)

            // 按需展开的连接设置抽屉（默认收起）
            if advancedOpen {
                VStack(alignment: .leading, spacing: 10) {
                    HStack(spacing: 8) {
                        YongboQuietButton("统一 OA", active: selectedMode == .unifiedOaCookie, settings: settings) {
                            selectMode(.unifiedOaCookie)
                        }
                        YongboQuietButton("主站直连", active: selectedMode == .mainBearer, settings: settings) {
                            selectMode(.mainBearer)
                        }
                    }

                    TextField("https://oa.yongbo.cloud", text: $draftURL)
                        .textFieldStyle(.roundedBorder)
                        .font(.system(size: settings.scaleUI(12), design: .monospaced))
                        .disabled(coordinator.isLoggingIn)

                    Text(selectedMode == .unifiedOaCookie
                        ? "默认：https://oa.yongbo.cloud（完整 OA 工作台）"
                        : "主站：https://yongbo.cloud（任务与资产工作台）")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                        .foregroundStyle(p.mutedColor)
                }
                .padding(12)
                .background(p.feedColor, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(p.lineColor, lineWidth: 1))
                .transition(.opacity.combined(with: .move(edge: .top)))
            }

            // 错误提示条
            if let err = coordinator.loginErrorMessage, !err.isEmpty {
                HStack(alignment: .top, spacing: 8) {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .font(.system(size: 13))
                        .foregroundStyle(p.badColor)
                        .padding(.top, 1)
                    Text(err)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.badColor)
                        .textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .padding(10)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(p.badBgColor, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            }

            // 4. 品牌主登录按钮「进入工作台 →」
            Button {
                triggerLogin()
            } label: {
                HStack(spacing: 8) {
                    if coordinator.isLoggingIn {
                        ProgressView()
                            .controlSize(.small)
                            .tint(.white)
                    }
                    Text(coordinator.isLoggingIn ? "正在登录..." : "进入工作台")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(14), weight: .semibold))
                    if !coordinator.isLoggingIn {
                        Image(systemName: "arrow.right")
                            .font(.system(size: 13, weight: .semibold))
                    }
                }
                .foregroundStyle(Color.white)
                .frame(maxWidth: .infinity)
                .frame(height: 44)
                .background(p.accentGradient, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                .opacity((coordinator.isLoggingIn || username.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || password.isEmpty) ? 0.55 : 1.0)
            }
            .buttonStyle(.plain)
            .disabled(coordinator.isLoggingIn || username.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || password.isEmpty)

            // 5. 极轻量离线演示入口（不破坏画报留白）
            HStack(spacing: 8) {
                Menu {
                    ForEach(AppGrantsCatalogDefaults.buildDefault().presets) { preset in
                        Button {
                            selectedDemoPreset = preset.code
                            coordinator.enterDemoMode(presetCode: preset.code)
                        } label: {
                            Text("演示：\(preset.name)")
                        }
                    }
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "sparkles")
                            .font(.system(size: 11))
                        Text("离线演示体验")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                    }
                    .foregroundStyle(p.mutedColor)
                }
                .menuStyle(.borderlessButton)
                .fixedSize()

                Spacer()

                Text("v1.0.3 (build 4)")
                    .font(.system(size: 10.5, design: .monospaced))
                    .foregroundStyle(p.mutedColor.opacity(0.8))
            }
            .padding(.top, 2)
        }
        .padding(.horizontal, isNarrow ? 28 : 42)
        .padding(.vertical, isNarrow ? 26 : 36)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .center)
    }

    private func selectMode(_ mode: ApiAuthMode) {
        selectedMode = mode
        let cur = draftURL.trimmingCharacters(in: .whitespacesAndNewlines)
        if mode == .unifiedOaCookie && (cur.isEmpty || (cur.localizedCaseInsensitiveContains("yongbo.cloud") && !cur.localizedCaseInsensitiveContains("oa.yongbo.cloud"))) {
            draftURL = "https://oa.yongbo.cloud"
        } else if mode == .mainBearer && (cur.isEmpty || cur.localizedCaseInsensitiveContains("oa.yongbo.cloud")) {
            draftURL = "https://yongbo.cloud"
        }
    }

    private func triggerLogin() {
        guard !coordinator.isLoggingIn else { return }
        settings.apiBaseURL = draftURL.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            ? "https://oa.yongbo.cloud"
            : draftURL.trimmingCharacters(in: .whitespacesAndNewlines)
        settings.apiAuthMode = selectedMode

        Task {
            await coordinator.login(
                username: username,
                password: password,
                rememberInKeychain: rememberInKeychain
            )
            if coordinator.isAuthenticated {
                password = ""
            }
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
                    Text("首次登录 · 修改初始密码")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(16), weight: .semibold))
                        .foregroundStyle(p.fgColor)
                    Text("欢迎加入永箔，\(context.displayName)（\(context.username)）")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        .foregroundStyle(p.subColor)
                }
            }

            Text("您正在使用管理员发放的一次性初始密码，按安全规范须立即设置长度不少于 8 位的新密码后方可进入工作台。")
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
                YongboQuietButton("取消", settings: settings, action: onCancel)
                YongboPrimaryButton(isSubmitting ? "保存中…" : "保存新密码并进入", settings: settings) {
                    submit()
                }
                .disabled(isSubmitting || newPassword.isEmpty || confirmPassword.isEmpty)
            }
        }
        .padding(24)
        .frame(width: 420)
    }

    private func submit() {
        guard newPassword.count >= 8 else {
            errorText = "新密码长度不能少于 8 位。"
            return
        }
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
