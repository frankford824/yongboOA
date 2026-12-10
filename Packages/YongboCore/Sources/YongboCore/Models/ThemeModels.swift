import Foundation

public struct ThemeRGB: Equatable, Hashable, Sendable, Codable {
    public let r: UInt8
    public let g: UInt8
    public let b: UInt8

    public init(_ r: UInt8, _ g: UInt8, _ b: UInt8) {
        self.r = r
        self.g = g
        self.b = b
    }

    public var redComponent: Double { Double(r) / 255.0 }
    public var greenComponent: Double { Double(g) / 255.0 }
    public var blueComponent: Double { Double(b) / 255.0 }
}

public struct ThemeARGB: Equatable, Hashable, Sendable, Codable {
    public let a: UInt8
    public let r: UInt8
    public let g: UInt8
    public let b: UInt8

    public init(_ a: UInt8, _ r: UInt8, _ g: UInt8, _ b: UInt8) {
        self.a = a
        self.r = r
        self.g = g
        self.b = b
    }

    public var alphaComponent: Double { Double(a) / 255.0 }
    public var redComponent: Double { Double(r) / 255.0 }
    public var greenComponent: Double { Double(g) / 255.0 }
    public var blueComponent: Double { Double(b) / 255.0 }
}

public enum AccentTheme: String, CaseIterable, Identifiable, Sendable, Codable {
    case red
    case blue
    case ink

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .red: "绯红"
        case .blue: "钴蓝"
        case .ink: "墨色"
        }
    }

    public var swatchRGB: ThemeRGB {
        switch self {
        case .red: ThemeRGB(219, 41, 56)
        case .blue: ThemeRGB(29, 91, 214)
        case .ink: ThemeRGB(42, 41, 40)
        }
    }
}

public enum AppSkin: String, CaseIterable, Identifiable, Sendable, Codable {
    case light
    case dark
    case paper
    case eink
    case night
    case ink

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .light: "浅色"
        case .dark: "深色"
        case .paper: "宣纸"
        case .eink: "水墨"
        case .night: "夜读"
        case .ink: "墨黑"
        }
    }

    public var swatchRGB: ThemeRGB {
        switch self {
        case .light: ThemeRGB(244, 243, 241)
        case .dark: ThemeRGB(27, 27, 30)
        case .paper: ThemeRGB(231, 220, 200)
        case .eink: ThemeRGB(228, 227, 223)
        case .night: ThemeRGB(23, 26, 33)
        case .ink: ThemeRGB(7, 7, 8)
        }
    }

    public var isDark: Bool {
        switch self {
        case .dark, .night, .ink: true
        case .light, .paper, .eink: false
        }
    }

    public var isPaperStyle: Bool {
        self == .paper || self == .eink
    }

    /// 浅色/深色/夜读适合充分展现 macOS 26+ Liquid Glass 玻璃通透效果；宣纸/水墨/墨黑则更强调纸墨实体质感。
    public var prefersLiquidGlass: Bool {
        switch self {
        case .light, .dark, .night: true
        case .paper, .eink, .ink: false
        }
    }
}

public enum AppFont: String, CaseIterable, Identifiable, Sendable, Codable {
    case hei
    case song
    case kai
    case yuan

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .hei: "黑体"
        case .song: "宋体"
        case .kai: "楷体"
        case .yuan: "圆体"
        }
    }

    /// macOS 原生中文字体优先候选栈（覆盖苹方、华文宋体、霞鹜文楷/楷体、圆体）。
    public var macOSFontCandidates: [String] {
        switch self {
        case .hei: ["PingFang SC", "Hiragino Sans GB", "Noto Sans SC", "Heiti SC"]
        case .song: ["Songti SC", "STSong", "Noto Serif SC", "Source Han Serif SC"]
        case .kai: ["LXGW WenKai Screen", "LXGW WenKai", "Kaiti SC", "STKaiti"]
        case .yuan: ["Yuanti SC", "Resource Han Rounded SC", "PingFang SC"]
        }
    }

    public var fallbackFontName: String {
        switch self {
        case .hei: "PingFang SC"
        case .song: "Songti SC"
        case .kai: "Kaiti SC"
        case .yuan: "Yuanti SC"
        }
    }

    public func resolveFontFamilyName(installedFonts: Set<String>) -> String {
        for candidate in macOSFontCandidates where installedFonts.contains(candidate) {
            return candidate
        }
        return fallbackFontName
    }
}

