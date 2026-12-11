using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Web.Mvc;

namespace VIRENDRA.Infrastructure
{
    /// <summary>
    /// Writes a plain one-sheet .xlsx (real Excel file, no extra library): bold header row,
    /// numbers as numbers, dates as dd-MM-yyyy HH:mm text, everything else as text.
    /// Used by the "Export to Excel" buttons on reports.
    /// </summary>
    public static class XlsxWriter
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        /// <summary>Returns a download of the rows; fileName without extension, e.g. "RechargeReport_2026-12-11".</summary>
        public static FileContentResult File(string fileName, string sheetName, IList<string> headers, IEnumerable<object[]> rows)
        {
            return new FileContentResult(Build(sheetName, headers, rows), ContentType)
            {
                FileDownloadName = fileName + ".xlsx"
            };
        }

        public static byte[] Build(string sheetName, IList<string> headers, IEnumerable<object[]> rows)
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    Add(zip, "[Content_Types].xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                        "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                        "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                        "</Types>");
                    Add(zip, "_rels/.rels",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                        "</Relationships>");
                    Add(zip, "xl/workbook.xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                        "<sheets><sheet name=\"" + Esc(SafeSheetName(sheetName)) + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
                    Add(zip, "xl/_rels/workbook.xml.rels",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                        "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
                        "</Relationships>");
                    // Style 0 = normal, 1 = bold header, 2 = number with 2 decimals
                    Add(zip, "xl/styles.xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                        "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
                        "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
                        "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                        "<cellXfs count=\"3\">" +
                        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
                        "<xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
                        "</cellXfs></styleSheet>");

                    var sb = new StringBuilder();
                    sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                    sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
                    sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
                    sb.Append("<sheetData>");
                    int r = 1;
                    sb.Append("<row r=\"1\">");
                    for (int i = 0; i < headers.Count; i++) Cell(sb, i, r, headers[i], 1);
                    sb.Append("</row>");
                    foreach (var row in rows)
                    {
                        r++;
                        sb.Append("<row r=\"").Append(r).Append("\">");
                        for (int i = 0; i < row.Length; i++) Cell(sb, i, r, row[i], 0);
                        sb.Append("</row>");
                    }
                    sb.Append("</sheetData></worksheet>");
                    Add(zip, "xl/worksheets/sheet1.xml", sb.ToString());
                }
                return ms.ToArray();
            }
        }

        private static void Cell(StringBuilder sb, int col, int row, object value, int style)
        {
            if (value == null) return;
            string addr = ColName(col) + row;
            switch (value)
            {
                case decimal d: Num(sb, addr, d.ToString(CultureInfo.InvariantCulture), style == 1 ? 1 : 2); return;
                case double f:  Num(sb, addr, f.ToString("R", CultureInfo.InvariantCulture), style == 1 ? 1 : 2); return;
                case int n:     Num(sb, addr, n.ToString(CultureInfo.InvariantCulture), style); return;
                case long l:    Num(sb, addr, l.ToString(CultureInfo.InvariantCulture), style); return;
                case DateTime t: value = t.ToString("dd-MM-yyyy HH:mm:ss"); break;
            }
            string s = Convert.ToString(value, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(s)) return;
            sb.Append("<c r=\"").Append(addr).Append("\" t=\"inlineStr\"").Append(style > 0 ? " s=\"" + style + "\"" : "")
              .Append("><is><t xml:space=\"preserve\">").Append(Esc(s)).Append("</t></is></c>");
        }

        private static void Num(StringBuilder sb, string addr, string v, int style) =>
            sb.Append("<c r=\"").Append(addr).Append("\"").Append(style > 0 ? " s=\"" + style + "\"" : "")
              .Append("><v>").Append(v).Append("</v></c>");

        private static string ColName(int i)
        {
            string s = "";
            for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
            return s;
        }

        // XML-escape and drop characters XML 1.0 can't hold (control chars from vendor messages)
        private static string Esc(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
                if (ch == '\t' || ch == '\n' || ch == '\r' || ch >= 0x20) sb.Append(ch);
            return SecurityElement.Escape(sb.ToString());
        }

        private static string SafeSheetName(string name)
        {
            name = string.IsNullOrWhiteSpace(name) ? "Sheet1" : name;
            foreach (char ch in new[] { '\\', '/', '?', '*', '[', ']', ':' }) name = name.Replace(ch, ' ');
            return name.Length > 31 ? name.Substring(0, 31) : name;
        }

        private static void Add(ZipArchive zip, string path, string content)
        {
            var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
            using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                w.Write(content);
        }
    }
}
