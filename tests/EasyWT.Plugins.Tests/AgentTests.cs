using System.Text.Json;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;
namespace EasyWT.Plugins.Tests;

public class AgentTests
{
    readonly FakeDataverse db = new(); // the clock is 5 May 2026
    static OptionSetValue C(Enum v) => new(256030000 + Convert.ToInt32(v));
    Guid User(params Role[] roles)
    {
        var u = db.Create(new("systemuser"));
        foreach (var r in roles) { var id = Caller.RoleIds.Single(x => x.Value == r).Key; if (!db.Rows("role").Any(x => x.Id == id)) db.Create(new("role", id)); db.Create(new("systemuserroles") { ["systemuserid"] = u, ["roleid"] = id }); }
        return u;
    }
    Guid Cert(string no, DateTime scan, Stage stage, ValidationStatus v = ValidationStatus.Valid, string payor = "Alon", Guid? by = null) => db.Create(new("ewt_certificate")
    {
        ["ewt_name"] = no, ["ewt_scandate"] = scan, ["ewt_stage"] = C(stage), ["ewt_validation"] = C(v), ["ewt_payorname"] = payor, ["ewt_payortin"] = "900-100-200-00000", ["ewt_payeetin"] = "000-111-222-00000", ["ewt_payorsigntin"] = "900-000-000-00000",
        ["ewt_uploadedbyid"] = new EntityReference("systemuser", by ?? Guid.NewGuid()), ["ewt_totaltax"] = 10.0000000000m, ["ewt_totalbase"] = 1000m, ["ewt_sawtyear"] = 2026, ["ewt_sawtquarter"] = 1, ["ewt_periodfrom"] = new DateTime(2026, 1, 1), ["ewt_periodto"] = new DateTime(2026, 3, 31)
    });
    JsonElement Ask<T>(Guid who, params (string, object)[] p) where T : ApiPlugin, new()
    {
        var before = JsonSerializer.Serialize(Snapshot()); var json = (string)db.Call<T>(who, p)["Json"];
        Assert.Equal(before, JsonSerializer.Serialize(Snapshot())); // the assistant's actions never write
        Assert.DoesNotContain("0000000", json.Replace("0126-00000", "")); // amounts have two decimals
        foreach (var tin in new[] { "900-100-200", "000-111-222", "900-000-000" }) Assert.DoesNotContain(tin, json);
        return JsonDocument.Parse(json).RootElement;
    }
    object Snapshot() => new[] { "ewt_certificate", "ewt_approvalhistory", "ewt_validationresult", "ewt_supportform" }.SelectMany(t => db.Rows(t)).OrderBy(e => e.Id).Select(e => e.Attributes.OrderBy(a => a.Key).Select(a => a.Key + "=" + (a.Value is EntityReference r ? r.Id : a.Value is OptionSetValue o ? o.Value : a.Value))).ToList();
    static string[] Shown(JsonElement j) => [.. j.GetProperty("shown").EnumerateArray().Select(r => r.GetProperty("controlNumber").GetString()!)];

    [Fact] public void Finds_by_number_name_status_result_and_date()
    {
        var u = User(Role.TaxUser); Cert("0126-00001", new(2026, 1, 5), Stage.Completed); Cert("0226-00002", new(2026, 2, 5), Stage.TaxApprover, ValidationStatus.Provisional, "Bituin Trading"); Cert("0226-00003", new(2026, 2, 6), Stage.Extracting); Cert("0124-00009", new(2024, 1, 5), Stage.TaxApprover);
        string[] F(params (string, object)[] p) => Shown(Ask<FindCertificates>(u, p));
        Assert.Equal(["0126-00001", "0226-00002", "0226-00003"], F()); // the last 12 months
        Assert.Equal(["0124-00009"], F(("Search", " 0124-00009 "))); // a control number is found whatever its age
        Assert.Equal(["0226-00002"], F(("Search", "bituin"))); Assert.Equal(["0226-00002"], F(("Validation", "provisional")));
        Assert.Equal(["0124-00009", "0226-00002"], F(("Status", "tax approver"))); Assert.Equal(["0226-00002"], F(("Status", "Tax Approver"), ("From", "2026-01-01")));
        Assert.Equal(["0126-00001"], F(("Status", "Completed"))); Assert.Equal(["0126-00001"], F(("From", "2026-01-05"), ("To", "2026-01-05"))); Assert.Empty(F(("Search", "0124-00009"), ("Status", "Completed")));
        Assert.Equal(["0126-00001"], F(("Validation", "Valid"))); // one still being read has no result
        string Bad(params (string, object)[] p) => db.Fails<FindCertificates>(u, p);
        Assert.Contains("Status must be", Bad(("Status", "x"))); Assert.Contains("Validation must be", Bad(("Validation", "x"))); Assert.Contains("must be a date", Bad(("From", "5 Jan")));
        Assert.Contains("after the To", Bad(("From", "2026-02-02"), ("To", "2026-02-01"))); Assert.Contains("one year", Bad(("From", "2025-01-01"), ("To", "2026-01-01")));
        Assert.Contains("EasyWT role", db.Fails<FindCertificates>(User())); Assert.Contains("EasyWT role", db.Fails<ExplainCertificate>(User(), ("ControlNumber", "0126-00001")));
    }

