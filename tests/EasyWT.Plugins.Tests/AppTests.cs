using System.IO.Compression;
using System.Text;
using System.Text.Json;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;
namespace EasyWT.Plugins.Tests;

public class AppTests
{
    readonly FakeDataverse db = new();
    static readonly string[] Heads = ["Transaction Number", "GL Date", "Trading Partner", "NET CWT Amount"];
    Guid User(string name, params Role[] roles)
    {
        var u = db.Create(new("systemuser") { ["internalemailaddress"] = name + "@example.com", ["isdisabled"] = false });
        foreach (var r in roles) { var id = Caller.RoleIds.Single(x => x.Value == r).Key; if (!db.Rows("role").Any(x => x.Id == id)) db.Create(new("role", id)); db.Create(new("systemuserroles") { ["systemuserid"] = u, ["roleid"] = id }); }
        return u;
    }
    Guid Service() { var u = User("svc"); db.Create(new("role", Caller.ServiceRoleId)); db.Create(new("systemuserroles") { ["systemuserid"] = u, ["roleid"] = Caller.ServiceRoleId }); return u; }
    void Notify(Guid u, bool on = true) => db.Create(new("ewt_userprofile") { ["ewt_userid"] = new EntityReference("systemuser", u), ["ewt_receivenotification"] = on });
    static OptionSetValue C(Enum v) => new(256030000 + Convert.ToInt32(v));
    Guid Cert(string no, DateTime scan, Stage stage, ValidationStatus v = ValidationStatus.Valid, bool rejected = false, string payor = "Alon")
    {
        var id = db.Create(new("ewt_certificate") { ["ewt_name"] = no, ["ewt_scandate"] = scan, ["ewt_stage"] = C(stage), ["ewt_validation"] = C(v), ["ewt_rejected"] = rejected, ["ewt_payorname"] = payor, ["ewt_payortin"] = "900", ["ewt_sawtyear"] = 2026, ["ewt_sawtquarter"] = 1, ["ewt_totalbase"] = 1000m, ["ewt_totaltax"] = 10m, ["ewt_lastactivityon"] = scan });
        db.Create(new("ewt_incomeline") { ["ewt_certificateid"] = new EntityReference("ewt_certificate", id), ["ewt_lineno"] = 1, ["ewt_atc"] = "WC158", ["ewt_total"] = 1000m, ["ewt_taxwithheld"] = 10m, ["ewt_nature"] = "Goods" });
        return id;
    }
    void History(Guid cert, int step, ActionType a, Stage from, DateTime utc) => db.Create(new("ewt_approvalhistory") { ["ewt_certificateid"] = new EntityReference("ewt_certificate", cert), ["ewt_step"] = step, ["ewt_action"] = C(a), ["ewt_fromstage"] = C(from), ["ewt_on"] = utc });
    static string Xlsx(IReadOnlyList<string> heads, params object?[][] rows) => Convert.ToBase64String(Workbook.Write("S", heads, rows));
    ParameterCollection Import(Guid who, string content) => db.Call<ImportOracleReport>(who, ("FileName", "oracle.xlsx"), ("Content", content), ("Year", 2026), ("Quarter", 1));
    string ImportFails(Guid who, string content) => db.Fails<ImportOracleReport>(who, ("FileName", "oracle.xlsx"), ("Content", content), ("Year", 2026), ("Quarter", 1));
    List<string?[]> Export(Guid who, string report, string options, out string name)
    { var r = db.Call<ExportReport>(who, ("Report", report), ("OptionsJson", options)); name = (string)r["FileName"]; var s = Workbook.Read(Convert.FromBase64String((string)r["Content"])).Single(); Assert.Equal(s.Count - 1, r["RowCount"]); return s; }

