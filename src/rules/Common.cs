using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace EasyWT.Rules
{
    /// <summary>A business rule was broken. The message is safe to show to users.</summary>
    public sealed class RuleException : Exception
    {
        public RuleException(string message) : base(message) { }
    }

    public static class ManilaDate
    {
        /// <summary>Dataverse stores UTC. Scan dates decide the SAWT quarter, so use the Philippine calendar day.</summary>
        public static DateTime FromUtc(DateTime utc) => utc.AddHours(8).Date;
        /// <summary>The moment a Philippine day starts.</summary>
        public static DateTime StartUtc(DateTime day) => DateTime.SpecifyKind(day.Date.AddHours(-8), DateTimeKind.Utc);
    }

    /// <summary>Taxpayer number: 9 digits plus an optional branch code of up to 5 digits.</summary>
    public readonly struct Tin : IEquatable<Tin>
    {
        public string Base { get; }
        public int Branch { get; }
        private Tin(string b, int branch) { Base = b; Branch = branch; }

        public static bool TryParse(string? text, out Tin tin)
        {
            tin = default;
            if (text == null || text.Any(c => !(c >= '0' && c <= '9') && c != '-' && c != ' ')) return false;
            var d = new string(text.Where(c => c >= '0' && c <= '9').ToArray());
            if (d.Length < 9 || d.Length > 14) return false;
            tin = new Tin(d.Substring(0, 9), d.Length == 9 ? 0 : int.Parse(d.Substring(9), CultureInfo.InvariantCulture));
            return true;
        }

        public static Tin Parse(string? text) => TryParse(text, out var t) ? t : throw new RuleException("The TIN is not valid.");
        public bool Equals(Tin other) => Base == other.Base && Branch == other.Branch;
        public override bool Equals(object? obj) => obj is Tin t && Equals(t);
        public override int GetHashCode() => (Base ?? "").GetHashCode() * 31 + Branch;
        public override string ToString() => $"{Base}-{Branch:00000}";
    }

    public static class TextRules
    {
        /// <summary>Plain ASCII without punctuation: safe for the comma separated DAT file.</summary>
        public static string Clean(string? text)
        {
            var sb = new StringBuilder();
            foreach (var c in (text ?? "").Replace("&", " and ").Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (c == '\'' || c == '\u2019' || c == '.') continue;
                sb.Append(c < 128 && char.IsLetterOrDigit(c) ? c : ' ');
            }
            return string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        public static string CleanUpper(string? text) => Clean(text).ToUpperInvariant();
        public static bool Same(string? a, string? b) => CleanUpper(a) == CleanUpper(b);
    }
}
