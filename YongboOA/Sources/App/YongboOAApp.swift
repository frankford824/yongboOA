import SwiftUI
import YongboCore

@main
struct YongboOAApp: App {
    @State private var settings = AppSettings()

    var body: some Scene {
        WindowGroup("永箔工作台") {
            StageOneBootstrapView(settings: settings)
                .frame(minWidth: 960, minHeight: 640)
                .preferredColorScheme(settings.currentPalette.preferredColorScheme)
                .tint(settings.currentPalette.accentColor)
        }
        .windowToolbarStyle(.unified)
        .defaultSize(width: 1220, height: 780)
    }
}

/// 阶段 1 底座验证视图（阶段 2 起将替换为完整认证落地页 + 四域导航工作区）。
private struct StageOneBootstrapView: View {
    @Bindable var settings: AppSettings
    @State private var probeStatus: String = "尚未探测"
    @State private var isProbing = false

    private var palette: ThemePalette { settings.currentPalette }

    var body: some View {
        ZStack {
            palette.bgColor.ignoresSafeArea()

            VStack(spacing: 24) {
                VStack(spacing: 8) {
                    Image(systemName: "building.2.crop.circle.fill")
                        .font(.system(size: 48))
                        .foregroundStyle(palette.accentColor)
                        .symbolRenderingMode(.hierarchical)

                    Text("永箔工作台 · macOS 原生底座就绪")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(22), weight: .semibold))
                        .foregroundStyle(palette.fgColor)

                    Text("Swift 6.4 · macOS 26+ Liquid Glass · 同步业务基线 v1.0.3 (build 4)")
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13)))
                        .foregroundStyle(palette.subColor)
                }

                GlassEffectContainer(spacing: 16) {
                    HStack(spacing: 16) {
                        skinPickerCard
                        accentAndFontCard
                    }
                    .frame(maxWidth: 780)
                }

                HStack(spacing: 12) {
                    Button {
                        Task { await probeServer() }
                    } label: {
                        Label(isProbing ? "探测中…" : "测试服务连通性", systemImage: "network")
                    }
                    .buttonStyle(.glassProminent)
                    .disabled(isProbing)

                    Text(probeStatus)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                        .foregroundStyle(palette.subColor)
                }
                .padding(.horizontal, 18)
                .padding(.vertical, 12)
                .yongboSurface(settings: settings, cornerRadius: 16, interactive: true)
            }
            .padding(32)
        }
    }

    private var skinPickerCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("6 种皮肤")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                .foregroundStyle(palette.fgColor)

            LazyVGrid(columns: [GridItem(.adaptive(minimum: 84))], spacing: 8) {
                ForEach(AppSkin.allCases) { skin in
                    Button {
                        withAnimation(.snappy(duration: 0.2)) {
                            settings.skin = skin
                        }
                    } label: {
                        HStack(spacing: 6) {
                            Circle()
                                .fill(skin.swatchRGB.swiftUIColor)
                                .frame(width: 14, height: 14)
                                .overlay(Circle().strokeBorder(palette.lineStrongColor, lineWidth: 1))
                            Text(skin.label)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12)))
                        }
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 6)
                    }
                    .buttonStyle(.glass)
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings)
    }

    private var accentAndFontCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("点睛色与字体")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                .foregroundStyle(palette.fgColor)

            HStack(spacing: 8) {
                ForEach(AccentTheme.allCases) { accent in
                    Button {
                        settings.accent = accent
                    } label: {
                        HStack(spacing: 6) {
                            Circle()
                                .fill(accent.swatchRGB.swiftUIColor)
                                .frame(width: 12, height: 12)
                            Text(accent.label)
                        }
                    }
                    .buttonStyle(.glass)
                }
            }

            HStack(spacing: 8) {
                ForEach(AppFont.allCases) { font in
                    Button(font.label) {
                        settings.font = font
                    }
                    .buttonStyle(.glass)
                }
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .yongboSurface(settings: settings)
    }

    private func probeServer() async {
        isProbing = true
        defer { isProbing = false }
        let base = YongboHTTPTransport.normalizeBaseURL(settings.apiBaseURL)
        var req = URLRequest(url: base.appendingPathComponent("/v1/auth/me"))
        req.timeoutInterval = 8
        do {
            let (_, resp) = try await URLSession.shared.data(for: req)
            if let http = resp as? HTTPURLResponse {
                probeStatus = "服务可达（\(base.host ?? "") · HTTP \(http.statusCode)）"
            } else {
                probeStatus = "服务响应异常"
            }
        } catch {
            probeStatus = "连接失败：\(error.localizedDescription)"
        }
    }
}