    [Fact] public void Access_lists_roles()
    {
        Assert.Equal("TaxUser,Approver2", db.Call<GetMyAccess>(User("x", Role.Approver2, Role.TaxUser))["Roles"]);
        var nobody = User("n"); Assert.Equal("", db.Call<GetMyAccess>(nobody)["Roles"]);
        Assert.Contains("EasyWT role", db.Fails<GetDashboard>(nobody, ("Year", 2026))); Assert.Contains("EasyWT role", db.Fails<ExportReport>(nobody));
        foreach (var u in new[] { nobody, User("a", Role.Approver1), User("ad", Role.Admin) }) Assert.Contains("do not have the role", ImportFails(u, "x"));
        Assert.Contains("service account", db.Fails<GetDailySummary>(User("t", Role.TaxUser)));
    }

    [Fact] public void Dashboard_counts()
    {
        Cert("1", new(2026, 1, 1), Stage.Completed); Cert("2", new(2026, 12, 31), Stage.TaxApprover, ValidationStatus.Provisional); Cert("3", new(2026, 12, 5), Stage.WithArAp, ValidationStatus.Provisional, true);
        Cert("4", new(2025, 12, 31), Stage.TaxApprover); Cert("5", new(2026, 2, 1), Stage.Extracting); Cert("6", new(2027, 1, 1), Stage.Completed); Cert("7", new(2026, 2, 1), Stage.NeedsReview, ValidationStatus.Invalid);
        var j = JsonDocument.Parse((string)db.Call<GetDashboard>(User("s", Role.SuperAdmin), ("Year", 2026))["Json"]).RootElement; int N(string k) => j.GetProperty(k).GetInt32();
        Assert.Equal((5, 1, 2, 1, 1, 1), (N("loaded"), N("valid"), N("provisional"), N("invalid"), N("rejected"), N("completed")));
        Assert.Equal(2, j.GetProperty("months")[11].GetProperty("provisional").GetInt32()); Assert.Equal(12, j.GetProperty("months").GetArrayLength());
        var w = j.GetProperty("waiting")[0]; Assert.Equal(("TaxApprover", 2, "2025-12-31"), (w.GetProperty("stage").GetString(), w.GetProperty("count").GetInt32(), w.GetProperty("oldest").GetString())); // waiting items count whatever their year
        Assert.Contains("valid year", db.Fails<GetDashboard>(User("s2", Role.Admin), ("Year", 1)));
    }

    [Fact] public void Oracle_report_is_imported_and_reconciled()
    {
        var tax = User("tax", Role.TaxUser); var c = Cert("0126-00001", new(2026, 1, 5), Stage.TaxApprover);
        var f = db.Create(new("ewt_supportform") { ["ewt_certificateid"] = new EntityReference("ewt_certificate", c) });
        db.Create(new("ewt_supportline") { ["ewt_supportformid"] = new EntityReference("ewt_supportform", f), ["ewt_name"] = "1341", ["ewt_refkey"] = "1341", ["ewt_cwt"] = 11675.89m });
        var r = Import(tax, Xlsx(Heads, [1341, null, "Alon", 11675.89m], ["SI-2", null, "Bituin", "(1,000.50)"], [null, null, null, 10675.39m]));
        Assert.Equal((1, 0, 1), (r["Matched"], r["AmountDifference"], r["Pending"]));
        Assert.Equal([-1000.50m, 11675.89m], db.Rows("ewt_oracleline").Select(l => (decimal)l["ewt_amount"]).Order()); // total row skipped
        var sheet = Export(tax, "recon", $$"""{"batchId":"{{r["ReconBatchId"]}}"}""", out var name); Assert.Equal("Oracle recon Q1 2026.xlsx", name); Assert.Equal(["1341", "Alon", "11675.89", "11675.89", "0", "Matched", "0126-00001"], sheet[1]);
    }

    [Fact] public void Headings_over_two_rows()
    {
        // The amount heading sits in the row above, as in the merged cells of the sample.
        var rows = OracleReport.Lines(Convert.FromBase64String(Xlsx(["TRANSACTION WINDOW", "", "", "Net CWT\nAmount"], ["Transaction Number", "GL Date", "Trading Partner", null], ["A1", null, "P", 5m], [null, null, null, 7m])), "transaction number");
        Assert.Equal([("A1", 5m), (null, 7m)], rows.Select(l => (l.Reference, l.NetCwt))); // 7 is not the total, so it is kept
    }

