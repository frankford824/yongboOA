import Foundation
import Testing
@testable import YongboCore

@Suite("主题色板、设置持久化、通知排序与容错工具")
struct DomainAndThemeTests {
    @Test("6 种皮肤 × 3 种点睛色均可正确构建完整色板")
    func allThemeCombinationsBuildCleanly() {
        for skin in AppSkin.allCases {
            for accent in AccentTheme.allCases {
                let palette = ThemePalette.build(skin: skin, accent: accent)
                #expect(palette.isDark == skin.isDark)
                #expect(palette.accent == accent.swatchRGB)
            }
        }
        #expect(AppSkin.light.prefersLiquidGlass == true)
        #expect(AppSkin.paper.prefersLiquidGlass == false)
    }

    @Test("AppSettings 原子落盘与重载保持一致且缩放边界钳位")
    @MainActor
    func appSettingsPersistenceAndClamping() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("yongbo-settings-\(UUID().uuidString)")
        let file = dir.appendingPathComponent("settings.json")
        defer { try? FileManager.default.removeItem(at: dir) }

        let s1 = AppSettings(fileURL: file)
        s1.skin = .night
        s1.accent = .blue
        s1.font = .kai
        s1.uiScalePercent = 200 // 超出上限应钳位到 125
        s1.lanMediaAccelerationEnabled = true
        #expect(s1.uiScalePercent == 125)

        let s2 = AppSettings(fileURL: file)
        #expect(s2.skin == .night)
        #expect(s2.accent == .blue)
        #expect(s2.font == .kai)
        #expect(s2.uiScalePercent == 125)
        #expect(s2.lanMediaAccelerationEnabled == true)
    }

    @Test("通知优先级推断、相对时间与三模式排序")
    func notificationPriorityAndSorting() {
        #expect(NotificationHelper.inferPriority(sourceKind: "task", notificationType: "reject", title: "设计稿被驳回", body: nil, isUnread: true) == .urgent)
        #expect(NotificationHelper.inferPriority(sourceKind: "finance", notificationType: "todo", title: "新报销单", body: nil, isUnread: true) == .high)
        #expect(NotificationHelper.inferPriority(sourceKind: "system", notificationType: "info", title: "日常播报", body: nil, isUnread: false) == .normal)

        let now = Date(timeIntervalSince1970: 1_765_360_000)
        #expect(NotificationHelper.formatRelativeTime(now.addingTimeInterval(-30), now: now) == "刚刚")
        #expect(NotificationHelper.formatRelativeTime(now.addingTimeInterval(-600), now: now) == "10 分钟前")

        let a = NotificationItem(id: "a", backendId: 1, priority: .normal, createdAt: now.addingTimeInterval(-60), isRead: true)
        let b = NotificationItem(id: "b", backendId: 2, priority: .urgent, createdAt: now.addingTimeInterval(-600), isRead: false)
        let c = NotificationItem(id: "c", backendId: 3, priority: .high, createdAt: now.addingTimeInterval(-120), isRead: false)

        #expect(NotificationHelper.sort([a, b, c], mode: .time).map(\.id) == ["a", "c", "b"])
        #expect(NotificationHelper.sort([a, b, c], mode: .unread).map(\.id) == ["c", "b", "a"])
        #expect(NotificationHelper.sort([a, b, c], mode: .priority).map(\.id) == ["b", "c", "a"])
    }

    @Test("SafeDecimal 与 NaiveUtc 时间解析容错")
    func safeDecimalAndNaiveUtcParsing() throws {
        struct Payload: Decodable {
            let a: SafeDecimal
            let b: SafeDecimal
            let c: SafeDecimal
        }
        let json = #"{"a": 128.5, "b": "99.25", "c": ""}"#
        let decoded = try YongboJSON.decoder.decode(Payload.self, from: Data(json.utf8))
        #expect(decoded.a.value == Decimal(string: "128.5"))
        #expect(decoded.b.value == Decimal(string: "99.25"))
        #expect(decoded.c.value == 0)

        let utcNoSuffix = try #require(ApiValueHelpers.parseNaiveUtcOrOffset("2026-12-09T03:19:00"))
        let utcExplicit = try #require(ApiValueHelpers.parseNaiveUtcOrOffset("2026-12-09T03:19:00Z"))
        #expect(utcNoSuffix == utcExplicit)
    }
}
