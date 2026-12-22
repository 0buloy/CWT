using System.Text.Json;
using System.Text.Json.Nodes;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;
namespace EasyWT.Plugins.Tests;

/// <summary>Runs the whole UAT pack through the plug-ins, so the results the testers are told to expect are true on any scan date.</summary>
public class UatPackTests
{
    readonly FakeDataverse db = new();
    readonly Dictionary<string, Guid> users = [];
    static readonly JsonObject Pack = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "uat", "pack.json")))!.AsObject();
    static string Root() { var d = new DirectoryInfo(AppContext.BaseDirectory); while (!Directory.Exists(Path.Combine(d.FullName, "uat"))) d = d.Parent!; return d.FullName; }
    static string S(JsonNode? n) => (string?)n ?? ""; static decimal? N(JsonNode? n) => (decimal?)n;

    Guid User(string name, Guid role)
    {
        var u = db.Create(new("systemuser") { ["internalemailaddress"] = name.Replace(" ", "") + "@example.com", ["isdisabled"] = false });
        db.Create(new("role", role)); db.Create(new("systemuserroles") { ["systemuserid"] = u, ["roleid"] = role }); return users[name] = u;
    }
    static Guid RoleId(Role r) => Caller.RoleIds.Single(x => x.Value == r).Key;

    [Theory, InlineData("2027-01-20", 2026, 4), InlineData("2027-03-10", 2027, 1), InlineData("2027-05-05", 2027, 1), InlineData("2027-07-01", 2027, 2), InlineData("2027-10-01", 2027, 3), InlineData("2026-12-22", 2026, 4)]
    public void Uat_pack_gives_the_expected_results(string scanDay, int year, int quarter)
    {
        db.Now = DateTime.SpecifyKind(DateTime.Parse(scanDay).AddHours(3), DateTimeKind.Utc);
        User("Service", Caller.ServiceRoleId); User("Tax User", RoleId(Role.TaxUser)); User("AR/AP", RoleId(Role.ArAp)); User("Approver 1", RoleId(Role.Approver1)); User("Approver 2", RoleId(Role.Approver2)); User("Approver 3", RoleId(Role.Approver3)); User("Admin", RoleId(Role.Admin));
        var co = Pack["company"]!; var company = db.Create(new("ewt_legalentity") { ["ewt_name"] = S(co["name"]), ["ewt_tin"] = S(co["tin"]), ["ewt_registeredname"] = S(co["registeredName"]), ["ewt_rdocode"] = S(co["rdo"]) });
        db.Create(new("ewt_branch") { ["ewt_legalentityid"] = new EntityReference("ewt_legalentity", company), ["ewt_tin"] = S(co["tin"]), ["ewt_address"] = S(co["address"]), ["ewt_zip"] = S(co["zip"]) });
        foreach (var (_, p) in Pack["payors"]!.AsObject()) db.Create(new("ewt_payor") { ["ewt_name"] = S(p!["name"]), ["ewt_tin"] = S(p["tin"]) });
        foreach (var (code, a) in Pack["atc"]!.AsObject()) db.Create(new("ewt_atccode") { ["ewt_name"] = code, ["ewt_nature"] = S(a!["nature"]), ["ewt_ratepercent"] = N(a["rate"])!.Value });

        var ids = new Dictionary<string, string>();
        foreach (var c in Pack["certificates"]!.AsArray())
        {
            var id = S(c!["id"]); var file = Register(id, c["uploader"] is JsonNode u ? S(u) : "Tax User", false);
            var r = db.Call<SaveReading>(users["Service"], ("IntakeFileId", file["IntakeFileId"]), ("PredictionJson", Prediction(c, year, quarter)));
            var row = db.Row("ewt_certificate", ids[id] = (string)file["CertificateId"]);
            Assert.Equal((id, S(c["status"]), S(c["stage"])), (id, ((ValidationStatus)Choice(row, "ewt_validation")).ToString(), ((Stage)Choice(row, "ewt_stage")).ToString()));
            Assert.Equal(c["failed"]!.AsArray().Select(S).Order(), db.Rows("ewt_validationresult").Where(v => ((EntityReference)v["ewt_certificateid"]).Id == row.Id && !(bool)v["ewt_passed"]).Select(v => (string)v["ewt_name"]).Order());
        }

        Assert.Equal(Numbers("dashboard"), Dashboard(year, quarter, "loaded", "valid", "provisional", "rejected", "completed"));

        // The same file again gets no certificate.
        Assert.True((bool)Register("U03", "Tax User", false)["IsDuplicate"]);

        // Support forms are paired before approval, because a completed certificate takes no more of them.
        foreach (var f in Pack["supportForms"]!.AsArray())
        {
            var file = (string)Register(S(f!["id"]), "Tax User", true)["IntakeFileId"];
            var lines = f["lines"]!.AsArray().Select(l => new { reference = S(l![0]), refDate = "2026-01-15", taxBase = N(l[1]), vat = N(l[2]), cwt = N(l[3]) });
            db.Call<SaveSupportForm>(users["Service"], ("IntakeFileId", file), ("DataJson", JsonSerializer.Serialize(new { payorName = "x", payorTin = "x", lines })));
            db.Call<PairSupportForm>(users["Tax User"], ("IntakeFileId", file), ("CertificateId", ids[S(f["for"])]));
        }

        // Corrections: the right amounts for U08, the payor TIN for U13. U09 stays Invalid and is not submitted.
        foreach (var (id, fix, stage) in new[] { ("U08", (Action<Dictionary<string, object?>>)(d => { var l = (Dictionary<string, object?>)((object[])d["lines"]!)[0]; l["total"] = 20000; l["taxWithheld"] = 200; }), "TaxApprover"), ("U13", d => d["payorTin"] = "900-100-200-00000", "TaxApprover"), ("U09", _ => { }, "NeedsReview") })
        {
            var data = Correct(Pack["certificates"]!.AsArray().Single(c => S(c!["id"]) == id)!, year, quarter); fix(data);
            Assert.Equal((id, stage), (id, (string)db.Call<SaveCorrection>(users["Tax User"], ("CertificateId", ids[id]), ("DataJson", JsonSerializer.Serialize(data)), ("Submit", true))["Stage"]));
        }

        // Nobody approves their own upload, and Provisional needs a reason.
        Assert.Contains("uploaded", Refused("Approver 1", ids["U04"])); Assert.Contains("reason", Refused("Approver 1", ids["U06"])); Assert.NotEmpty(Refused("Approver 1", ids["U09"])); Assert.NotEmpty(Refused("Approver 1", ids["U01"] + "," + ids["U06"]));
        var bulk = new[] { "U01", "U02", "U03" }.Select(i => db.Row("ewt_certificate", ids[i])).ToList(); Assert.Equal((N(Pack["bulk"]!["base"]), N(Pack["bulk"]!["tax"])), (bulk.Sum(b => (decimal)b["ewt_totalbase"]), bulk.Sum(b => (decimal)b["ewt_totaltax"])));
        foreach (var who in new[] { "Approver 1", "Approver 2", "Approver 3" })
        {
            db.Call<Approve>(users[who], ("CertificateIds", string.Join(",", ids["U01"], ids["U02"], ids["U03"])));
            db.Call<Approve>(users[who], ("CertificateIds", ids["U06"]), ("Reason", "Customer confirmed the ZIP code"));
        }

        var oracle = Pack["oracle"]!.AsArray().Select(l => new object?[] { (string?)l![0], S(l[1]), N(l[2]) }).ToList(); oracle.Add([null, null, oracle.Sum(l => (decimal)l[2]!)]);
        db.Call<ImportOracleReport>(users["AR/AP"], ("FileName", "oracle.xlsx"), ("Content", Convert.ToBase64String(Workbook.Write("S", ["Transaction Number", "Trading Partner", "NET CWT Amount"], [.. oracle]))), ("Year", year), ("Quarter", quarter));
        Assert.Equal(Pack["recon"]!.AsObject().ToDictionary(x => x.Key, x => (int)x.Value!), db.Rows("ewt_reconline").GroupBy(x => ((ReconResult)Choice(x, "ewt_result")).ToString()).ToDictionary(g => g.Key, g => g.Count()));

        int Rows(string report, object options) => (int)db.Call<ExportReport>(users["Tax User"], ("Report", report), ("OptionsJson", JsonSerializer.Serialize(options)))["RowCount"];
        var day = scanDay[..10]; Assert.Equal((Numbers("reports")["support"], Numbers("reports")["validity"]), (Rows("support", new { year, quarter }), Rows("validity", new { from = day, to = day })));

        var sawt = db.Call<GenerateSawt>(users["Tax User"], ("LegalEntityId", company.ToString()), ("Year", year), ("Quarter", quarter)); var dat = ((string)sawt["Content"]).TrimEnd().Split("\r\n"); var x = Pack["sawt"]!;
        Assert.Equal((int)x["lines"]!, dat.Length - 2); Assert.EndsWith(FormattableString.Invariant($",{N(x["base"]):0.00},{N(x["tax"]):0.00}"), dat[^1]);
    }

    static Dictionary<string, int> Numbers(string k) => Pack[k]!.AsObject().ToDictionary(x => x.Key, x => (int)x.Value!);
    Dictionary<string, int> Dashboard(int year, int quarter, params string[] keys) { var j = JsonDocument.Parse((string)db.Call<GetDashboard>(users["Tax User"], ("Year", db.Now.Year))["Json"]).RootElement; return keys.ToDictionary(k => k, k => j.GetProperty(k).GetInt32()); }
    static int Choice(Entity e, string c) => e.GetAttributeValue<OptionSetValue>(c).Value - 256030000;
    string Refused(string who, string certs) => db.Fails<Approve>(users[who], ("CertificateIds", certs));
    ParameterCollection Register(string id, string by, bool support) => db.Call<RegisterDocument>(users["Service"], ("FileName", id + ".pdf"), ("FileHash", "H" + id), ("DocumentUrl", $"https://example.com/{Guid.NewGuid()}.pdf"), ("UploadedByEmail", by.Replace(" ", "") + "@example.com"), ("IsSupportForm", support));

    static Dictionary<string, object?> Correct(JsonNode c, int year, int quarter)
    {
        var l = JsonNode.Parse(Prediction(c, year, quarter))!["labels"]!; string? V(string k) => l[k] is JsonNode n ? S(n["value"]) : null; string Day(string k) => DateTime.Parse(V(k)!, System.Globalization.CultureInfo.InvariantCulture).ToString("yyyy-MM-dd");
        object Sig(string w) => new { signed = V(w + "Signature") != null, name = V(w + "SignatoryName"), title = V(w + "SignatoryTitle"), tin = V(w + "SignatoryTin") };
        return new() { ["periodFrom"] = Day("PeriodFrom"), ["periodTo"] = Day("PeriodTo"), ["payeeTin"] = V("PayeeTin"), ["payeeName"] = V("PayeeName"), ["payeeAddress"] = V("PayeeAddress"), ["payeeZip"] = V("PayeeZip"), ["payorTin"] = V("PayorTin"), ["payorName"] = V("PayorName"), ["payorAddress"] = V("PayorAddress"), ["payorZip"] = V("PayorZip"),
            ["payorSignatory"] = Sig("Payor"), ["payeeSignatory"] = Sig("Payee"), ["lines"] = c["lines"]!.AsArray().Select(x => (object)new Dictionary<string, object?> { ["nature"] = S(Pack["atc"]![S(x![0])]!["nature"]), ["atc"] = S(x[0]), ["month1"] = N(x[1]), ["month2"] = N(x[2]), ["month3"] = N(x[3]), ["total"] = N(x[4]), ["taxWithheld"] = N(x[5]) }).ToArray() };
    }

    /// <summary>What AI Builder returns when it reads the scan without mistakes.</summary>
    static string Prediction(JsonNode c, int year, int quarter)
    {
        var co = Pack["company"]!; var p = Pack["payors"]![S(c["payor"])]!; var ch = c["change"] as JsonObject ?? []; string Or(string k, JsonNode? d) => ch.ContainsKey(k) ? S(ch[k]) : S(d);
        var y = year - ((int?)ch["yearsBack"] ?? 0); var first = new DateTime(y, quarter * 3 - 2, 1); var signed = (bool?)ch["payorSigned"] ?? true;
        var fields = new Dictionary<string, string>
        {
            ["PeriodFrom"] = first.ToString("MM/dd/yyyy"), ["PeriodTo"] = first.AddMonths(3).AddDays(-1).ToString("MM/dd/yyyy"), ["PayeeTin"] = S(co["tin"]), ["PayeeName"] = S(co["registeredName"]), ["PayeeAddress"] = S(co["address"]), ["PayeeZip"] = Or("payeeZip", co["zip"]),
            ["PayorTin"] = Or("payorTin", p["tin"]), ["PayorName"] = Or("payorName", p["name"]), ["PayorAddress"] = S(p["address"]), ["PayorZip"] = S(p["zip"]), ["PayorSignature"] = signed ? "signed" : "", ["PayorSignatoryName"] = "A. Sample", ["PayorSignatoryTitle"] = "Finance Manager", ["PayorSignatoryTin"] = "900-000-001-00000",
            ["PayeeSignature"] = "signed", ["PayeeSignatoryName"] = "B. Sample", ["PayeeSignatoryTitle"] = "Tax Manager", ["PayeeSignatoryTin"] = "900-000-101-00000"
        };
        string[] cols = ["Month1", "Month2", "Month3", "Total", "TaxWithheld"]; object Cell(string v) => new { value = v, confidence = 0.95 };
        var rows = c["lines"]!.AsArray().Select(l =>
        {
            var atc = S(l![0]); var d = new Dictionary<string, object> { ["Nature"] = Cell(Pack["atc"]![atc] is JsonNode a ? S(a["nature"]) : "Unknown income"), ["Atc"] = Cell(atc) };
            for (var i = 0; i < 5; i++) if (N(l[i + 1]) is decimal v) d[cols[i]] = Cell(v.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture)); return d;
        }).ToList();
        return JsonSerializer.Serialize(new { labels = fields.Where(f => f.Value != "").ToDictionary(f => f.Key, f => Cell(f.Value)), tables = new { IncomePayments = new { entries = rows } } });
    }
}
