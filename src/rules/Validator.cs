using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyWT.Rules
{
    public enum ValidationStatus { Valid, Provisional, Invalid }

    public sealed class Check
    {
        public string Field { get; }
        public bool Passed { get; }
        /// <summary>Result the certificate gets if this check fails.</summary>
        public ValidationStatus IfFailed { get; }
        public string Message { get; }
        public Check(string field, bool passed, ValidationStatus ifFailed, string message)
        { Field = field; Passed = passed; IfFailed = ifFailed; Message = message; }
    }

    public sealed class ValidationOutcome
    {
        public IReadOnlyList<Check> Checks { get; }
        public bool LowConfidence { get; }
        public TaxQuarter? Quarter { get; }
        public ValidationStatus Status { get; }
        public IEnumerable<Check> Failed => Checks.Where(c => !c.Passed);
        public ValidationOutcome(IReadOnlyList<Check> checks, bool lowConfidence, TaxQuarter? quarter)
        {
            Checks = checks; LowConfidence = lowConfidence; Quarter = quarter;
            Status = checks.Where(c => !c.Passed).Select(c => c.IfFailed).DefaultIfEmpty(ValidationStatus.Valid).Max();
        }
    }

    /// <summary>FDS Additional Reference P4 and P5.</summary>
    public static class Validator
    {
        public static ValidationOutcome Validate(CertificateData c, ReferenceData r)
        {
            var checks = new List<Check>();
            void Invalid(string f, bool ok, string m) => checks.Add(new Check(f, ok, ValidationStatus.Invalid, m));
            void Provisional(string f, bool ok, string m) => checks.Add(new Check(f, ok, ValidationStatus.Provisional, m));

            TaxQuarter? quarter = c.PeriodFrom is DateTime from ? QuarterRules.Assign(c.ScanDate, from, r.DateRules) : (TaxQuarter?)null;
            Invalid("Period", quarter is TaxQuarter q && c.PeriodTo is DateTime to && c.PeriodFrom <= to && c.PeriodFrom!.Value.Year == q.Year && to.Year == q.Year,
                "Period must be within the taxable year");

            var branch = Tin.TryParse(c.PayeeTin, out var payee) ? r.Branches.FirstOrDefault(b => Tin.TryParse(b.Tin, out var t) && t.Equals(payee)) : null;
            Provisional("PayeeTin", branch != null, "Payee TIN must match the head office or a branch");
            Provisional("PayeeName", branch != null && TextRules.Same(c.PayeeName, branch.RegisteredName), "Payee name must match the registered name");
            Provisional("PayeeAddress", branch != null && TextRules.Same(c.PayeeAddress, branch.Address), "Payee address must match the TIN");
            Provisional("PayeeZip", branch != null && TextRules.Same(c.PayeeZip, branch.Zip), "Payee ZIP code must match the TIN");

            var payor = Tin.TryParse(c.PayorTin, out var payorTin) ? r.Payors.FirstOrDefault(p => Tin.TryParse(p.Tin, out var t) && t.Equals(payorTin)) : null;
            Provisional("PayorTin", payor != null, "Payor TIN must match a payor record");
            Provisional("PayorName", payor != null && TextRules.Same(c.PayorName, payor.RegisteredName), "Payor name must match the registered name");
            Provisional("PayorAddress", !string.IsNullOrWhiteSpace(c.PayorAddress), "Payor address must be filled in");
            Provisional("PayorZip", !string.IsNullOrWhiteSpace(c.PayorZip), "Payor ZIP code must be filled in");

            Invalid("Lines", c.Lines.Count > 0, "At least one income payment is required");
            for (var i = 0; i < c.Lines.Count; i++)
            {
                var l = c.Lines[i];
                var n = c.Lines.Count == 1 ? "" : $" (line {i + 1})";
                var atc = r.AtcCodes.FirstOrDefault(a => TextRules.Same(a.Code, l.AtcCode));
                Invalid("Atc", atc != null, "ATC code must be in the lookup table" + n);
                Invalid("Nature", atc != null && TextRules.Same(l.Nature, atc.Nature), "Income payment must match the ATC code" + n);
                var months = new[] { l.Month1, l.Month2, l.Month3 };
                Invalid("Months", months.Any(m => m > 0) && !months.Any(m => m < 0), "At least one month must have an amount" + n);
                Invalid("Total", months.Sum(m => m ?? 0m) == l.Total, "Total must equal the sum of the 3 months" + n);
                Invalid("Tax", atc != null && Math.Abs(ExpectedTax(l.Total, atc.RatePercent) - l.TaxWithheld) <= r.TaxTolerance,
                    "Tax withheld must equal the total x ATC rate" + n);
            }

            Provisional("PayorSignatory", c.PayorSignatory.Complete, "Payor signature, name, title and TIN must be filled in");
            Provisional("PayeeSignatory", c.PayeeSignatory.Complete, "Payee signature, name, title and TIN must be filled in");
            return new ValidationOutcome(checks, c.Confidence < r.MinimumConfidence, quarter);
        }

        public static decimal ExpectedTax(decimal total, decimal ratePercent) =>
            Math.Round(total * ratePercent / 100m, 2, MidpointRounding.AwayFromZero);
    }
}
