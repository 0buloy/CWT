using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyWT.Rules
{
    /// <summary>One income payment row in Part III of BIR Form 2307.</summary>
    public sealed class IncomeLine
    {
        public string? Nature { get; set; }
        public string? AtcCode { get; set; }
        public decimal? Month1 { get; set; }
        public decimal? Month2 { get; set; }
        public decimal? Month3 { get; set; }
        public decimal Total { get; set; }
        public decimal TaxWithheld { get; set; }
    }

    public sealed class Signatory
    {
        public bool Signed { get; set; }
        public string? Name { get; set; }
        public string? Title { get; set; }
        public string? Tin { get; set; }
        public bool Complete => Signed && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(Tin);
    }

    /// <summary>What was read from the document.</summary>
    public sealed class CertificateData
    {
        public DateTime ScanDate { get; set; }
        public DateTime? PeriodFrom { get; set; }
        public DateTime? PeriodTo { get; set; }
        public string? PayeeTin { get; set; }
        public string? PayeeName { get; set; }
        public string? PayeeAddress { get; set; }
        public string? PayeeZip { get; set; }
        public string? PayorTin { get; set; }
        public string? PayorName { get; set; }
        public string? PayorAddress { get; set; }
        public string? PayorZip { get; set; }
        public Signatory PayorSignatory { get; set; } = new Signatory();
        public Signatory PayeeSignatory { get; set; } = new Signatory();
        public List<IncomeLine> Lines { get; set; } = new List<IncomeLine>();
        /// <summary>Lowest field confidence from AI Builder, 0 to 1.</summary>
        public decimal Confidence { get; set; } = 1m;
        public decimal TotalBase => Lines.Sum(l => l.Total);
        public decimal TotalTax => Lines.Sum(l => l.TaxWithheld);
    }

    public sealed class Branch
    {
        public string Tin { get; set; } = "";
        public string RegisteredName { get; set; } = "";
        public string Address { get; set; } = "";
        public string Zip { get; set; } = "";
    }

    public sealed class Payor
    {
        public string Tin { get; set; } = "";
        public string RegisteredName { get; set; } = "";
    }

    public sealed class AtcCode
    {
        public string Code { get; set; } = "";
        public string Nature { get; set; } = "";
        public decimal RatePercent { get; set; }
    }

    public sealed class ReferenceData
    {
        public List<Branch> Branches { get; set; } = new List<Branch>();
        public List<Payor> Payors { get; set; } = new List<Payor>();
        public List<AtcCode> AtcCodes { get; set; } = new List<AtcCode>();
        public IReadOnlyList<DateRule> DateRules { get; set; } = QuarterRules.Default;
        /// <summary>Open item 1: to be confirmed by the Tax team.</summary>
        public decimal TaxTolerance { get; set; } = 0.01m;
        public decimal MinimumConfidence { get; set; } = 0.80m;
    }
}
