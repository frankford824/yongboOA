import Compression
import Foundation

public struct SheetSpec: Equatable, Sendable {
    public let name: String
    public let headers: [String]
    public let rows: [[String]]

    public init(name: String, headers: [String], rows: [[String]]) {
        self.name = name
        self.headers = headers
        self.rows = rows
    }
}

/// 零外部依赖的多 Sheet OpenXML (`.xlsx`) 与 UTF-8 BOM `.csv` 生成器（对齐 Windows SpreadsheetExportHelper）。
/// 使用纯 Swift ZIP 容器 + Apple `Compression` Raw Deflate + IEEE 802.3 CRC32，Excel / Numbers / WPS 100% 兼容。
public enum SpreadsheetExportHelper {
    public static func buildXlsx(sheets: [SheetSpec]) throws -> Data {
        guard !sheets.isEmpty else {
            throw NSError(domain: "YongboExport", code: 1, userInfo: [NSLocalizedDescriptionKey: "至少需要一个工作表。"])
        }

        var entries: [(path: String, data: Data)] = [
            ("[Content_Types].xml", Data(buildContentTypesXML(sheetCount: sheets.count).utf8)),
            ("_rels/.rels", Data(rootRelsXML.utf8)),
            ("xl/workbook.xml", Data(buildWorkbookXML(sheets: sheets).utf8)),
            ("xl/_rels/workbook.xml.rels", Data(buildWorkbookRelsXML(sheetCount: sheets.count).utf8)),
            ("xl/styles.xml", Data(stylesXML.utf8))
        ]

        for (index, sheet) in sheets.enumerated() {
            let xml = buildWorksheetXML(sheet: sheet)
            entries.append(("xl/worksheets/sheet\(index + 1).xml", Data(xml.utf8)))
        }

        return buildZipArchive(entries: entries)
    }

    public static func buildCsvUtf8Bom(headers: [String], rows: [[String]]) -> Data {
        var lines: [String] = []
        lines.reserveCapacity(rows.count + 1)
        lines.append(formatCsvRow(headers))
        for row in rows {
            lines.append(formatCsvRow(row))
        }
        var data = Data([0xEF, 0xBB, 0xBF])
        data.append(Data(lines.joined(separator: "\r\n").utf8))
        data.append(Data("\r\n".utf8))
        return data
    }