/// 渲染与材质性能模式：自动（按皮肤自适应 Liquid Glass）、液态玻璃硬件加速、纯平面省电模式。
public enum RenderPerformanceMode: String, CaseIterable, Identifiable, Sendable, Codable {
    case auto
    case hardware
    case software

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .auto: "自动"
        case .hardware: "液态玻璃（GPU）"
        case .software: "纯平面省电"
        }
    }
}

public enum SettingsTab: String, CaseIterable, Identifiable, Sendable, Codable {
    case appearance
    case workspace
    case shortcuts
    case about

    public var id: String { rawValue }

    public var title: String {
        switch self {
        case .appearance: "外观"
        case .workspace: "工作台"
        case .shortcuts: "快捷键"
        case .about: "关于"
        }
    }
}

/// 精确还原永箔 6 种皮肤 × 3 种点睛色的完整色板。
public struct ThemePalette: Equatable, Sendable {
    public let isDark: Bool
    public let bg: ThemeRGB
    public let feed: ThemeRGB
    public let main: ThemeRGB
    public let card: ThemeRGB
    public let fg: ThemeRGB
    public let sub: ThemeRGB
    public let muted: ThemeRGB
    public let line: ThemeARGB
    public let lineStrong: ThemeARGB
    public let accent: ThemeRGB
    public let accentDeep: ThemeRGB
    public let accentHot: ThemeRGB
    public let accentFg: ThemeRGB
    public let accentSoft: ThemeARGB
    public let accentLine: ThemeARGB
    public let gold: ThemeRGB
    public let goldBg: ThemeARGB
    public let goldLine: ThemeARGB
    public let good: ThemeRGB
    public let goodBg: ThemeARGB
    public let bad: ThemeRGB
    public let badBg: ThemeARGB
    public let artboardBg: ThemeRGB
    public let artboardGrid: ThemeARGB