    [Fact] public void Bad_oracle_files_are_refused_and_leave_nothing()
    {
        var ar = User("ar", Role.ArAp); const string Unreadable = "could not be read";
        Assert.Contains(Unreadable, ImportFails(ar, "***")); Assert.Contains(Unreadable, ImportFails(ar, Convert.ToBase64String("old xls or password"u8.ToArray())));
        var ms = new MemoryStream(); using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true)) using (var w = new StreamWriter(z.CreateEntry("xl/workbook.xml").Open())) w.Write("<!DOCTYPE x [<!ENTITY a \"b\">]><x>&a;</x>");
        Assert.Contains(Unreadable, ImportFails(ar, Convert.ToBase64String(ms.ToArray())));
        Assert.Contains("no \"Transaction Number\"", ImportFails(ar, Xlsx(["A", "B"], ["x", 1m]))); Assert.Contains("no \"NET CWT Amount\"", ImportFails(ar, Xlsx(["Transaction Number"], ["x"])));
        Assert.Contains("has no lines", ImportFails(ar, Xlsx(Heads))); Assert.Contains("Row 2", ImportFails(ar, Xlsx(Heads, ["x", null, "P", "n/a"]))); Assert.Contains("Row 2", ImportFails(ar, Xlsx(Heads, ["x", null, "P", null])));
        Assert.Empty(db.Rows("ewt_reconbatch"));
        db.Create(new("ewt_setting") { ["ewt_name"] = "OracleReferenceColumn", ["ewt_value"] = "SI Number" }); Assert.Contains("no \"SI Number\"", ImportFails(ar, Xlsx(Heads, ["x", null, "P", 1m])));
    }

    [Fact] public void Workbook_round_trip()
    {
        var s = Workbook.Read(Workbook.Write("A & B", ["H <1>"], [["=1+1", null, 1234.5m, new DateTime(2026, 1, 31), 7], [" ñ\u0001&"]])).Single();
        Assert.Equal(["H <1>"], s[0]); Assert.Equal(["=1+1", null, "1234.5", "46053", "7"], s[1]); Assert.Equal(["ñ&"], s[2]);
    }

    [Fact] public void Custom_report_uses_the_chosen_date()
    {
        var u = User("u", Role.TaxUser); db.Create(new("ewt_atccode") { ["ewt_name"] = "WC158", ["ewt_ratepercent"] = 1m });
        var a = Cert("A", new(2026, 1, 5), Stage.TaxSeniorManager); History(a, 1, ActionType.Approved, Stage.TaxApprover, new(2026, 1, 31, 17, 0, 0, DateTimeKind.Utc)); // Feb 1 in Manila
        var b = Cert("B", new(2026, 1, 6), Stage.NeedsReview, rejected: true); History(b, 1, ActionType.Approved, Stage.TaxApprover, new(2026, 2, 2)); History(b, 2, ActionType.Rejected, Stage.TaxSeniorManager, new(2026, 2, 3));
        string O(string by, string from, string to) => $$"""{"from":"{{from}}","to":"{{to}}","dateColumn":"{{by}}","columns":["controlNumber","rate","taxBase","a1Date","status"]}""";
        Assert.Equal(["A"], Export(u, "custom", O("a1Date", "2026-02-01", "2026-02-28"), out _).Skip(1).Select(r => r[0])); // B's approval was undone
        Assert.Single(Export(u, "custom", O("a1Date", "2026-01-01", "2026-01-31"), out _));
        Assert.Equal(["B"], Export(u, "custom", O("rejectedDate", "2026-02-01", "2026-02-28"), out _).Skip(1).Select(r => r[0]));
        var all = Export(u, "custom", O("extractDate", "2026-01-05", "2026-01-06"), out var name); Assert.Equal("Customized report 20260105-20260106.xlsx", name);
        Assert.Equal(["Control number", "Tax rate (%)", "Tax base", "A1 date", "Status"], all[0]); Assert.Equal(["A", "1", "1000", "46054", "Waiting: Tax Sr. Manager"], all[1]); Assert.Equal("Needs review (rejected)", all[2][4]);
        string F(string o, string report = "custom") => db.Fails<ExportReport>(u, ("Report", report), ("OptionsJson", o));
        Assert.Contains("after the To", F(O("a1Date", "2026-02-02", "2026-02-01"))); Assert.Contains("one year", F(O("a1Date", "2025-01-01", "2026-01-01"))); Assert.Contains("date column", F(O("x", "2026-01-01", "2026-01-02")));
        Assert.Contains("at least one", F("""{"from":"2026-01-01","to":"2026-01-02"}""")); Assert.Contains("not a report column", F("""{"from":"2026-01-01","to":"2026-01-02","columns":["x"]}""")); Assert.Contains("does not exist", F("{}", "x"));
        Assert.Contains("From and a To", F("{}")); Assert.Contains("Choose an Oracle", F("{}", "recon"));
    }

    [Fact] public void Standard_reports()
    {
        var u = User("u", Role.Approver3); var done = Cert("A", new(2026, 1, 5), Stage.Completed); Cert("B", new(2026, 1, 6), Stage.NeedsReview, ValidationStatus.Invalid);
        foreach (var c in new[] { done, Cert("C", new(2026, 1, 7), Stage.TaxApprover, ValidationStatus.Provisional) })
        { var f = db.Create(new("ewt_supportform") { ["ewt_certificateid"] = new EntityReference("ewt_certificate", c) }); db.Create(new("ewt_supportline") { ["ewt_supportformid"] = new EntityReference("ewt_supportform", f), ["ewt_name"] = "SI-1", ["ewt_taxbase"] = 100m, ["ewt_vat"] = 12m, ["ewt_cwt"] = 1m }); }
        Assert.Equal(["A", "Alon", "900", "SI-1", null, "100", "12", "112", "1", "111"], Assert.Single(Export(u, "support", """{"year":2026,"quarter":1}""", out _).Skip(1)));
        Assert.Equal(["A", "C"], Export(u, "validity", """{"from":"2026-01-01","to":"2026-01-07"}""", out _).Skip(1).Select(r => r[0]));
    }

    [Fact] public void Daily_summary_goes_to_the_right_people()
    {
        var svc = Service(); var a1 = User("a1", Role.Approver1); var off = User("off", Role.Approver1); var a2 = User("a2", Role.Approver2); var admin = User("admin", Role.Admin); var gone = User("gone", Role.Approver1); User("noprofile", Role.Approver1);
        db.Update(new("systemuser", gone) { ["isdisabled"] = true }); Notify(a1); Notify(off, false); Notify(a2); Notify(admin); Notify(gone);
        for (var i = 1; i <= 6; i++) Cert("N" + i, new(2026, 1, i), Stage.TaxApprover, payor: "<b>" + i);
        db.Create(new("ewt_setting") { ["ewt_name"] = "AppUrl", ["ewt_value"] = "https://apps.powerapps.com/x" });
        db.Call<ReportFailure>(svc, ("FileName", "f"), ("DocumentUrl", "https://example.com/f"), ("Detail", "d"), ("IsSupportForm", false));
        var mails = JsonDocument.Parse((string)db.Call<GetDailySummary>(svc)["Json"]).RootElement.EnumerateArray().ToDictionary(m => m.GetProperty("to").GetString()!, m => m);
        Assert.Equal(["a1@example.com", "admin@example.com"], mails.Keys.Order()); // the second approver has nothing waiting
        var body = mails["a1@example.com"].GetProperty("body").GetString()!; Assert.Equal("EasyWT: 6 items waiting for you", mails["a1@example.com"].GetProperty("subject").GetString());
        Assert.Contains("N5, &lt;b&gt;5", body); Assert.DoesNotContain("N6", body); Assert.Contains("href=\"https://apps.powerapps.com/x\"", body);
        Assert.Equal("admin@example.com", db.Call<ReportFailure>(svc, ("FileName", "f"), ("DocumentUrl", "https://example.com/f"), ("Detail", "d"), ("IsSupportForm", false))["NotifyEmails"]);
    }
}
