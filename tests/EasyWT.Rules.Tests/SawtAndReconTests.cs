using System.Globalization;
using EasyWT.Rules;
namespace EasyWT.Rules.Tests;

public class SawtTests
{
    static readonly LegalEntity Entity = new() { Tin = "000-111-222-00000", RegisteredName = "Sample Stores (Philippines), Inc.", RdoCode = "000" };
    static SawtSource Src(string no, string name, decimal total, decimal tax, int q = 1, Stage stage = Stage.Completed, string entity = "000111222") => new()
    { ControlNumber = no, PayorName = name, PayorTin = "900-100-200-00000", Quarter = new(2026, q), Stage = stage, EntityTin = entity,
      Lines = { new() { AtcCode = "WC158", Total = total, TaxWithheld = tax } } };
    static SawtFile Build(int q, int last, params SawtSource[] s) => Sawt.Build(Entity, new(2026, q), s, Sample.Ref().AtcCodes, last);

    [Fact] public void Quarterly_file_is_exact()
    {
        var before = CultureInfo.CurrentCulture; CultureInfo.CurrentCulture = new("de-DE");
        try
        {
            var f = Build(1, 0, Src("0526-00002", "Tala, Peña & Sons Corp.", 1234567.5m, 12345.68m), Src("0526-00001", "Alon Corp", 100m, 1m));
            Assert.Equal(
                "HSAWT,H1702Q,000111222,0000,SAMPLE STORES PHILIPPINES INC,,,,03/2026,000\r\n" +
                "DSAWT,D1702Q,1,900100200,0000,ALON CORP,,,,03/2026,Income payment made by top withholding agents to their local resident supplier of goods,WC158,1.00,100.00,1.00\r\n" +
                "DSAWT,D1702Q,2,900100200,0000,TALA PENA AND SONS CORP,,,,03/2026,Income payment made by top withholding agents to their local resident supplier of goods,WC158,1.00,1234567.50,12345.68\r\n" +
                "CSAWT,C1702Q,000111222,0000,03/2026,1234667.50,12346.68\r\n", f.Content);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
    [Fact] public void Names_and_versions()
    {
        var f = Build(3, 1, Src("1", "A", 1, 1, 3)); Assert.Equal("00011122200000920261702Q.DAT", f.BirFileName); Assert.Equal("00011122200000920261702Q_V2.DAT", f.RegisterFileName);
        var y = Build(4, 0, Src("1", "A", 1, 1, 4)); Assert.Equal("0001112220000122026" + "1702.DAT", y.BirFileName); Assert.StartsWith("HSAWT,H1702,", y.Content); Assert.Contains("\nCSAWT,C1702,", y.Content);
    }
    [Fact] public void Only_completed_in_this_quarter_and_company()
    { var f = Build(1, 0, Src("1", "A", 1, 1), Src("2", "B", 1, 1, 2), Src("3", "C", 1, 1, stage: Stage.Controller), Src("4", "D", 1, 1, entity: "999999999")); Assert.Equal("1", Assert.Single(f.Lines).ControlNumber); }
    [Fact] public void Empty_run_is_refused() => Assert.Throws<RuleException>(() => Build(1, 0, Src("1", "A", 1, 1, 2)));
}

public class ReconTests
{
    static ReconRow Run(OracleLine[] o, params SupportLine[] s) => Assert.Single(Reconciliation.Run(o, s));
    static OracleLine O(string? r, decimal a) => new() { Reference = r, NetCwt = a, TradingPartner = "P" };
    static SupportLine S(string r, decimal a, ValidationStatus v = ValidationStatus.Valid) => new() { Reference = r, Cwt = a, ControlNumber = "1", Validation = v };

    [Fact] public void Matches_ignoring_case_and_spaces() { var r = Run([O(" s100 1", 5)], S("S1001", 5)); Assert.Equal(ReconResult.Matched, r.Result); Assert.False(r.NotifyArAp); }
    [Fact] public void Adds_split_lines() => Assert.Equal(ReconResult.Matched, Run([O("A", 5), O("A", 7)], S("A", 10), S("A", 2)).Result);
    [Fact] public void Difference() { var r = Run([O("A", 5)], S("A", 4)); Assert.Equal(ReconResult.AmountDifference, r.Result); Assert.Equal(1, r.Difference); }
    [Fact] public void Pending_notifies() { var r = Run([O("A", 5)]); Assert.Equal(ReconResult.Pending2307, r.Result); Assert.True(r.NotifyArAp); }
    [Fact] public void Matched_provisional_notifies() => Assert.True(Run([O("A", 5)], S("A", 5, ValidationStatus.Provisional)).NotifyArAp);
    [Fact] public void Reversed_invoice_is_not_chased() { var r = Run([O("A", 5), O("A", -5)]); Assert.Equal(ReconResult.Reversed, r.Result); Assert.False(r.NotifyArAp); }
    [Fact] public void Blank_references_stay_separate() { var l = Reconciliation.Run([O("", 5), O(null, 6)], []); Assert.Equal(2, l.Count); Assert.All(l, r => Assert.Equal(ReconResult.MissingReference, r.Result)); }
    [Fact] public void Support_only() => Assert.Equal(ReconResult.NotInOracle, Run([], S("A", 5)).Result);
}
