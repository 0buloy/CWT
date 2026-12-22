using EasyWT.Rules;
namespace EasyWT.Rules.Tests;

/// <summary>Synthetic data only.</summary>
static class Sample
{
    public const string Goods = "Income payment made by top withholding agents to their local/resident supplier of goods";
    public static ReferenceData Ref() => new()
    {
        Branches = { new() { Tin = "000-111-222-00000", RegisteredName = "Sample Retail Stores (Philippines), Inc.", Address = "Unit 1, Sample Tower", Zip = "1000" },
                     new() { Tin = "000-111-222-00007", RegisteredName = "Sample Retail Stores (Philippines), Inc.", Address = "2 Branch Road", Zip = "2000" } },
        Payors = { new() { Tin = "900-100-200-00000", RegisteredName = "Alon & Tala Corp." } },
        AtcCodes = { new() { Code = "WC158", Nature = Goods, RatePercent = 1 }, new() { Code = "WC160", Nature = "Supplier of services", RatePercent = 2 } }
    };
    static Signatory Sig() => new() { Signed = true, Name = "A Sample", Title = "Manager", Tin = "900-000-001-000" };
    public static CertificateData Cert(Action<CertificateData>? change = null)
    {
        var c = new CertificateData
        {
            ScanDate = new(2026, 5, 5), PeriodFrom = new(2026, 1, 1), PeriodTo = new(2026, 3, 31),
            PayeeTin = "000-111-222-000", PayeeName = "SAMPLE RETAIL STORES PHILIPPINES INC", PayeeAddress = "Unit 1 Sample Tower", PayeeZip = "1000",
            PayorTin = "900-100-200-00000", PayorName = "Alon and Tala Corp", PayorAddress = "x", PayorZip = "1100",
            PayorSignatory = Sig(), PayeeSignatory = Sig(),
            Lines = { new() { Nature = Goods, AtcCode = "WC158", Month1 = 100m, Month2 = 200.50m, Month3 = null, Total = 300.50m, TaxWithheld = 3.01m } }
        };
        change?.Invoke(c);
        return c;
    }
}
