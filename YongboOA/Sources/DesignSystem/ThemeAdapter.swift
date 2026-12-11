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

    var accentGradient: LinearGradient {
        LinearGradient(colors: [accentHotColor, accentDeepColor], startPoint: .top, endPoint: .bottom)
    }
}

@MainActor
public enum MacFontCatalog {
    public static let installedFamilies: Set<String> = Set(NSFontManager.shared.availableFontFamilies)

    public static func font(_ appFont: AppFont, size: CGFloat, weight: Font.Weight = .regular) -> Font {
        let family = appFont.resolveFontFamilyName(installedFonts: installedFamilies)
        return .custom(family, size: size).weight(weight)
    }
}

/// 永箔工作台统一内容卡片表面（遵循 macOS 26 HIG 与 Windows UiHelpers.Card 规范）：
/// - 内容卡片使用高对比实底 `cardColor` + 1pt 精致边框 `lineColor`，杜绝大面积玻璃叠玻璃导致的重影与文字发糊；
/// - 浮层控件（Toast、工具栏、胶囊按钮）可使用 `yongboGlassSurface` 获得原生 Liquid Glass 质感。
public struct YongboSurfaceModifier: ViewModifier {
    let settings: AppSettings
    let cornerRadius: CGFloat
    let interactive: Bool
    let floatingGlass: Bool

    public func body(content: Content) -> some View {
        let palette = settings.currentPalette
        let shape = RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
        if floatingGlass && settings.usesLiquidGlass {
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
        interactive: Bool = false,
        floatingGlass: Bool = false
    ) -> some View {
        modifier(YongboSurfaceModifier(
            settings: settings,
            cornerRadius: cornerRadius,
            interactive: interactive,
            floatingGlass: floatingGlass
        ))
    }
}

/// 1:1 矢量还原永箔红印品牌图标（#E23B48 → #9E0F1F 渐变底 + 白色几何 Y 字纹，对齐 Windows UiHelpers.BrandMark）。
public struct YongboBrandMark: View {
    public let size: CGFloat

    public init(size: CGFloat = 24) {
        self.size = size
    }

    public var body: some View {
        let radius = max(5, round(size * 0.27))
        ZStack {
            RoundedRectangle(cornerRadius: radius, style: .continuous)
                .fill(
                    LinearGradient(
                        colors: [
                            Color(.sRGB, red: 226 / 255, green: 59 / 255, blue: 72 / 255, opacity: 1),
                            Color(.sRGB, red: 158 / 255, green: 15 / 255, blue: 31 / 255, opacity: 1)
                        ],
                        startPoint: UnitPoint(x: 0.12, y: 0.06),
                        endPoint: UnitPoint(x: 0.91, y: 0.94)
                    )
                )

            GeometryReader { geo in
                let sx = geo.size.width / 64.0
                let sy = geo.size.height / 64.0
                ZStack {
                    // Path 1: M 8,17 L 21,17 L 32.3,30.3 C 33.8,32.2 33.4,33.7 31.5,35.3 L 25.8,40.1 Z
                    Path { p in
                        p.move(to: CGPoint(x: 8 * sx, y: 17 * sy))
                        p.addLine(to: CGPoint(x: 21 * sx, y: 17 * sy))
                        p.addLine(to: CGPoint(x: 32.3 * sx, y: 30.3 * sy))
                        p.addCurve(
                            to: CGPoint(x: 31.5 * sx, y: 35.3 * sy),
                            control1: CGPoint(x: 33.8 * sx, y: 32.2 * sy),
                            control2: CGPoint(x: 33.4 * sx, y: 33.7 * sy)
                        )
                        p.addLine(to: CGPoint(x: 25.8 * sx, y: 40.1 * sy))
                        p.closeSubpath()
                    }
                    .fill(Color.white)

                    // Path 2: M 30.1,27.4 L 44.3,13.2 L 53.7,13.2 L 35.4,31.5 C 34.5,32.4 33.6,32.5 32.9,31.6 Z
                    Path { p in
                        p.move(to: CGPoint(x: 30.1 * sx, y: 27.4 * sy))
                        p.addLine(to: CGPoint(x: 44.3 * sx, y: 13.2 * sy))
                        p.addLine(to: CGPoint(x: 53.7 * sx, y: 13.2 * sy))
                        p.addLine(to: CGPoint(x: 35.4 * sx, y: 31.5 * sy))
                        p.addCurve(
                            to: CGPoint(x: 32.9 * sx, y: 31.6 * sy),
                            control1: CGPoint(x: 34.5 * sx, y: 32.4 * sy),
                            control2: CGPoint(x: 33.6 * sx, y: 32.5 * sy)
                        )
                        p.closeSubpath()
                    }
                    .fill(Color.white)

                    // Path 3: M 26,40.8 C 31.1,37.5 35.2,35.6 38.5,32.2 L 50.2,20 L 57,20 L 37.4,40.6 L 37.4,52.8 L 26,52.8 Z
                    Path { p in
                        p.move(to: CGPoint(x: 26 * sx, y: 40.8 * sy))
                        p.addCurve(
                            to: CGPoint(x: 38.5 * sx, y: 32.2 * sy),
                            control1: CGPoint(x: 31.1 * sx, y: 37.5 * sy),
                            control2: CGPoint(x: 35.2 * sx, y: 35.6 * sy)
                        )
                        p.addLine(to: CGPoint(x: 50.2 * sx, y: 20 * sy))
                        p.addLine(to: CGPoint(x: 57 * sx, y: 20 * sy))
                        p.addLine(to: CGPoint(x: 37.4 * sx, y: 40.6 * sy))
                        p.addLine(to: CGPoint(x: 37.4 * sx, y: 52.8 * sy))
                        p.addLine(to: CGPoint(x: 26 * sx, y: 52.8 * sy))
                        p.closeSubpath()
                    }
                    .fill(Color.white)
                }
            }
        }
        .frame(width: size, height: size)
        .shadow(color: Color.black.opacity(0.12), radius: 3, y: 1)
    }
}
