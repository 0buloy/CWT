using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using EasyWT.Rules;

namespace EasyWT.Plugins
{
    /// <summary>Turns the raw AI result into certificate and support form data. It takes the answer of the Copilot Studio
    /// prompt and the result of an AI Builder document model. The field names are the ones listed in docs/ai-model.md.</summary>
    public sealed class Reading
    {
        private readonly Dictionary<string, XElement> labels = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, XElement> tables = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        private decimal lowest = 1m;
        /// <summary>What a person should look at.</summary>
        public List<string> Problems { get; } = new List<string>();

        public Reading(string predictionJson)
        {
            XElement root;
            try { using (var r = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(predictionJson), new XmlDictionaryReaderQuotas { MaxStringContentLength = 10000000, MaxDepth = 64, MaxArrayLength = 10000000 })) root = XElement.Load(r); }
            catch (Exception e) when (e is XmlException || e is FormatException) { throw new RuleException("The AI reading could not be read."); }
            foreach (var (part, target) in new[] { ("labels", labels), ("tables", tables) })
                foreach (var e in Children(Child(root, part))) target[Name(e)] = e;
            if (labels.Count == 0) foreach (var table in new[] { "IncomePayments", "SupportLines" }) if (Child(root, table) != null) TakeAnswer(root, table);
            if (labels.Count == 0) throw new RuleException("The AI reading has no fields. Check that the right prompt or model is selected and published.");
        }

        /// <summary>A prompt answers with plain values and no confidence, so a person checks every certificate it reads.</summary>
        private void TakeAnswer(XElement root, string table)
        {
            XElement Cell(XElement e) => new XElement("cell", new XAttribute("item", Name(e)), new XElement("value", e.Value));
            lowest = 0m;
            foreach (var e in Children(root).Where(e => !e.HasElements)) labels[Name(e).Replace("Signed", "Signature")] = Cell(e);
            tables[table] = new XElement("table", new XElement("entries", Children(Child(root, table)).Select(line => new XElement("entry", Children(line).Select(Cell)))));
            var unsure = Child(root, "Unsure")?.DescendantsAndSelf().Where(e => !e.HasElements && !string.IsNullOrWhiteSpace(e.Value)).Select(e => e.Value.Trim()).ToList();
            if (unsure?.Count > 0) Problems.Add("the AI was unsure about " + string.Join(", ", unsure));
        }

        public CertificateData Certificate(DateTime scanDate)
        {
            var c = new CertificateData
            {
                ScanDate = scanDate, PeriodFrom = ReadDate("PeriodFrom"), PeriodTo = ReadDate("PeriodTo"),
                PayeeTin = Tin("PayeeTin", true), PayeeName = Field("PayeeName"), PayeeAddress = Field("PayeeAddress"), PayeeZip = Compact(Field("PayeeZip")),
                PayorTin = Tin("PayorTin", true), PayorName = Field("PayorName", true), PayorAddress = Field("PayorAddress"), PayorZip = Compact(Field("PayorZip")),
                PayorSignatory = Signatory("Payor"), PayeeSignatory = Signatory("Payee"),
                Lines = Rows("IncomePayments", "Nature", "Atc", "Month1", "Month2", "Month3", "Total", "TaxWithheld")
                    // The form's own total row is not an income line.
                    .Where(r => !(Compact(r.Text("Atc")) is null && (r.Text("Nature") ?? "").TrimStart().StartsWith("total", StringComparison.OrdinalIgnoreCase)))
                    .Select(r => new IncomeLine
                    {
                        Nature = r.Text("Nature"), AtcCode = Compact(r.Text("Atc"))?.ToUpperInvariant(), Month1 = Amount(r, "Month1"), Month2 = Amount(r, "Month2"), Month3 = Amount(r, "Month3"),
                        Total = Amount(r, "Total", true) ?? 0m, TaxWithheld = Amount(r, "TaxWithheld", true) ?? 0m
                    }).ToList()
            };
            if (c.Lines.Count == 0) Doubt("No income lines were read");
            c.Confidence = lowest;
            return c;
        }

        public SupportFormJson SupportForm()
        {
            var lines = Rows("SupportLines", "Reference", "RefDate", "TaxBase", "Vat", "Cwt").Where(r => !(r.Text("Reference") ?? "").TrimStart().StartsWith("total", StringComparison.OrdinalIgnoreCase))
                .Select(r => new SupportLineJson
                {
                    Reference = Reference(r), RefDate = LineDate(r)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    TaxBase = Amount(r, "TaxBase", signed: true) ?? 0m, Vat = Amount(r, "Vat", signed: true) ?? 0m, Cwt = Amount(r, "Cwt", true, true) ?? 0m
                }).ToList();
            // Nobody corrects a support form, so the totals printed on it are the best check on the lines.
            CheckTotal("TotalTaxBase", "tax base", lines.Sum(l => l.TaxBase)); CheckTotal("TotalVat", "VAT", lines.Sum(l => l.Vat)); CheckTotal("TotalCwt", "CWT", lines.Sum(l => l.Cwt));
            return new SupportFormJson { PayorName = Field("PayorName"), PayorTin = Tin("PayorTin"), Lines = lines };
        }

        private string? Reference(Row row)
        {
            var text = row.Text("Reference");
            if (text == null) Doubt($"Line {row.Number}: Reference was not read");
            return text;
        }

        private DateTime? LineDate(Row row)
        {
            var text = row.Text("RefDate"); var date = ParseDate(text);
            if (text != null && date == null) Doubt($"Line {row.Number}: RefDate is not a date: {EntityText.Cut(text, 40)}");
            return date;
        }

