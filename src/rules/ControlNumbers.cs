using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyWT.Rules
{
    /// <summary>Must be atomic: two imports at once may never get the same value.</summary>
    public interface ISequence { int Next(string key); }

    public static class ControlNumbers
    {
        /// <summary>The series a scan date belongs to, as MMYY.</summary>
        public static string Month(DateTime scanDate) => $"{scanDate.Month:00}{scanDate.Year % 100:00}";

        public static string Issue(DateTime scanDate, ISequence sequence)
        {
            var key = Month(scanDate);
            var n = sequence.Next(key);
            if (n < 1 || n > 99999) throw new RuleException("The control number series for this month is full.");
            return $"{key}-{n:00000}";
        }
    }

    public sealed class FiledCertificate
    {
        public string ControlNumber { get; set; } = "";
        public string FileHash { get; set; } = "";
        public CertificateData Data { get; set; } = new CertificateData();
    }

    public static class Duplicates
    {
        /// <summary>Returns the control number of the original, or null.</summary>
        public static string? Find(string fileHash, CertificateData c, IEnumerable<FiledCertificate> existing)
        {
            var key = Key(c);
            return existing.FirstOrDefault(e =>
                (fileHash.Length > 0 && string.Equals(e.FileHash, fileHash, StringComparison.OrdinalIgnoreCase)) ||
                (key != null && key == Key(e.Data)))?.ControlNumber;
        }

        /// <summary>Payor TIN, period and every ATC with its amount. Null when too little was read to compare.</summary>
        public static string? Key(CertificateData c)
        {
            if (!Tin.TryParse(c.PayorTin, out var tin) || c.PeriodFrom == null || c.PeriodTo == null || c.Lines.Count == 0) return null;
            var lines = c.Lines.Select(l => FormattableString.Invariant($"{TextRules.CleanUpper(l.AtcCode)}:{l.Total:F2}")).OrderBy(x => x, StringComparer.Ordinal);
            return FormattableString.Invariant($"{tin}|{c.PeriodFrom:yyyyMMdd}|{c.PeriodTo:yyyyMMdd}|") + string.Join("|", lines);
        }
    }
}
