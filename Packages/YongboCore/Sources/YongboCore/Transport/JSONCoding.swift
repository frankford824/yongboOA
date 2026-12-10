import Foundation

/// 统一 JSON 编解码与数值/时间容错工具（对齐 ApiValueHelpers 与 NaiveUtcDateTimeOffsetConverter）。
public enum YongboJSON {
    public static var decoder: JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let container = try decoder.singleValueContainer()
            let raw = try container.decode(String.self)
            if let date = ApiValueHelpers.parseNaiveUtcOrOffset(raw) {
                return date
            }
            throw DecodingError.dataCorruptedError(in: container, debugDescription: "无法解析日期字符串：\(raw)")
        }
        return decoder
    }

    public static var encoder: JSONEncoder {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }
}

/// 金额容错包装器：兼容数字、字符串数字、空字符串、null（防止 settlement_visible=false 脱敏崩溃）。
public struct SafeDecimal: Equatable, Hashable, Sendable, Codable {
    public var value: Decimal

    public init(_ value: Decimal = 0) {
        self.value = value
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        if container.decodeNil() {
            value = 0
            return
        }
        if let dec = try? container.decode(Decimal.self) {
            value = dec
            return
        }
        if let str = try? container.decode(String.self),
           let parsed = ApiValueHelpers.parseDecimal(str) {
            value = parsed
            return
        }
        if let dbl = try? container.decode(Double.self) {
            value = Decimal(dbl)
            return
        }
        value = 0
    }

    public func encode(to encoder: Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(value)
    }
}

public enum ApiValueHelpers {
    public static func parseDecimal(_ raw: String?) -> Decimal? {
        guard let trimmed = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return nil
        }
        let cleaned = trimmed.replacingOccurrences(of: ",", with: "")
        return Decimal(string: cleaned, locale: Locale(identifier: "en_US_POSIX"))
    }

    public static func parseInt64(_ raw: String?) -> Int64 {
        guard let trimmed = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return 0
        }
        return Int64(trimmed) ?? 0
    }

    public static func centsToYuan(_ cents: Int64) -> Decimal {
        Decimal(cents) / 100
    }

    public static func formatYuan(_ amount: Decimal) -> String {
        let nf = NumberFormatter()
        nf.locale = Locale(identifier: "zh_CN")
        nf.numberStyle = .decimal
        nf.minimumFractionDigits = 2
        nf.maximumFractionDigits = 2
        let text = nf.string(from: amount as NSDecimalNumber) ?? "0.00"
        return "¥\(text)"
    }

    public static func formatCents(_ cents: Int64) -> String {
        formatYuan(centsToYuan(cents))
    }

    public static func formatBytes(_ bytes: Int64?) -> String {
        guard let bytes, bytes >= 0 else { return "" }
        if bytes < 1024 { return "\(bytes) B" }
        if bytes < 1024 * 1024 {
            return String(format: "%.1f KB", Double(bytes) / 1024.0)
        }
        if bytes < 1024 * 1024 * 1024 {
            return String(format: "%.1f MB", Double(bytes) / (1024.0 * 1024.0))
        }
        return String(format: "%.2f GB", Double(bytes) / (1024.0 * 1024.0 * 1024.0))
    }

    /// 解析可能缺失时区后缀的 UTC 时间戳：
    /// - 含显式时区（Z / z / ±HH:MM / ±HHMM）按原时区解析；
    /// - 含时间部分但缺失时区后缀（如 `2026-12-09T03:19:00`）按 UTC 解析；
    /// - 纯日期（`yyyy-MM-dd`）保持本地 00:00。
    public static func parseNaiveUtcOrOffset(_ raw: String?) -> Date? {
        guard let s = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !s.isEmpty else {
            return nil
        }

        if let sepIdx = s.firstIndex(where: { $0 == "T" || $0 == "t" || $0 == " " }) {
            let timePart = s[s.index(after: sepIdx)...]
            let hasExplicitZone = s.hasSuffix("Z") || s.hasSuffix("z") || timePart.contains("+") || timePart.contains("-")
            if hasExplicitZone {
                let isoFrac = ISO8601DateFormatter()
                isoFrac.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
                if let d = isoFrac.date(from: s) { return d }

                let iso = ISO8601DateFormatter()
                iso.formatOptions = [.withInternetDateTime]
                if let d = iso.date(from: s) { return d }

                // 兼容空格分隔 + 偏移格式（例如 2026-12-09 03:19:00+08:00）
                let normalized = s.replacingOccurrences(of: " ", with: "T")
                if let d = isoFrac.date(from: normalized) ?? iso.date(from: normalized) { return d }
            } else {
                let normalized = s.replacingOccurrences(of: " ", with: "T") + "Z"
                let isoFrac = ISO8601DateFormatter()
                isoFrac.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
                if let d = isoFrac.date(from: normalized) { return d }

                let iso = ISO8601DateFormatter()
                iso.formatOptions = [.withInternetDateTime]
                if let d = iso.date(from: normalized) { return d }
            }
        } else {
            let df = DateFormatter()
            df.locale = Locale(identifier: "en_US_POSIX")
            df.timeZone = .current
            df.dateFormat = "yyyy-MM-dd"
            if let d = df.date(from: s) { return d }
        }
        return nil
    }

    public static func formatCompactDocId(_ id: String?) -> String {
        guard let s = id?.trimmingCharacters(in: .whitespacesAndNewlines), !s.isEmpty else { return "" }
        let hexSet = CharacterSet(charactersIn: "0123456789abcdefABCDEF")
        if s.count >= 24 && !s.contains("-") && s.unicodeScalars.allSatisfy({ hexSet.contains($0) }) {
            return "\(s.prefix(8))…\(s.suffix(6))"
        }
        return s
    }
}