        private void CheckTotal(string name, string what, decimal sum)
        {
            var text = Field(name); if (text == null) return;
            var total = ParseSigned(text); string Show(decimal d) => d.ToString("#,##0.00", CultureInfo.InvariantCulture);
            if (total == null) Doubt($"{name} was not read: {EntityText.Cut(text, 40)}");
            else if (total != sum) Doubt($"the lines add up to {what} {Show(sum)}, but the form's total is {Show(total.Value)}");
        }

        private void Doubt(string problem) { lowest = 0m; Problems.Add(problem); }

        private string? Field(string name, bool needed = false)
        {
            var e = labels.TryGetValue(name, out var x) ? x : null;
            var value = Value(e);
            if (value != null) lowest = Math.Min(lowest, Confidence(e) ?? 0m);
            else if (needed) Doubt($"{name} was not read");
            return value;
        }

        /// <summary>A TIN has 9 digits, or 12 or 14 with the branch code. Another length means a digit was missed or added.</summary>
        private string? Tin(string name, bool needed = false)
        {
            var text = Field(name, needed); if (text == null) return null;
            var digits = Regex.Replace(text, @"[\s-]", "");
            if (!Regex.IsMatch(digits, @"^(\d{9}|\d{12}|\d{14})$")) Problems.Add($"{name} is not a full TIN: {EntityText.Cut(text, 40)}");
            return digits;
        }

        private DateTime? ReadDate(string name)
        {
            var text = Field(name, true);
            var date = ParseDate(text);
            if (text != null && date == null) Doubt($"{name} is not a date: {EntityText.Cut(text, 40)}");
            return date;
        }

        private Signatory Signatory(string who)
        {
            var mark = Field(who + "Signature")?.ToLowerInvariant();
            return new Signatory { Signed = mark != null && mark != "false" && mark != "unsigned" && mark != "unselected", Name = Field(who + "SignatoryName"), Title = Field(who + "SignatoryTitle"), Tin = Tin(who + "SignatoryTin") };
        }

        private sealed class Row
        {
            public int Number; public Dictionary<string, XElement> Cells = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
            public string? Text(string column) => Cells.TryGetValue(column, out var e) ? Value(e) : null;
        }

        private List<Row> Rows(string table, params string[] columns)
        {
            var rows = new List<Row>();
            if (!tables.TryGetValue(table, out var t)) return rows;
            foreach (var entry in Children(Child(t, "entries")))
            {
                var row = new Row { Number = rows.Count + 1 };
                foreach (var cell in Children(entry)) row.Cells[Name(cell)] = cell;
                if (columns.All(c => row.Text(c) == null)) continue;
                // Older models give no confidence for cells. The amount checks cover those.
                foreach (var c in columns) if (row.Text(c) != null && Confidence(row.Cells[c]) is decimal d) lowest = Math.Min(lowest, d);
                rows.Add(row);
            }
            return rows;
        }

        private decimal? Amount(Row row, string column, bool needed = false, bool signed = false)
        {
            var text = row.Text(column);
            var amount = signed ? ParseSigned(text) : ParseAmount(text);
            if (amount == null && (text != null || needed)) Doubt($"Line {row.Number}: {column} was not read{(text == null ? "" : ": " + EntityText.Cut(text, 40))}");
            return amount;
        }

        /// <summary>Support forms can list a credit memo, as -100.00 or (100.00).</summary>
        public static decimal? ParseSigned(string? text)
        {
            var s = Regex.Match(text ?? "", @"^\s*(?:-(?<n>.*\d.*)|\((?<n>.*)\))\s*$");
            return s.Success ? -ParseAmount(s.Groups["n"].Value) : ParseAmount(text);
        }

        /// <summary>Accepts 1,234.50 with stray spaces or a peso sign. A dash means nothing was entered.</summary>
        public static decimal? ParseAmount(string? text)
        {
            var s = Regex.Replace(text ?? "", @"\s|₱|PHP|,", "", RegexOptions.IgnoreCase);
            if (s == "-") return 0m;
            return Regex.IsMatch(s, @"^\d{1,13}(\.\d{1,2})?$") ? decimal.Parse(s, CultureInfo.InvariantCulture) : (decimal?)null;
        }

        /// <summary>Accepts yyyy-MM-dd, and the month, day, year order of the form with or without separators.</summary>
        public static DateTime? ParseDate(string? text)
        {
            var s = (text ?? "").Trim();
            var iso = Regex.Match(s, @"^(\d{4}-\d{2}-\d{2})(T.*)?$");
            if (iso.Success) return Json.Date(iso.Groups[1].Value);
            if (DateTime.TryParseExact(Regex.Replace(s, @"\s", ""), new[] { "M/d/yyyy", "M-d-yyyy", "M.d.yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
            return DateTime.TryParseExact(Regex.Replace(s, @"[^0-9]", ""), "MMddyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null;
        }

        private static string? Compact(string? s) => s == null ? null : Regex.Replace(s, @"\s", "") is var c && c.Length > 0 ? c : null;
        // The JSON reader keeps names that are not valid in XML in an "item" attribute.
        private static string Name(XElement e) => (string?)e.Attribute("item") ?? e.Name.LocalName;
        private static IEnumerable<XElement> Children(XElement? e) => e?.Elements() ?? Enumerable.Empty<XElement>();
        private static XElement? Child(XElement? e, string name) => Children(e).FirstOrDefault(x => Name(x) == name);
        private static string? Value(XElement? e)
        {
            var v = Child(e, "value");
            return v == null || (string?)v.Attribute("type") == "null" || string.IsNullOrWhiteSpace(v.Value) ? null : v.Value.Trim();
        }
        private static decimal? Confidence(XElement? e) => decimal.TryParse(Child(e, "confidence")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (decimal?)null;
    }
}
