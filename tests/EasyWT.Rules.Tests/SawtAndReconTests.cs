using System.Globalization;
using EasyWT.Rules;
namespace EasyWT.Rules.Tests;

public class SawtTests
{
    static readonly LegalEntity Entity = new() { Tin = "000-111-222-00000", RegisteredName = "Sample Stores (Philippines), Inc.", RdoCode = "000" };
    static SawtSource Src(string no, string name, decimal total, decimal tax, int q = 1, Stage stage = Stage.Completed, string entity = "000111222", string tin = "900-100-200-00000", string atc = "WC158") => new()
    { ControlNumber = no, PayorName = name, PayorTin = tin, Quarter = new(2026, q), Stage = stage, EntityTin = entity,
      Lines = { new() { AtcCode = atc, Total = total, TaxWithheld = tax } } };
    static SawtFile Build(int q, int last, params SawtSource[] s) => Sawt.Build(Entity, new(2026, q), s, Sample.Ref().AtcCodes, last);

    [Fact] public void Quarterly_file_is_exact()
    {
        var before = CultureInfo.CurrentCulture; CultureInfo.CurrentCulture = new("de-DE");
        try
        {
            var f = Build(1, 0, Src("0526-00002", "Tala, Peña & Sons Corp.", 1234567.5m, 12345.68m), Src("0526-00001", "Alon Corp", 100m, 1m));
            Assert.Equal(
                "HSAWT,H1702Q,000111222,0000,SAMPLE STORES PHILIPPINES INC.,,,,03/2026,000,,,,,\r\n" +
                "DSAWT,D1702Q,00000001,900100200,0000,ALON CORP,,,,03/2026,Income payment made by top withholding agents to their local resident supplier of goods,WC158,1.00,100.00,1.00\r\n" +
                "DSAWT,D1702Q,00000002,900100200,0000,TALA PENA  SONS CORP.,,,,03/2026,Income payment made by top withholding agents to their local resident supplier of goods,WC158,1.00,1234567.50,12345.68\r\n" +
                "CSAWT,C1702Q,000111222,0000,03/2026,1234667.50,12346.68,,,,,,,,\r\n", f.Content);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
    [Fact] public void Names_and_versions()
    {
        var f = Build(3, 1, Src("1", "A", 1, 1, 3)); Assert.Equal("00011122200000920261702Q.DAT", f.BirFileName); Assert.Equal("00011122200000920261702Q_V2.DAT", f.RegisterFileName);
        var y = Build(4, 0, Src("1", "A", 1, 1, 4)); Assert.Equal("0001112220000122026" + "1702.DAT", y.BirFileName); Assert.StartsWith("HSAWT,H1702,", y.Content); Assert.Contains("\nCSAWT,C1702,", y.Content);
    }
    [Fact] public void Only_completed_in_this_quarter_and_company()
    { var f = Build(1, 0, Src("1", "A", 1, 1), Src("2", "B", 1, 1, 2), Src("3", "C", 1, 1, stage: Stage.Controller), Src("4", "D", 1, 1, entity: "999999999")); Assert.Equal("1", Assert.Single(Assert.Single(f.Lines).Parts).ControlNumber); }
    static string[][] Fields(SawtFile f) => f.Content.Split("\r\n")[..^1].Select(l => l.Split(',')).ToArray();

    [Fact] public void Same_payor_and_atc_are_added_into_one_line()
    {
        var f = Build(1, 0, Src("2", "Alon Corp.", 200.55m, 2.01m), Src("1", "ALON  CORP.", 100.25m, 1m), Src("3", "Alon Corp.", 50m, 1m, atc: "WC160"));
        Assert.Equal(["WC158 300.80 3.01", "WC160 50.00 1.00"], Fields(f)[1..^1].Select(r => $"{r[11]} {r[13]} {r[14]}"));
        Assert.Equal([("1", 100.25m, 1m), ("2", 200.55m, 2.01m)], f.Lines[0].Parts.Select(p => (p.ControlNumber, p.TaxBase, p.TaxWithheld)));
    }
    [Fact] public void Other_branch_or_spelling_is_a_separate_line()
    {
        var f = Build(1, 0, Src("1", "Alon Corp", 1, 1), Src("2", "Alon Corp", 1, 1, tin: "900-100-200-00012"), Src("3", "Alon Corporation", 1, 1));
        Assert.Equal(["0000 ALON CORP", "0012 ALON CORP", "0000 ALON CORPORATION"], Fields(f)[1..^1].Select(r => $"{r[4]} {r[5]}"));
    }
    [Fact] public void Branch_that_does_not_fit_is_refused() => Assert.Contains("7 has a payor branch", Assert.Throws<RuleException>(() => Build(1, 0, Src("7", "A", 1, 1, tin: "900-100-200-10000"))).Message);
    [Theory, InlineData("Alon-Tala, Inc.", "ALON-TALA INC."), InlineData("A.B.C. (Phils) Corp", "A.B.C. PHILS CORP"), InlineData("  Alon &  Tala\r\n", "ALON  TALA"), InlineData("Niño's 7/11 \"Shop\"", "NINOS 711 SHOP")]
    public void Payor_names_are_cleaned(string name, string expected) => Assert.Equal(expected, Fields(Build(1, 0, Src("1", name, 1, 1)))[1][5]);
    [Theory, InlineData(1), InlineData(4)] public void Every_line_has_15_fields_and_the_trailer_adds_up(int q)
    {
        var r = Fields(Build(q, 0, Src("1", "A", 10.10m, 0.10m, q), Src("2", "B", -0.31m, 0m, q), Src("3", "C", 5m, 0.05m, q)));
        Assert.All(r, x => Assert.Equal(15, x.Length)); Assert.Equal(["00000001", "00000002", "00000003"], r[1..^1].Select(x => x[2])); Assert.Equal("-0.31", r[2][13]);
        Assert.Equal(["14.79", "0.15"], r[^1][5..7]);
    }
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
