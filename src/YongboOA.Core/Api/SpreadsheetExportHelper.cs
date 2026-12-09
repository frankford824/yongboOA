using System.IO.Compression;
using System.Security;
using System.Text;

namespace YongboOA.Core.Api;

public sealed record SheetSpec(string Name, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// 纯托管零外部依赖的多 Sheet OpenXML (.xlsx) 与 UTF-8 BOM CSV 生成器，
/// 用于计件统计导出、批次工资单导出、上传台账导出与删除溯源导出。
/// </summary>
public static class SpreadsheetExportHelper
{
    public static byte[] BuildXlsx(IReadOnlyList<SheetSpec> sheets)
    {
        if (sheets.Count == 0)
            throw new ArgumentException("至少需要一个工作表。", nameof(sheets));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(zip, "[Content_Types].xml", BuildContentTypesXml(sheets.Count));
            WriteEntry(zip, "_rels/.rels", RootRelsXml);
            WriteEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheets));
            WriteEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(sheets.Count));
            WriteEntry(zip, "xl/styles.xml", StylesXml);

            for (var i = 0; i < sheets.Count; i++)
                WriteEntry(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildWorksheetXml(sheets[i]));
        }
        return ms.ToArray();
    }

    public static byte[] BuildCsvUtf8Bom(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var sb = new StringBuilder();
        AppendCsvRow(sb, headers);
        foreach (var r in rows)
            AppendCsvRow(sb, r);
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    private static void AppendCsvRow(StringBuilder sb, IReadOnlyList<string> cols)
    {
        for (var i = 0; i < cols.Count; i++)
        {
            if (i > 0) sb.Append(',');
            var v = cols[i] ?? "";
            if (v.Contains(',') || v.Contains('"') || v.Contains('\n') || v.Contains('\r'))
                sb.Append('"').Append(v.Replace("\"", "\"\"")).Append('"');
            else
                sb.Append(v);
        }
        sb.Append("\r\n");
    }

    private static void WriteEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Fastest);
        using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        sw.Write(content);
    }

    private static string BuildContentTypesXml(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");
        sb.Append("""<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""");
        sb.Append("""<Default Extension="xml" ContentType="application/xml"/>""");
        sb.Append("""<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");
        sb.Append("""<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
        for (var i = 1; i <= sheetCount; i++)
            sb.Append($"""<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");
        sb.Append("</Types>");
        return sb.ToString();
    }

    private const string RootRelsXml =
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""";

    private static string BuildWorkbookXml(IReadOnlyList<SheetSpec> sheets)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""");
        for (var i = 0; i < sheets.Count; i++)
        {
            var safeName = SanitizeSheetName(sheets[i].Name, i + 1);
            sb.Append($"""<sheet name="{EscapeXml(safeName)}" sheetId="{i + 1}" r:id="rId{i + 1}"/>""");
        }
        sb.Append("</sheets></workbook>");
        return sb.ToString();
    }

    private static string BuildWorkbookRelsXml(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (var i = 1; i <= sheetCount; i++)
            sb.Append($"""<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>""");
        sb.Append($"""<Relationship Id="rId{sheetCount + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""");
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    private const string StylesXml =
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFF3F4F6"/></patternFill></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="1" borderId="0" xfId="0" applyFont="1" applyFill="1"/></cellXfs></styleSheet>""";

    private static string BuildWorksheetXml(SheetSpec sheet)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");

        AppendXmlRow(sb, 1, sheet.Headers, isHeader: true);
        for (var r = 0; r < sheet.Rows.Count; r++)
            AppendXmlRow(sb, r + 2, sheet.Rows[r], isHeader: false);

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static void AppendXmlRow(StringBuilder sb, int rowIndex, IReadOnlyList<string> cols, bool isHeader)
    {
        sb.Append($"""<row r="{rowIndex}">""");
        var styleAttr = isHeader ? """ s="1" """ : " ";
        for (var c = 0; c < cols.Count; c++)
        {
            var colRef = ColumnLetter(c) + rowIndex;
            var val = cols[c] ?? "";
            if (!isHeader && decimal.TryParse(val, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var num) && !val.StartsWith("0", StringComparison.Ordinal) || val == "0")
            {
                if (!isHeader && decimal.TryParse(val, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var num2))
                {
                    sb.Append($"""<c r="{colRef}"><v>{num2.ToString(System.Globalization.CultureInfo.InvariantCulture)}</v></c>""");
                    continue;
                }
            }
            sb.Append($"""<c r="{colRef}"{styleAttr}t="inlineStr"><is><t>{EscapeXml(val)}</t></is></c>""");
        }
        sb.Append("</row>");
    }

    private static string ColumnLetter(int colIndex)
    {
        var sb = new StringBuilder();
        var n = colIndex + 1;
        while (n > 0)
        {
            var rem = (n - 1) % 26;
            sb.Insert(0, (char)('A' + rem));
            n = (n - 1) / 26;
        }
        return sb.ToString();
    }

    private static string SanitizeSheetName(string name, int fallbackIdx)
    {
        var clean = (name ?? "").Trim();
        foreach (var ch in new[] { '\\', '/', '?', '*', '[', ']', ':' })
            clean = clean.Replace(ch, '_');
        if (string.IsNullOrWhiteSpace(clean)) clean = $"Sheet{fallbackIdx}";
        return clean.Length > 31 ? clean[..31] : clean;
    }

    private static string EscapeXml(string s) => SecurityElement.Escape(s) ?? "";
}
