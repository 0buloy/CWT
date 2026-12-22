using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace EasyWT.Rules
{
    public sealed class LegalEntity
    {
        public string Tin { get; set; } = "";
        public string RegisteredName { get; set; } = "";
        public string RdoCode { get; set; } = "";
    }

    public sealed class SawtSource
    {
        public string ControlNumber { get; set; } = "";
        public Stage Stage { get; set; }
        public TaxQuarter Quarter { get; set; }
        public string EntityTin { get; set; } = "";
        public string PayorTin { get; set; } = "";
        public string PayorName { get; set; } = "";
        public List<IncomeLine> Lines { get; set; } = new List<IncomeLine>();
    }

    /// <summary>What one certificate line adds to a SAWT line.</summary>
    public sealed class SawtPart
    {
        public string ControlNumber { get; set; } = "";
        public decimal TaxBase { get; set; }
        public decimal TaxWithheld { get; set; }
    }

    public sealed class SawtLine
    {
        public int Sequence { get; set; }
        public List<SawtPart> Parts { get; set; } = new List<SawtPart>();
        public string Text { get; set; } = "";
        public decimal TaxBase { get; set; }
        public decimal TaxWithheld { get; set; }
    }

    public sealed class SawtFile
    {
        public int Version { get; set; }
        /// <summary>Name for submission to BIR, without the version suffix.</summary>
        public string BirFileName { get; set; } = "";
        public string RegisterFileName => BirFileName.Replace(".DAT", $"_V{Version}.DAT");
        public string Content { get; set; } = "";
        public List<SawtLine> Lines { get; set; } = new List<SawtLine>();
        public decimal TotalBase { get; set; }
        public decimal TotalTax { get; set; }
    }

    public static class Sawt
    {
        public static SawtFile Build(LegalEntity entity, TaxQuarter quarter, IEnumerable<SawtSource> source, IReadOnlyCollection<AtcCode> atcCodes, int lastVersion)
        {
            var tin = Tin.Parse(entity.Tin);
            // FDS naming: Q1 to Q3 are quarterly returns (1702Q), Q4 is the annual return (1702).
            var form = quarter.Quarter == 4 ? "1702" : "1702Q";
            var period = $"{quarter.EndMonth:00}/{quarter.Year:0000}";

            var rows = source.Where(s => s.Stage == Stage.Completed && s.Quarter.Equals(quarter) && Tin.TryParse(s.EntityTin, out var t) && t.Base == tin.Base)
                .SelectMany(s => s.Lines.Select(l => (Cert: s, Line: l)))
                .OrderBy(x => x.Cert.ControlNumber, StringComparer.Ordinal)
                .Select(x =>
                {
                    var no = x.Cert.ControlNumber;
                    var atc = atcCodes.FirstOrDefault(a => TextRules.Same(a.Code, x.Line.AtcCode)) ?? throw new RuleException($"{no} has an ATC code that is not in the lookup table.");
                    if (!Tin.TryParse(x.Cert.PayorTin, out var payor)) throw new RuleException($"{no} has no usable payor TIN. Correct it before running the SAWT.");
                    if (payor.Branch > 9999) throw new RuleException($"{no} has a payor branch code above 9999, which does not fit the DAT file. Correct it before running the SAWT.");
                    return (Name: DatName(x.Cert.PayorName), Payor: payor, Atc: atc, Part: new SawtPart { ControlNumber = no, TaxBase = x.Line.Total, TaxWithheld = x.Line.TaxWithheld });
                }).ToList();
            if (rows.Count == 0) throw new RuleException($"There are no fully approved certificates for {quarter}.");

            var file = new SawtFile { Version = lastVersion + 1, BirFileName = $"{tin.Base}0000{quarter.EndMonth:00}{quarter.Year:0000}{form}.DAT" };
            // One line per payor and ATC. Two spellings of a payor name stay apart, as in the reference files.
            foreach (var g in rows.GroupBy(x => (x.Name, x.Payor, x.Atc)).OrderBy(g => g.Key.Name, StringComparer.Ordinal).ThenBy(g => g.Key.Payor.ToString(), StringComparer.Ordinal).ThenBy(g => g.Key.Atc.Code, StringComparer.Ordinal))
            {
                var parts = g.Select(x => x.Part).ToList();
                var line = new SawtLine { Sequence = file.Lines.Count + 1, Parts = parts, TaxBase = parts.Sum(p => p.TaxBase), TaxWithheld = parts.Sum(p => p.TaxWithheld) };
                line.Text = Row("DSAWT", "D" + form, line.Sequence.ToString("00000000", CultureInfo.InvariantCulture), g.Key.Payor.Base, g.Key.Payor.Branch.ToString("0000", CultureInfo.InvariantCulture), g.Key.Name, "", "", "",
                    period, TextRules.Clean(g.Key.Atc.Nature), g.Key.Atc.Code, Amount(g.Key.Atc.RatePercent), Amount(line.TaxBase), Amount(line.TaxWithheld));
                file.Lines.Add(line);
            }
            file.TotalBase = file.Lines.Sum(l => l.TaxBase);
            file.TotalTax = file.Lines.Sum(l => l.TaxWithheld);
            var header = Row("HSAWT", "H" + form, tin.Base, "0000", DatName(entity.RegisteredName), "", "", "", period, entity.RdoCode);
            var trailer = Row("CSAWT", "C" + form, tin.Base, "0000", period, Amount(file.TotalBase), Amount(file.TotalTax));
            file.Content = string.Join("\r\n", new[] { header }.Concat(file.Lines.Select(l => l.Text)).Concat(new[] { trailer })) + "\r\n";
            return file;
        }

        /// <summary>Every line has 15 fields. Header and trailer are filled up with blanks.</summary>
        private static string Row(params string[] fields) => string.Join(",", fields.Concat(Enumerable.Repeat("", 15 - fields.Length)));

        /// <summary>Upper case. Full stops and hyphens stay; other symbols are dropped without closing the gap, so "A &amp; B" becomes "A  B".</summary>
        private static string DatName(string name)
        {
            var spaced = string.Join(" ", name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Normalize(NormalizationForm.FormD).ToUpperInvariant();
            return new string(spaced.Where(c => c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == ' ' || c == '.' || c == '-').ToArray()).Trim();
        }

        private static string Amount(decimal d) => d.ToString("F2", CultureInfo.InvariantCulture);
    }
}
