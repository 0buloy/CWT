using EasyWT.Rules;
namespace EasyWT.Rules.Tests;

public class QuarterRulesTests
{
    [Theory]
    [InlineData("2027-01-01", 2026, 4, 2026)]
    [InlineData("2027-02-28", 2026, 4, 2026)]
    [InlineData("2028-02-29", 2027, 4, 2027)]
    [InlineData("2026-03-01", 2026, 1, 2026)]
    [InlineData("2026-03-01", 2025, 4, 2025)]
    [InlineData("2026-04-15", 2026, 1, 2026)]
    [InlineData("2026-04-15", 2025, 4, 2025)]
    [InlineData("2026-04-16", 2025, 1, 2026)]
    [InlineData("2026-05-31", 2026, 1, 2026)]
    [InlineData("2026-06-01", 2026, 2, 2026)]
    [InlineData("2026-08-31", 2026, 2, 2026)]
    [InlineData("2026-09-01", 2026, 3, 2026)]
    [InlineData("2026-11-30", 2026, 3, 2026)]
    [InlineData("2026-12-01", 2026, 4, 2026)]
    [InlineData("2026-12-31", 2026, 4, 2026)]
    public void Assigns_quarter(string scan, int periodYear, int quarter, int year) =>
        Assert.Equal(new TaxQuarter(year, quarter), QuarterRules.Assign(DateTime.Parse(scan), new(periodYear, 1, 1)));

    [Fact] public void Default_rules_cover_every_day_once() => QuarterRules.EnsureComplete(QuarterRules.Default);
    [Fact] public void Gap_is_reported() => Assert.Contains("February 29", Assert.Throws<RuleException>(() =>
        QuarterRules.EnsureComplete([new(101, 228, PeriodMatch.Any, 4, -1), .. QuarterRules.Default.Skip(1)])).Message);
    [Fact] public void Overlap_is_reported() => Assert.Throws<RuleException>(() =>
        QuarterRules.EnsureComplete([.. QuarterRules.Default, new(1231, 1231, PeriodMatch.Any, 1, 1)]));

    [Fact] public void Philippine_day_is_used_for_late_utc_scans() =>
        Assert.Equal(new DateTime(2027, 1, 1), ManilaDate.FromUtc(new(2026, 12, 31, 16, 0, 0, DateTimeKind.Utc)));
}

public class ValidatorTests
{
    static ValidationOutcome Run(Action<CertificateData>? change = null) => Validator.Validate(Sample.Cert(change), Sample.Ref());

    [Fact] public void Clean_certificate_is_valid() { var o = Run(); Assert.Empty(o.Failed); Assert.Equal(ValidationStatus.Valid, o.Status); Assert.False(o.LowConfidence); }

    public static TheoryData<string, ValidationStatus, Action<CertificateData>> Cases() => new()
    {
        { "Period", ValidationStatus.Invalid, c => { c.PeriodFrom = new(2025, 10, 1); c.PeriodTo = new(2025, 12, 31); } },
        { "Period", ValidationStatus.Invalid, c => c.PeriodFrom = null },
        { "Period", ValidationStatus.Invalid, c => c.PeriodTo = null },
        { "Period", ValidationStatus.Invalid, c => c.PeriodTo = new(2027, 1, 1) },
        { "Period", ValidationStatus.Invalid, c => { c.PeriodFrom = new(2026, 3, 31); c.PeriodTo = new(2026, 1, 1); } },
        { "PayeeTin", ValidationStatus.Provisional, c => c.PayeeTin = "000-111-222-00099" },
        { "PayeeTin", ValidationStatus.Provisional, c => c.PayeeTin = "OOO-111-222" },
        { "PayeeName", ValidationStatus.Provisional, c => c.PayeeName = "Other Inc" },
        { "PayeeAddress", ValidationStatus.Provisional, c => c.PayeeAddress = "2 Branch Road" },
        { "PayeeZip", ValidationStatus.Provisional, c => c.PayeeZip = "2000" },
        { "PayorTin", ValidationStatus.Provisional, c => c.PayorTin = null },
        { "PayorName", ValidationStatus.Provisional, c => c.PayorName = "Other Corp" },
        { "PayorAddress", ValidationStatus.Provisional, c => c.PayorAddress = " " },
        { "PayorZip", ValidationStatus.Provisional, c => c.PayorZip = null },
        { "PayorSignatory", ValidationStatus.Provisional, c => c.PayorSignatory.Signed = false },
        { "PayorSignatory", ValidationStatus.Provisional, c => c.PayorSignatory.Name = "" },
        { "PayorSignatory", ValidationStatus.Provisional, c => c.PayorSignatory.Tin = "" },
        { "PayeeSignatory", ValidationStatus.Provisional, c => c.PayeeSignatory.Title = "" },
        { "Lines", ValidationStatus.Invalid, c => c.Lines.Clear() },
        { "Atc", ValidationStatus.Invalid, c => c.Lines[0].AtcCode = "WC999" },
        { "Nature", ValidationStatus.Invalid, c => c.Lines[0].Nature = "Supplier of services" },
        { "Months", ValidationStatus.Invalid, c => { c.Lines[0].Month1 = c.Lines[0].Month2 = null; c.Lines[0].Total = c.Lines[0].TaxWithheld = 0; } },
        { "Months", ValidationStatus.Invalid, c => { c.Lines[0].Month3 = -1; c.Lines[0].Total -= 1; } },
        { "Total", ValidationStatus.Invalid, c => c.Lines[0].Total = 300.51m },
        { "Tax", ValidationStatus.Invalid, c => c.Lines[0].TaxWithheld = 3.03m },
    };
    [Theory, MemberData(nameof(Cases), DisableDiscoveryEnumeration = true)]
    public void Failing_check_sets_status(string field, ValidationStatus status, Action<CertificateData> change)
    { var o = Run(change); Assert.Contains(o.Failed, c => c.Field == field); Assert.Equal(status, o.Status); }

