import AppKit
import SwiftUI
import YongboCore

public extension ThemeRGB {
    var swiftUIColor: Color {
        Color(.sRGB, red: redComponent, green: greenComponent, blue: blueComponent, opacity: 1.0)
    }
}

public extension ThemeARGB {
    var swiftUIColor: Color {
        Color(.sRGB, red: redComponent, green: greenComponent, blue: blueComponent, opacity: alphaComponent)
    }
}

public extension ThemePalette {
    var bgColor: Color { bg.swiftUIColor }
    var feedColor: Color { feed.swiftUIColor }
    var mainColor: Color { main.swiftUIColor }
    var cardColor: Color { card.swiftUIColor }
    var fgColor: Color { fg.swiftUIColor }
    var subColor: Color { sub.swiftUIColor }
    var mutedColor: Color { muted.swiftUIColor }
    var lineColor: Color { line.swiftUIColor }
    var lineStrongColor: Color { lineStrong.swiftUIColor }
    var accentColor: Color { accent.swiftUIColor }
    var accentDeepColor: Color { accentDeep.swiftUIColor }
    var accentHotColor: Color { accentHot.swiftUIColor }
    var accentFgColor: Color { accentFg.swiftUIColor }
    var accentSoftColor: Color { accentSoft.swiftUIColor }
    var accentLineColor: Color { accentLine.swiftUIColor }
    var goldColor: Color { gold.swiftUIColor }
    var goldBgColor: Color { goldBg.swiftUIColor }
    var goldLineColor: Color { goldLine.swiftUIColor }
    var goodColor: Color { good.swiftUIColor }
    var goodBgColor: Color { goodBg.swiftUIColor }
    var badColor: Color { bad.swiftUIColor }
    var badBgColor: Color { badBg.swiftUIColor }
    var artboardBgColor: Color { artboardBg.swiftUIColor }
    var artboardGridColor: Color { artboardGrid.swiftUIColor }
    var preferredColorScheme: ColorScheme { isDark ? .dark : .light }
}

@MainActor
public enum MacFontCatalog {
    public static let installedFamilies: Set<String> = Set(NSFontManager.shared.availableFontFamilies)

    public static func font(_ appFont: AppFont, size: CGFloat, weight: Font.Weight = .regular) -> Font {
        let family = appFont.resolveFontFamilyName(installedFonts: installedFamilies)
        return .custom(family, size: size).weight(weight)
    }
}

/// 永箔工作台自适应液态玻璃卡片容器：
/// - 浅色/深色/夜读（或强制硬件模式）下启用 macOS 26+ 原生 Liquid Glass `.glassEffect(_:in:)`；
/// - 宣纸/水墨/墨黑（或纯平面省电模式）下使用永箔高保真纸墨色板卡片，兼顾审美与低功耗。
public struct YongboSurfaceModifier: ViewModifier {
    let settings: AppSettings
    let cornerRadius: CGFloat
    let interactive: Bool

    public func body(content: Content) -> some View {
        let palette = settings.currentPalette
        let shape = RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
        if settings.usesLiquidGlass {
            content
                .glassEffect(
                    interactive ? .regular.interactive() : .regular,
                    in: shape
                )
        } else {
            content
                .background(palette.cardColor, in: shape)
                .overlay(shape.strokeBorder(palette.lineColor, lineWidth: 1))
        }
    }
}

public extension View {
    func yongboSurface(
        settings: AppSettings,
        cornerRadius: CGFloat = 14,
        interactive: Bool = false
    ) -> some View {
        modifier(YongboSurfaceModifier(settings: settings, cornerRadius: cornerRadius, interactive: interactive))
    }
}
