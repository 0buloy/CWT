using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EasyWT.Rules;

namespace EasyWT.Plugins
{
    /// <summary>Reads and writes plain .xlsx files. An .xlsx is a zip of XML files, so no extra library is needed.</summary>
    public static class Workbook
    {
        private const long LargestPart = 100L * 1024 * 1024;
        private static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        /// <summary>Every sheet in order, as rows of cell text. Empty cells are null.</summary>
        public static List<List<string?[]>> Read(byte[] file)
        {
            try
            {
                using (var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read))
                {
                    var shared = Part(zip, "xl/sharedStrings.xml")?.Elements(X + "si").Select(Text).ToList() ?? new List<string>();
                    var book = Part(zip, "xl/workbook.xml") ?? throw new InvalidDataException();
                    var targets = (Part(zip, "xl/_rels/workbook.xml.rels") ?? throw new InvalidDataException()).Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!);
                    return book.Descendants(X + "sheet").Select(s => targets[(string)s.Attribute(R + "id")!]).Select(t => Part(zip, t.StartsWith("/", StringComparison.Ordinal) ? t.Substring(1) : "xl/" + t))
                        .Where(s => s != null).Select(s => s!.Descendants(X + "row").Select(r => Row(r, shared)).ToList()).ToList();
                }
            }
            catch (Exception e) when (e is InvalidDataException || e is XmlException || e is KeyNotFoundException || e is FormatException || e is ArgumentException || e is OverflowException)
            { throw new RuleException("This file could not be read. Save it as an Excel workbook (.xlsx) without a password and try again."); }
        }

        private static XElement? Part(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name);
            if (entry == null) return null;
            if (entry.Length > LargestPart) throw new RuleException("This Excel file is too large.");
            using (var s = entry.Open()) using (var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = LargestPart })) return XElement.Load(r);
        }

        // Phonetic text (rPh) is a reading aid, not part of the value.
        private static string Text(XElement e) => string.Concat(e.Descendants(X + "t").Where(t => t.Parent!.Name != X + "rPh").Select(t => t.Value));

        private static string?[] Row(XElement row, List<string> shared)
        {
            var cells = new SortedDictionary<int, string?>(); var next = 0;
            foreach (var c in row.Elements(X + "c"))
            {
                var at = (string?)c.Attribute("r") is string a ? Column(a) : next;
                next = at + 1;
                var v = c.Element(X + "v")?.Value; var type = (string?)c.Attribute("t");
                var text = type == "s" ? (v == null ? null : shared[int.Parse(v, CultureInfo.InvariantCulture)]) : type == "inlineStr" ? Text(c) : type == "e" ? null
                    : type == null || type == "n" ? Number(v) : v;
                cells[at] = string.IsNullOrWhiteSpace(text) ? null : text!.Trim();
            }
            var result = new string?[cells.Count == 0 ? 0 : cells.Keys.Last() + 1];
            foreach (var c in cells) result[c.Key] = c.Value;
            return result;
        }
        // Excel stores 1341 as 1341 or 1.341E3, and 0.1 + 0.2 with rounding noise.
        private static string? Number(string? v) => v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && Math.Abs(d) < 1e15 ? Math.Round((decimal)d, 6).ToString("0.######", CultureInfo.InvariantCulture) : v;
        private static int Column(string address)
        {
            var n = 0;
            foreach (var ch in address.TakeWhile(char.IsLetter)) n = n * 26 + char.ToUpperInvariant(ch) - 'A' + 1;
            return n >= 1 && n <= 16384 ? n - 1 : throw new InvalidDataException();
        }

        /// <summary>One sheet with a bold, frozen heading row. Text is always stored as text, so a scanned name starting with = is never run as a formula.</summary>
        public static byte[] Write(string sheet, IReadOnlyList<string> headings, IEnumerable<object?[]> rows)
        {
            const string head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
            const string rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", pkg = "http://schemas.openxmlformats.org/package/2006/";
            var sb = new StringBuilder(head).Append($"<worksheet xmlns=\"{X}\"><sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
            for (var i = 0; i < headings.Count; i++) sb.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{Math.Max(16, headings[i].Length + 4)}\" customWidth=\"1\"/>");
            sb.Append("</cols><sheetData>");
            Append(sb, headings.Cast<object?>(), 1);
            foreach (var row in rows) Append(sb, row, 0);
            sb.Append("</sheetData></worksheet>");
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    void Add(string name, string body) { using (var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) w.Write(body); }
                    Add("[Content_Types].xml", head + $"<Types xmlns=\"{pkg}content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>");
                    Add("_rels/.rels", head + $"<Relationships xmlns=\"{pkg}relationships\"><Relationship Id=\"rId1\" Type=\"{rel}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                    Add("xl/workbook.xml", head + $"<workbook xmlns=\"{X}\" xmlns:r=\"{rel}\"><sheets><sheet name=\"{Safe(sheet)}\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
                    Add("xl/_rels/workbook.xml.rels", head + $"<Relationships xmlns=\"{pkg}relationships\"><Relationship Id=\"rId1\" Type=\"{rel}/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"{rel}/styles\" Target=\"styles.xml\"/></Relationships>");
                    // Styles: 0 plain, 1 heading, 2 amount, 3 date
                    Add("xl/styles.xml", head + $"<styleSheet xmlns=\"{X}\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"dd\\-mmm\\-yyyy\"/></numFmts><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"4\"><xf/><xf fontId=\"1\" applyFont=\"1\"/><xf numFmtId=\"4\" applyNumberFormat=\"1\"/><xf numFmtId=\"164\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>");
                    Add("xl/worksheets/sheet1.xml", sb.ToString());
                }
                return ms.ToArray();
            }
        }

        private static void Append(StringBuilder sb, IEnumerable<object?> cells, int style)
        {
            sb.Append("<row>");
            foreach (var c in cells)
                switch (c)
                {
                    case null: sb.Append("<c/>"); break;
                    case decimal d: sb.Append($"<c s=\"2\"><v>{d.ToString(CultureInfo.InvariantCulture)}</v></c>"); break;
                    case int i: sb.Append($"<c><v>{i.ToString(CultureInfo.InvariantCulture)}</v></c>"); break;
                    case DateTime t: sb.Append($"<c s=\"3\"><v>{t.Date.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>"); break;
                    default: sb.Append($"<c t=\"inlineStr\" s=\"{style}\"><is><t xml:space=\"preserve\">{Safe(c.ToString() ?? "")}</t></is></c>"); break;
                }
            sb.Append("</row>");
        }
        private static string Safe(string s) => System.Security.SecurityElement.Escape(new string(s.Where(XmlConvert.IsXmlChar).ToArray())) ?? "";
    }

    /// <summary>Finds the lines in an Oracle CWT report. Its headings can take two rows, and it ends with a total.</summary>
    public static class OracleReport
    {
        public static List<OracleLine> Lines(byte[] file, string referenceColumn)
        {
            string Key(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            foreach (var sheet in Workbook.Read(file))
                for (var h = 0; h < Math.Min(sheet.Count, 20); h++)
                {
                    int Find(string name, int row) => row < 0 ? -1 : Array.FindIndex(sheet[row], c => Key(c) == Key(name));
                    int Heading(string name) { var i = Find(name, h); return i >= 0 ? i : Find(name, h - 1); }
                    var reference = Find(referenceColumn, h);
                    if (reference < 0) continue;
                    int net = Heading("NET CWT Amount"), partner = Heading("Trading Partner");
                    if (net < 0) throw new RuleException("The report has no \"NET CWT Amount\" column.");
                    var lines = new List<OracleLine>(); var sum = 0m;
                    for (var i = h + 1; i < sheet.Count; i++)
                    {
                        string? Cell(int c) => c >= 0 && c < sheet[i].Length ? sheet[i][c] : null;
                        string? r = Cell(reference), p = Cell(partner), text = Cell(net);
                        if (r == null && p == null && text == null) continue;
                        if (text != null && Amount(text) == null || text == null) throw new RuleException($"Row {i + 1} of the data has no valid NET CWT Amount.");
                        var amount = Amount(text)!.Value;
                        // A total row has no reference or partner, and equals the lines above it.
                        if (r == null && p == null && lines.Count > 0 && Math.Abs(amount - sum) < 0.005m) continue;
                        sum += amount;
                        lines.Add(new OracleLine { Reference = r, TradingPartner = p, NetCwt = Math.Round(amount, 2) });
                    }
                    return lines;
                }
            throw new RuleException($"The report has no \"{referenceColumn}\" column in its first 20 rows.");
        }

        private static decimal? Amount(string text)
        {
            var s = text.Replace(",", "").Replace(" ", "");
            if (s.StartsWith("(", StringComparison.Ordinal) && s.EndsWith(")", StringComparison.Ordinal)) s = "-" + s.Substring(1, s.Length - 2);
            return decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : (decimal?)null;
        }
    }
}