    [Theory, InlineData(3.00), InlineData(3.01), InlineData(3.02)]
    public void Tax_tolerance_includes_both_ends(double tax) => Assert.Equal(ValidationStatus.Valid, Run(c => c.Lines[0].TaxWithheld = (decimal)tax).Status);
    [Fact] public void Second_line_is_checked_too() => Assert.Contains(Run(c => c.Lines.Add(new() { Nature = "Supplier of services", AtcCode = "WC160", Month1 = 10, Total = 10, TaxWithheld = 0.10m })).Failed, f => f.Message.EndsWith("(line 2)"));
    [Fact] public void Branch_tin_uses_branch_address() => Assert.Equal(ValidationStatus.Valid, Run(c => { c.PayeeTin = "000-111-222-00007"; c.PayeeAddress = "2 Branch Road"; c.PayeeZip = "2000"; }).Status);
    [Fact] public void Low_confidence_is_flagged_without_changing_status() { var o = Run(c => c.Confidence = .79m); Assert.True(o.LowConfidence); Assert.Equal(ValidationStatus.Valid, o.Status); }
}

public class ControlNumberTests
{
    sealed class Counter : ISequence
    {
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> d = new();
        public int Start; public int Next(string key) => d.AddOrUpdate(key, Start + 1, (_, n) => n + 1);
    }
    [Fact] public void Format_restarts_each_month()
    {
        var s = new Counter();
        Assert.Equal("0523-00001", ControlNumbers.Issue(new(2023, 5, 5), s));
        Assert.Equal("0523-00002", ControlNumbers.Issue(new(2023, 5, 31), s));
        Assert.Equal("0623-00001", ControlNumbers.Issue(new(2023, 6, 1), s));
    }
    [Fact] public void Parallel_imports_get_unique_numbers()
    { var s = new Counter(); Assert.Equal(2000, Enumerable.Range(0, 2000).AsParallel().Select(_ => ControlNumbers.Issue(new(2026, 1, 1), s)).Distinct().Count()); }
    [Fact] public void Full_series_is_refused() => Assert.Throws<RuleException>(() => ControlNumbers.Issue(new(2026, 1, 1), new Counter { Start = 99999 }));

    [Fact] public void Duplicates_by_file_or_content()
    {
        FiledCertificate[] filed = [new() { ControlNumber = "0526-00001", FileHash = "AB", Data = Sample.Cert() }];
        Assert.Equal("0526-00001", Duplicates.Find("ab", new(), filed));
        Assert.Equal("0526-00001", Duplicates.Find("zz", Sample.Cert(c => c.PayorTin = "900100200"), filed));
        Assert.Null(Duplicates.Find("zz", Sample.Cert(c => c.Lines[0].Total += 1), filed));
        Assert.Null(Duplicates.Find("zz", Sample.Cert(c => c.PeriodTo = new(2026, 2, 28)), filed));
        filed[0].Data.PayorTin = null; filed[0].FileHash = "";
        Assert.Null(Duplicates.Find("", Sample.Cert(c => c.PayorTin = null), filed));
    }
}