    private static func formatCsvRow(_ cols: [String]) -> String {
        cols.map { raw in
            if raw.contains(",") || raw.contains("\"") || raw.contains("\n") || raw.contains("\r") {
                return "\"\(raw.replacingOccurrences(of: "\"", with: "\"\""))\""
            }
            return raw
        }.joined(separator: ",")
    }

    // MARK: - OpenXML Builders

    private static let rootRelsXML = """
    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
      <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
    </Relationships>
    """

    private static let stylesXML = """
    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
    <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
      <fonts count="2">
        <font><sz val="11"/><name val="PingFang SC"/></font>
        <font><b/><sz val="11"/><name val="PingFang SC"/></font>
      </fonts>
      <fills count="3">
        <fill><patternFill patternType="none"/></fill>
        <fill><patternFill patternType="gray125"/></fill>
        <fill><patternFill patternType="solid"><fgColor rgb="FFF2F4F7"/><bgColor indexed="64"/></patternFill></fill>
      </fills>
      <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
      <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
      <cellXfs count="2">
        <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
        <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
      </cellXfs>
    </styleSheet>
    """

    private static func buildContentTypesXML(sheetCount: Int) -> String {
        var overrides = ""
        for i in 1...sheetCount {
            overrides += #"<Override PartName="/xl/worksheets/sheet\#(i).xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>"#
        }
        return """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
          <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
          \(overrides)
        </Types>
        """
    }

    private static func buildWorkbookXML(sheets: [SheetSpec]) -> String {
        var usedNames = Set<String>()
        var sheetNodes = ""
        for (idx, sheet) in sheets.enumerated() {
            var safe = sanitizeSheetName(sheet.name, fallback: "Sheet\(idx + 1)")
            var suffix = 2
            while usedNames.contains(safe) {
                let candidate = "\(safe.prefix(27))_\(suffix)"
                safe = candidate
                suffix += 1
            }
            usedNames.insert(safe)
            sheetNodes += #"<sheet name="\#(escapeXML(safe))" sheetId="\#(idx + 1)" r:id="rId\#(idx + 1)"/>"#
        }
        return """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets>\(sheetNodes)</sheets>
        </workbook>
        """
    }

    private static func buildWorkbookRelsXML(sheetCount: Int) -> String {
        var rels = ""
        for i in 1...sheetCount {
            rels += #"<Relationship Id="rId\#(i)" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet\#(i).xml"/>"#
        }
        rels += #"<Relationship Id="rId\#(sheetCount + 1)" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>"#
        return """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">\(rels)</Relationships>
        """
    }

    private static func buildWorksheetXML(sheet: SheetSpec) -> String {
        var rowsXML = ""
        rowsXML.reserveCapacity((sheet.rows.count + 1) * 128)

        // Header row (style index 1 = bold + light tint)
        rowsXML += buildRowXML(rowIndex: 1, values: sheet.headers, styleIndex: 1, allowNumeric: false)

        for (idx, row) in sheet.rows.enumerated() {
            rowsXML += buildRowXML(rowIndex: idx + 2, values: row, styleIndex: 0, allowNumeric: true)
        }

        return """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>
          <sheetData>\(rowsXML)</sheetData>
        </worksheet>
        """
    }

    private static func buildRowXML(rowIndex: Int, values: [String], styleIndex: Int, allowNumeric: Bool) -> String {
        var cells = ""
        for (colIdx, raw) in values.enumerated() {
            let ref = "\(columnLetters(for: colIdx))\(rowIndex)"
            if allowNumeric, isPlainNumeric(raw) {
                cells += #"<c r="\#(ref)" s="\#(styleIndex)"><v>\#(raw)</v></c>"#
            } else {
                cells += #"<c r="\#(ref)" s="\#(styleIndex)" t="inlineStr"><is><t xml:space="preserve">\#(escapeXML(raw))</t></is></c>"#
            }
        }
        return #"<row r="\#(rowIndex)">\#(cells)</row>"#
    }

    private static func isPlainNumeric(_ raw: String) -> Bool {
        let s = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !s.isEmpty, s.count <= 15 else { return false }
        // 避免前导零单号（如 0068）被 Excel 吞掉
        if s.count > 1, s.hasPrefix("0"), !s.hasPrefix("0.") { return false }
        if s.hasPrefix("-0"), s.count > 2, !s.hasPrefix("-0.") { return false }
        return Double(s) != nil && !s.contains("e") && !s.contains("E")
    }

    private static func columnLetters(for zeroBasedIndex: Int) -> String {
        var n = zeroBasedIndex + 1
        var out = ""
        while n > 0 {
            let rem = (n - 1) % 26
            let scalar = UnicodeScalar(65 + rem)!
            out.insert(Character(scalar), at: out.startIndex)
            n = (n - 1) / 26
        }
        return out
    }

    private static func sanitizeSheetName(_ raw: String, fallback: String) -> String {
        let forbidden = CharacterSet(charactersIn: "[]:*?/\\")
        let cleaned = raw.unicodeScalars.map { forbidden.contains($0) ? Character("_") : Character($0) }
        let trimmed = String(cleaned).trimmingCharacters(in: .whitespacesAndNewlines)
        let prefix = String(trimmed.prefix(31))
        return prefix.isEmpty ? fallback : prefix
    }

    private static func escapeXML(_ raw: String) -> String {
        var out = ""
        out.reserveCapacity(raw.count)
        for ch in raw {
            switch ch {
            case "&": out += "&amp;"
            case "<": out += "&lt;"
            case ">": out += "&gt;"
            case "\"": out += "&quot;"
            case "'": out += "&apos;"
            default:
                if let scalar = ch.unicodeScalars.first, scalar.value < 0x20,
                   scalar.value != 0x09 && scalar.value != 0x0A && scalar.value != 0x0D {
                    continue
                }
                out.append(ch)
            }
        }
        return out
    }

    // MARK: - Minimal RFC 1951 / ZIP Archive Writer

    private struct CentralDirEntry {
        let pathData: Data
        let crc32: UInt32
        let compressedSize: UInt32
        let uncompressedSize: UInt32
        let method: UInt16
        let localHeaderOffset: UInt32
    }

    private static func buildZipArchive(entries: [(path: String, data: Data)]) -> Data {
        var archive = Data()
        var centralDir: [CentralDirEntry] = []

        for entry in entries {
            let pathData = Data(entry.path.utf8)
            let rawData = entry.data
            let crc = crc32(rawData)
            let deflated = rawDeflate(rawData)

            let useDeflate = deflated != nil && deflated!.count < rawData.count
            let payload = useDeflate ? deflated! : rawData
            let method: UInt16 = useDeflate ? 8 : 0
            let offset = UInt32(archive.count)

            // Local file header
            archive.appendLE(UInt32(0x04034B50))
            archive.appendLE(UInt16(20)) // version needed
            archive.appendLE(UInt16(0x0800)) // UTF-8 filename flag
            archive.appendLE(method)
            archive.appendLE(UInt16(0)) // mod time
            archive.appendLE(UInt16(0)) // mod date
            archive.appendLE(crc)
            archive.appendLE(UInt32(payload.count))
            archive.appendLE(UInt32(rawData.count))
            archive.appendLE(UInt16(pathData.count))
            archive.appendLE(UInt16(0)) // extra length
            archive.append(pathData)
            archive.append(payload)

            centralDir.append(CentralDirEntry(
                pathData: pathData,
                crc32: crc,
                compressedSize: UInt32(payload.count),
                uncompressedSize: UInt32(rawData.count),
                method: method,
                localHeaderOffset: offset
            ))
        }

        let centralDirOffset = UInt32(archive.count)
        for item in centralDir {
            archive.appendLE(UInt32(0x02014B50))
            archive.appendLE(UInt16(20)) // version made by
            archive.appendLE(UInt16(20)) // version needed
            archive.appendLE(UInt16(0x0800)) // UTF-8
            archive.appendLE(item.method)
            archive.appendLE(UInt16(0))
            archive.appendLE(UInt16(0))
            archive.appendLE(item.crc32)
            archive.appendLE(item.compressedSize)
            archive.appendLE(item.uncompressedSize)
            archive.appendLE(UInt16(item.pathData.count))
            archive.appendLE(UInt16(0)) // extra
            archive.appendLE(UInt16(0)) // comment
            archive.appendLE(UInt16(0)) // disk start
            archive.appendLE(UInt16(0)) // internal attr
            archive.appendLE(UInt32(0)) // external attr
            archive.appendLE(item.localHeaderOffset)
            archive.append(item.pathData)
        }

        let centralDirSize = UInt32(archive.count) - centralDirOffset
        // End of Central Directory Record
        archive.appendLE(UInt32(0x06054B50))
        archive.appendLE(UInt16(0))
        archive.appendLE(UInt16(0))
        archive.appendLE(UInt16(centralDir.count))
        archive.appendLE(UInt16(centralDir.count))
        archive.appendLE(centralDirSize)
        archive.appendLE(centralDirOffset)
        archive.appendLE(UInt16(0))

        return archive
    }

    private static func rawDeflate(_ input: Data) -> Data? {
        guard !input.isEmpty else { return nil }
        let dstCapacity = max(input.count + 64, 512)
        var dst = Data(count: dstCapacity)
        let compressedSize: Int = input.withUnsafeBytes { srcBuf in
            dst.withUnsafeMutableBytes { dstBuf in
                guard let srcPtr = srcBuf.bindMemory(to: UInt8.self).baseAddress,
                      let dstPtr = dstBuf.bindMemory(to: UInt8.self).baseAddress else { return 0 }
                return compression_encode_buffer(
                    dstPtr,
                    dstCapacity,
                    srcPtr,
                    input.count,
                    nil,
                    COMPRESSION_ZLIB
                )
            }
        }
        guard compressedSize > 0 else { return nil }
        dst.count = compressedSize
        return dst
    }

    private static let crcTable: [UInt32] = {
        (0..<256).map { i -> UInt32 in
            var c = UInt32(i)
            for _ in 0..<8 {
                c = (c & 1) != 0 ? (0xEDB88320 ^ (c >> 1)) : (c >> 1)
            }
            return c
        }
    }()

    private static func crc32(_ data: Data) -> UInt32 {
        var crc: UInt32 = 0xFFFFFFFF
        for byte in data {
            let idx = Int((crc ^ UInt32(byte)) & 0xFF)
            crc = crcTable[idx] ^ (crc >> 8)
        }
        return crc ^ 0xFFFFFFFF
    }
}

private extension Data {
    mutating func appendLE(_ value: UInt16) {
        var le = value.littleEndian
        Swift.withUnsafeBytes(of: &le) { append(contentsOf: $0) }
    }

    mutating func appendLE(_ value: UInt32) {
        var le = value.littleEndian
        Swift.withUnsafeBytes(of: &le) { append(contentsOf: $0) }
    }
}