    [Fact] public void Mine_matches_the_role_and_long_lists_are_cut()
    {
        for (var i = 1; i <= 25; i++) Cert($"0126-{i:00000}", new DateTime(2026, 1, 1).AddDays(i), Stage.TaxApprover);
        Cert("0126-00099", new(2026, 1, 1), Stage.WithArAp);
        var j = Ask<FindCertificates>(User(Role.Approver1), ("Status", "Mine"));
        Assert.Equal((25, 250m, 20), (j.GetProperty("count").GetInt32(), j.GetProperty("taxWithheld").GetDecimal(), Shown(j).Length)); Assert.Contains("oldest 20", j.GetProperty("searched").GetString()); Assert.Equal("0126-00001", Shown(j)[0]);
        Assert.Equal(["0126-00099"], Shown(Ask<FindCertificates>(User(Role.ArAp), ("Status", "mine")))); Assert.Empty(Shown(Ask<FindCertificates>(User(Role.Admin), ("Status", "mine"))));
    }

    [Fact] public void Explains_failed_checks_next_step_and_history()
    {
        var tax = User(Role.TaxUser); var id = Cert("0126-00001", new(2026, 1, 5), Stage.NeedsReview, ValidationStatus.Invalid); var parent = new EntityReference("ewt_certificate", id);
        void Result(string name, bool ok, int n) => db.Create(new("ewt_validationresult") { ["ewt_certificateid"] = parent, ["ewt_name"] = name, ["ewt_passed"] = ok, ["ewt_lineno"] = n, ["ewt_iffailed"] = C(ValidationStatus.Invalid), ["ewt_message"] = name + " message" });
        Result("Total", false, 2); Result("Atc", false, 1); Result("Months", true, 3); db.Create(new("ewt_supportform") { ["ewt_certificateid"] = parent });
        db.Create(new("ewt_approvalhistory") { ["ewt_certificateid"] = parent, ["ewt_step"] = 1, ["ewt_action"] = C(ActionType.Rejected), ["ewt_fromstage"] = C(Stage.TaxSeniorManager), ["ewt_on"] = new DateTime(2026, 2, 1, 17, 0, 0, DateTimeKind.Utc), ["ewt_reason"] = "Wrong total" });
        var j = Ask<ExplainCertificate>(tax, ("ControlNumber", "0126-00001")); string S(string k) => j.GetProperty(k).GetString()!;
        Assert.Equal(["Atc message", "Total message"], j.GetProperty("failedChecks").EnumerateArray().Select(f => f.GetProperty("check").GetString())); Assert.Contains("corrected 2307", j.GetProperty("failedChecks")[1].GetProperty("howToFix").GetString());
        Assert.Equal((1, 1, "Q1 2026", "2026-01-01 to 2026-03-31"), (j.GetProperty("checksPassed").GetInt32(), j.GetProperty("supportForms").GetInt32(), S("sawtQuarter"), S("period")));
        Assert.Contains("cannot be submitted", S("nextStep")); Assert.Contains("not waiting for approval", S("yourApproval"));
        var h = j.GetProperty("history")[0]; Assert.Equal(("2026-02-02", "Rejected", "Tax Sr. Manager", "Wrong total"), (h.GetProperty("on").GetString(), h.GetProperty("action").GetString(), h.GetProperty("atStage").GetString(), h.GetProperty("reason").GetString())); // Philippine day
        Assert.Contains("No certificate", db.Fails<ExplainCertificate>(tax, ("ControlNumber", "x")));
    }

    [Fact] public void Says_whether_you_can_decide()
    {
        var a = User(Role.Approver1); Cert("1", new(2026, 1, 5), Stage.TaxApprover, by: a); Cert("2", new(2026, 1, 5), Stage.TaxApprover, ValidationStatus.Provisional); Cert("3", new(2026, 1, 5), Stage.Controller);
        JsonElement E(string n) => Ask<ExplainCertificate>(a, ("ControlNumber", n));
        Assert.Contains("uploaded or corrected by you", E("1").GetProperty("yourApproval").GetString()); Assert.Contains("You can decide", E("2").GetProperty("yourApproval").GetString()); Assert.Contains("needs a reason", E("2").GetProperty("nextStep").GetString());
        Assert.Contains("do not have the role", E("3").GetProperty("yourApproval").GetString());
    }

    [Fact] public void Every_check_has_a_fix()
    {
        var fields = Validator.Validate(new CertificateData { Lines = { new IncomeLine() } }, new ReferenceData()).Checks.Select(c => c.Field).Append("Company").Append("Duplicate").Distinct();
        Assert.Equal(fields.Order(), ExplainCertificate.Fixes.Keys.Order());
    }

    [Fact] public void Recon_report_finds_the_newest_upload_of_a_quarter()
    {
        var u = User(Role.TaxUser); string Run(string o) => (string)db.Call<ExportReport>(u, ("Report", "recon"), ("OptionsJson", o))["FileName"];
        Guid Batch(int q, bool done, DateTime on) => db.Create(new("ewt_reconbatch") { ["ewt_year"] = 2026, ["ewt_quarter"] = q, ["ewt_processed"] = done, ["createdon"] = on });
        Batch(1, true, new(2026, 4, 1)); var newest = Batch(1, true, new(2026, 4, 2)); Batch(1, false, new(2026, 4, 3)); db.Create(new("ewt_reconline") { ["ewt_reconbatchid"] = new EntityReference("ewt_reconbatch", newest), ["ewt_name"] = "R1", ["ewt_result"] = C(ReconResult.Matched) });
        Assert.Equal("Oracle recon Q1 2026.xlsx", Run("""{"year":2026,"quarter":1}""")); Assert.Equal(1, db.Call<ExportReport>(u, ("Report", "recon"), ("OptionsJson", """{"year":2026,"quarter":1}"""))["RowCount"]);
        Assert.Contains("No Oracle report", db.Fails<ExportReport>(u, ("Report", "recon"), ("OptionsJson", """{"year":2026,"quarter":2}""")));
    }
}
