using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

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

    public sealed class SawtLine
    {
        public int Sequence { get; set; }
        public string ControlNumber { get; set; } = "";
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
                .SelectMany(s => s.Lines.Select(l => (Cert: s, Line: l, Name: TextRules.CleanUpper(s.PayorName))))
                .OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Cert.ControlNumber, StringComparer.Ordinal)
                .ToList();
            if (rows.Count == 0) throw new RuleException($"There are no fully approved certificates for {quarter}.");

            var file = new SawtFile { Version = lastVersion + 1, BirFileName = $"{tin.Base}0000{quarter.EndMonth:00}{quarter.Year:0000}{form}.DAT" };
            foreach (var x in rows)
            {
                var atc = atcCodes.FirstOrDefault(a => TextRules.Same(a.Code, x.Line.AtcCode)) ?? throw new RuleException($"{x.Cert.ControlNumber} has an ATC code that is not in the lookup table.");
                if (!Tin.TryParse(x.Cert.PayorTin, out var payorTin)) throw new RuleException($"{x.Cert.ControlNumber} has no usable payor TIN. Correct it before running the SAWT.");
                var seq = file.Lines.Count + 1;
                file.Lines.Add(new SawtLine
                {
                    Sequence = seq, ControlNumber = x.Cert.ControlNumber, TaxBase = x.Line.Total, TaxWithheld = x.Line.TaxWithheld,
                    Text = string.Join(",", "DSAWT", "D" + form, seq.ToString(CultureInfo.InvariantCulture), payorTin.Base, "0000", x.Name, "", "", "",
                        period, TextRules.Clean(atc.Nature), atc.Code, Amount(atc.RatePercent), Amount(x.Line.Total), Amount(x.Line.TaxWithheld))
                });
            }
            file.TotalBase = file.Lines.Sum(l => l.TaxBase);
            file.TotalTax = file.Lines.Sum(l => l.TaxWithheld);
            var header = string.Join(",", "HSAWT", "H" + form, tin.Base, "0000", TextRules.CleanUpper(entity.RegisteredName), "", "", "", period, entity.RdoCode);
            var trailer = string.Join(",", "CSAWT", "C" + form, tin.Base, "0000", period, Amount(file.TotalBase), Amount(file.TotalTax));
            file.Content = string.Join("\r\n", new[] { header }.Concat(file.Lines.Select(l => l.Text)).Concat(new[] { trailer })) + "\r\n";
            return file;
        }

        private static string Amount(decimal d) => d.ToString("F2", CultureInfo.InvariantCulture);
    }
}