    public static func build(skin: AppSkin, accent: AccentTheme) -> ThemePalette {
        let dark = skin.isDark

        let base: (ThemeRGB, ThemeRGB, ThemeRGB, ThemeRGB, ThemeRGB, ThemeRGB, ThemeRGB, ThemeARGB, ThemeARGB) = switch skin {
        case .dark:
            (
                ThemeRGB(20, 20, 22), ThemeRGB(25, 25, 28), ThemeRGB(30, 30, 34), ThemeRGB(38, 38, 43),
                ThemeRGB(241, 240, 238), ThemeRGB(183, 180, 174), ThemeRGB(142, 139, 134),
                ThemeARGB(20, 255, 255, 255), ThemeARGB(36, 255, 255, 255)
            )
        case .night:
            (
                ThemeRGB(18, 20, 26), ThemeRGB(23, 26, 33), ThemeRGB(28, 32, 40), ThemeRGB(36, 41, 52),
                ThemeRGB(230, 232, 238), ThemeRGB(174, 180, 194), ThemeRGB(132, 139, 156),
                ThemeARGB(36, 150, 160, 180), ThemeARGB(62, 150, 160, 180)
            )
        case .ink:
            (
                ThemeRGB(7, 7, 8), ThemeRGB(12, 12, 14), ThemeRGB(0, 0, 0), ThemeRGB(18, 18, 20),
                ThemeRGB(228, 228, 230), ThemeRGB(166, 166, 172), ThemeRGB(122, 122, 130),
                ThemeARGB(21, 255, 255, 255), ThemeARGB(42, 255, 255, 255)
            )
        case .paper:
            (
                ThemeRGB(231, 224, 210), ThemeRGB(241, 233, 219), ThemeRGB(246, 240, 228), ThemeRGB(251, 246, 238),
                ThemeRGB(44, 38, 31), ThemeRGB(110, 98, 86), ThemeRGB(154, 140, 124),
                ThemeARGB(31, 92, 68, 42), ThemeARGB(56, 92, 68, 42)
            )
        case .eink:
            (
                ThemeRGB(230, 229, 225), ThemeRGB(240, 239, 236), ThemeRGB(246, 245, 242), ThemeRGB(252, 252, 250),
                ThemeRGB(22, 22, 22), ThemeRGB(85, 85, 85), ThemeRGB(136, 136, 136),
                ThemeARGB(26, 30, 30, 30), ThemeARGB(46, 30, 30, 30)
            )
        case .light:
            (
                ThemeRGB(243, 242, 241), ThemeRGB(247, 246, 245), ThemeRGB(251, 250, 249), ThemeRGB(255, 255, 255),
                ThemeRGB(28, 27, 26), ThemeRGB(94, 90, 86), ThemeRGB(138, 132, 124),
                ThemeARGB(21, 40, 32, 28), ThemeARGB(36, 40, 32, 28)
            )
        }

        let accPack: (ThemeRGB, ThemeRGB, ThemeRGB, ThemeRGB, ThemeARGB, ThemeARGB) = switch accent {
        case .blue:
            (
                ThemeRGB(29, 91, 214), ThemeRGB(20, 62, 154), ThemeRGB(59, 116, 230), ThemeRGB(26, 78, 190),
                ThemeARGB(dark ? 42 : 26, 29, 91, 214), ThemeARGB(76, 29, 91, 214)
            )
        case .ink:
            (
                ThemeRGB(42, 41, 40), ThemeRGB(20, 19, 18), ThemeRGB(58, 56, 54), ThemeRGB(42, 41, 40),
                ThemeARGB(dark ? 54 : 22, dark ? 220 : 28, dark ? 216 : 27, dark ? 212 : 26),
                ThemeARGB(dark ? 80 : 56, dark ? 200 : 28, dark ? 196 : 27, dark ? 192 : 26)
            )
        case .red:
            (
                ThemeRGB(219, 41, 56), ThemeRGB(158, 15, 31), ThemeRGB(224, 52, 67), ThemeRGB(180, 35, 50),
                ThemeARGB(dark ? 44 : 26, 219, 41, 56), ThemeARGB(78, 219, 41, 56)
            )
        }

        let accFg: ThemeRGB = if dark {
            switch accent {
            case .blue: ThemeRGB(147, 184, 255)
            case .ink: ThemeRGB(224, 222, 218)
            case .red: ThemeRGB(255, 179, 184)
            }
        } else {
            accPack.3
        }

        let gold = dark ? ThemeRGB(228, 201, 138) : ThemeRGB(154, 120, 64)
        let goldBg = dark ? ThemeARGB(36, 214, 174, 96) : ThemeARGB(46, 214, 174, 96)
        let goldLine = dark ? ThemeARGB(102, 228, 201, 138) : ThemeARGB(115, 167, 132, 70)

        let good = dark ? ThemeRGB(125, 220, 158) : ThemeRGB(30, 138, 69)
        let goodBg = dark ? ThemeARGB(42, 36, 184, 89) : ThemeARGB(32, 36, 184, 89)

        let bad = dark ? ThemeRGB(255, 142, 152) : ThemeRGB(196, 35, 50)
        let badBg = dark ? ThemeARGB(42, 224, 52, 67) : ThemeARGB(26, 219, 41, 56)

        let artBg = dark ? ThemeRGB(23, 23, 26) : ThemeRGB(231, 225, 214)
        let artGrid = dark ? ThemeARGB(14, 255, 255, 255) : ThemeARGB(16, 90, 70, 50)

        return ThemePalette(
            isDark: dark,
            bg: base.0,
            feed: base.1,
            main: base.2,
            card: base.3,
            fg: base.4,
            sub: base.5,
            muted: base.6,
            line: base.7,
            lineStrong: base.8,
            accent: accPack.0,
            accentDeep: accPack.1,
            accentHot: accPack.2,
            accentFg: accFg,
            accentSoft: accPack.4,
            accentLine: accPack.5,
            gold: gold,
            goldBg: goldBg,
            goldLine: goldLine,
            good: good,
            goodBg: goodBg,
            bad: bad,
            badBg: badBg,
            artboardBg: artBg,
            artboardGrid: artGrid
        )
    }
}
