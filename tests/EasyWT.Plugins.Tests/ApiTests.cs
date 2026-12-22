using EasyWT.Rules;
using Microsoft.Xrm.Sdk;
namespace EasyWT.Plugins.Tests;

public class ApiTests
{
    readonly FakeDataverse db = new();
    readonly Guid svc, tax, ar, a1, a2, a3, admin, nobody, company;
    int files;
    const string Nature = "Supplier of goods";

    Guid User(string name, Guid? role, bool viaTeam = false)
    {
        var u = db.Create(new("systemuser") { ["internalemailaddress"] = name + "@example.com" });
        if (role is not Guid root) return u;
        // A business unit copy of the role, as Dataverse makes.
        var copy = db.Create(new("role") { ["parentrootroleid"] = new EntityReference("role", root) });
        if (!viaTeam) { db.Create(new("systemuserroles") { ["systemuserid"] = u, ["roleid"] = copy }); return u; }
        var team = Guid.NewGuid();
        db.Create(new("teammembership") { ["systemuserid"] = u, ["teamid"] = team }); db.Create(new("teamroles") { ["teamid"] = team, ["roleid"] = copy });
        return u;
    }
    static Guid RoleId(Role r) => Caller.RoleIds.Single(x => x.Value == r).Key;

    public ApiTests()
    {
        svc = User("svc", Caller.ServiceRoleId); tax = User("tax", RoleId(Role.TaxUser)); ar = User("ar", RoleId(Role.ArAp)); a1 = User("a1", RoleId(Role.Approver1), viaTeam: true);
        a2 = User("a2", RoleId(Role.Approver2)); a3 = User("a3", RoleId(Role.Approver3)); admin = User("admin", RoleId(Role.Admin)); nobody = User("nobody", null);
        company = db.Create(new("ewt_legalentity") { ["ewt_name"] = "Sample", ["ewt_tin"] = "000-111-222-00000", ["ewt_registeredname"] = "Sample Stores, Inc.", ["ewt_rdocode"] = "000" });
        db.Create(new("ewt_branch") { ["ewt_legalentityid"] = new EntityReference("ewt_legalentity", company), ["ewt_tin"] = "000-111-222-00000", ["ewt_address"] = "Unit 1", ["ewt_zip"] = "1000" });
        db.Create(new("ewt_payor") { ["ewt_name"] = "Alon Corp", ["ewt_tin"] = "900-100-200-00000" });
        db.Create(new("ewt_atccode") { ["ewt_name"] = "WC158", ["ewt_nature"] = Nature, ["ewt_ratepercent"] = 1m });
    }

    static string Data(decimal total = 1000, string zip = "1000", decimal? tax = null, string confidence = "0.95", string payorTin = "900-100-200-00000") => FormattableString.Invariant($$"""
        {"periodFrom":"2026-01-01","periodTo":"2026-03-31","payeeTin":"000-111-222-00000","payeeName":"Sample Stores Inc","payeeAddress":"Unit 1","payeeZip":"{{zip}}",
         "payorTin":"{{payorTin}}","payorName":"Alon Corp","payorAddress":"x","payorZip":"1100","confidence":{{confidence}},
         "payorSignatory":{"signed":true,"name":"A","title":"B","tin":"1"},"payeeSignatory":{"signed":true,"name":"A","title":"B","tin":"1"},
         "lines":[{"nature":"{{Nature}}","atc":"WC158","month1":{{total}},"month2":null,"total":{{total}},"taxWithheld":{{tax ?? total / 100}}}]}
        """);
    ParameterCollection Register(string? hash = null, bool support = false, string by = "tax") => db.Call<RegisterDocument>(svc,
        ("FileName", "a.pdf"), ("FileHash", hash ?? "H" + ++files), ("DocumentUrl", "https://example.com/a.pdf"), ("UploadedByEmail", by + "@example.com"), ("IsSupportForm", support));
    string Scan(string data, string by = "tax") { var id = (string)Register(by: by)["CertificateId"]; db.Call<SaveExtraction>(svc, ("CertificateId", id), ("DataJson", data)); return id; }
    Stage StageOf(string id) => (Stage)(db.Row("ewt_certificate", id).GetAttributeValue<OptionSetValue>("ewt_stage").Value - 256030000);
    void Approve(Guid who, params string[] ids) => db.Call<Approve>(who, ("CertificateIds", string.Join(",", ids)));
    string Finish(string id) { Approve(a1, id); Approve(a2, id); Approve(a3, id); return id; }

    [Fact] public void Full_route_ends_in_a_versioned_sawt()
    {
        var one = Finish(Scan(Data(1000))); var waiting = Scan(Data(2000));
        Assert.Equal(Stage.Completed, StageOf(one)); Assert.Equal(Stage.TaxApprover, StageOf(waiting));
        Assert.Equal(["0526-00001", "0526-00002"], db.Rows("ewt_certificate").Select(c => (string)c["ewt_name"]).Order());
        Assert.Equal([1, 2, 3, 4], db.Rows("ewt_approvalhistory").Where(h => ((EntityReference)h["ewt_certificateid"]).Id.ToString() == one).Select(h => (int)h["ewt_step"]).Order());
        var first = Sawt(tax); var second = Sawt(a3);
        Assert.Equal("00011122200000320261702Q.DAT", first["FileName"]); Assert.Equal(first["Content"], second["Content"]);
        Assert.EndsWith("CSAWT,C1702Q,000111222,0000,03/2026,1000.00,10.00,,,,,,,,\r\n", (string)first["Content"]);
        Assert.Equal([1, 2], db.Rows("ewt_sawtrun").Select(r => (int)r["ewt_version"]).Order());
        Assert.Equal(2, db.Rows("ewt_sawtrunline").Count());
    }
    ParameterCollection Sawt(Guid who, int q = 1) => db.Call<GenerateSawt>(who, ("LegalEntityId", company.ToString()), ("Year", 2026), ("Quarter", q));

    [Fact] public void Roles_are_enforced_on_every_action()
    {
        var id = Scan(Data()); const string No = "do not have the role", Svc = "service account";
        foreach (var u in new[] { nobody, svc, tax, ar, a2, a3, admin }) { Assert.Contains(No, db.Fails<Approve>(u, ("CertificateIds", id))); Assert.Contains(No, db.Fails<Reject>(u, ("CertificateId", id), ("Reason", "x"))); }
        foreach (var u in new[] { nobody, tax, a1, admin })
        {
            Assert.Contains(Svc, db.Fails<RegisterDocument>(u)); Assert.Contains(Svc, db.Fails<SaveExtraction>(u, ("CertificateId", id), ("DataJson", Data()))); Assert.Contains(Svc, db.Fails<SaveSupportForm>(u));
        }
        foreach (var u in new[] { nobody, svc, a1, ar, admin }) { Assert.Contains(No, db.Fails<SaveCorrection>(u, ("CertificateId", id), ("DataJson", Data()))); Assert.Contains(No, db.Fails<ReturnToArAp>(u, ("CertificateId", id), ("Reason", "x"))); Assert.Contains(No, db.Fails<PairSupportForm>(u)); }
        foreach (var u in new[] { nobody, svc, a1, tax }) Assert.Contains(No, db.Fails<SendToTaxUser>(u, ("CertificateId", id), ("Reason", "x")));
        foreach (var u in new[] { nobody, svc, ar }) Assert.Contains(No, db.Fails<GenerateSawt>(u));
        foreach (var u in new[] { nobody, a1, admin }) Assert.Contains(No, db.Fails<RunRecon>(u));
        Assert.Equal(Stage.TaxApprover, StageOf(id));
    }

    [Fact] public void Uploader_cannot_approve() => Assert.Contains("someone else", db.Fails<Approve>(a1, ("CertificateIds", Scan(Data(), by: "a1"))));

    [Fact] public void Bulk_with_provisional_rolls_back()
    {
        var ok = Scan(Data(1)); var prov = Scan(Data(2, zip: "9"));
        Assert.Contains("reviewed on its own", db.Fails<Approve>(a1, ("CertificateIds", $"{ok},{prov}"), ("Reason", "sneaky")));
        Assert.Equal(Stage.TaxApprover, StageOf(ok));
        Assert.Contains("reason", db.Fails<Approve>(a1, ("CertificateIds", prov)));
        db.Call<Approve>(a1, ("CertificateIds", prov), ("Reason", "confirmed")); Assert.Equal(Stage.TaxSeniorManager, StageOf(prov));
        Assert.Contains("twice", db.Fails<Approve>(a1, ("CertificateIds", $"{ok},{ok}")));
        Assert.Contains("invalid id", db.Fails<Approve>(a1, ("CertificateIds", "x")));
    }

    [Fact] public void Invalid_is_corrected_then_submitted()
    {
        var id = Scan(Data(tax: 99)); Assert.Equal(Stage.NeedsReview, StageOf(id));
        Assert.Equal("Invalid", db.Call<SaveCorrection>(tax, ("CertificateId", id), ("DataJson", Data(tax: 98)), ("Submit", true))["Validation"]); Assert.Equal(Stage.NeedsReview, StageOf(id));
        Assert.Equal("TaxApprover", db.Call<SaveCorrection>(tax, ("CertificateId", id), ("DataJson", Data()), ("Submit", true))["Stage"]);
        Assert.Single(db.Rows("ewt_incomeline")); Assert.DoesNotContain(db.Rows("ewt_validationresult"), r => !(bool)r["ewt_passed"]);
        Assert.Contains("only be corrected", db.Fails<SaveCorrection>(tax, ("CertificateId", id), ("DataJson", Data())));
        Finish(id);
    }

    [Theory, InlineData("0.5"), InlineData("0")] public void Low_confidence_waits_for_a_person(string c) => Assert.Equal(Stage.NeedsReview, StageOf(Scan(Data(confidence: c))));

    [Fact] public void Reject_routes_and_replacement_copy()
    {
        var id = Scan(Data()); db.Call<Reject>(a1, ("CertificateId", id), ("Reason", "wrong")); Assert.Equal(Stage.WithArAp, StageOf(id));
        var copy = Scan(Data()); Assert.Equal(Stage.TaxApprover, StageOf(copy)); // the corrected copy is accepted
        db.Call<SendToTaxUser>(ar, ("CertificateId", id), ("Reason", "back"));
        Assert.Equal("Invalid", db.Call<SaveCorrection>(tax, ("CertificateId", id), ("DataJson", Data()), ("Submit", true))["Validation"]); // now the old one is the duplicate
        db.Call<ReturnToArAp>(tax, ("CertificateId", id), ("Reason", "replaced")); Assert.Equal(Stage.WithArAp, StageOf(id));
        Approve(a1, copy); db.Call<Reject>(a2, ("CertificateId", copy), ("Reason", "check")); Assert.Equal(Stage.NeedsReview, StageOf(copy)); Assert.True((bool)db.Row("ewt_certificate", copy)["ewt_rejected"]);
    }

    [Fact] public void Duplicates_by_content_and_file()
    {
        Scan(Data()); var second = Scan(Data()); Assert.Equal(Stage.NeedsReview, StageOf(second));
        Assert.Contains(db.Rows("ewt_validationresult"), r => r.Contains("ewt_message") && ((string)r["ewt_message"]).EndsWith("0526-00001"));
        Register("same"); var again = Register("SAME"); Assert.True((bool)again["IsDuplicate"]); Assert.Equal("", again["ControlNumber"]);
        Assert.Equal(3, db.Rows("ewt_certificate").Count());
    }

    [Fact] public void Unknown_company_is_invalid_when_there_are_several()
    {
        db.Create(new("ewt_legalentity") { ["ewt_tin"] = "000-333-444-00000", ["ewt_registeredname"] = "Other" });
        Assert.Equal(Stage.NeedsReview, StageOf(Scan(Data(7).Replace("000-111-222-00000", "123")))); Assert.Equal(Stage.TaxApprover, StageOf(Scan(Data())));
    }

    [Fact] public void Unreadable_payor_tin_is_named_before_the_sawt_runs()
    {
        var id = Scan(Data(payorTin: "??")); foreach (var u in new[] { a1, a2, a3 }) db.Call<Approve>(u, ("CertificateIds", id), ("Reason", "ok"));
        Assert.Contains("0526-00001 has no usable payor TIN", db.Fails<GenerateSawt>(tax, ("LegalEntityId", company.ToString()), ("Year", 2026), ("Quarter", 1)));
    }

    [Fact] public void Bad_input_is_refused_politely()
    {
        var id = (string)Register()["CertificateId"];
        foreach (var bad in new[] { "not json", "null", "{\"lines\":[{\"total\":\"abc\"}]}" }) Assert.Contains("document data", db.Fails<SaveExtraction>(svc, ("CertificateId", id), ("DataJson", bad)));
        db.Call<SaveExtraction>(svc, ("CertificateId", id), ("DataJson", "{}")); Assert.Equal(Stage.NeedsReview, StageOf(id));
        Assert.Contains("already extracted", db.Fails<SaveExtraction>(svc, ("CertificateId", id), ("DataJson", Data())));
        Assert.Contains("not an EasyWT user", db.Fails<RegisterDocument>(svc, ("FileName", "a"), ("FileHash", "z"), ("DocumentUrl", "u"), ("UploadedByEmail", "x@example.com")));
    }

    [Fact] public void Scan_date_is_the_philippine_day()
    { db.Now = new(2026, 12, 31, 16, 30, 0, DateTimeKind.Utc); Assert.Equal("0127-00001", Register()["ControlNumber"]); }

    [Fact] public void Settings_and_date_rules_come_from_tables()
    {
        db.Create(new("ewt_setting") { ["ewt_name"] = "TaxTolerance", ["ewt_value"] = "0.50" }); Assert.Equal(Stage.TaxApprover, StageOf(Scan(Data(1000, tax: 10.5m))));
        db.Create(new("ewt_daterule") { ["ewt_fromday"] = 101, ["ewt_untilday"] = 1231, ["ewt_period"] = new OptionSetValue(256030000), ["ewt_quarter"] = 2, ["ewt_yearoffset"] = 0 });
        Assert.Equal(2, (int)db.Row("ewt_certificate", Scan(Data(5)))["ewt_sawtquarter"]);
    }

    [Fact] public void Support_form_pairing_and_recon()
    {
        var paid = Scan(Data(1000)); var file = (string)Register(support: true)["IntakeFileId"];
        const string form = """{"payorName":"Alon Corp","lines":[{"reference":"S 1","refDate":"2026-01-05","taxBase":600,"vat":72,"cwt":6},{"reference":"S2","taxBase":400,"cwt":4}]}""";
        db.Call<SaveSupportForm>(svc, ("IntakeFileId", file), ("DataJson", form)); Assert.Contains("already saved", db.Fails<SaveSupportForm>(svc, ("IntakeFileId", file), ("DataJson", form)));
        string Batch(params (string? Ref, decimal Amount)[] lines)
        {
            var b = db.Create(new("ewt_reconbatch") { ["ewt_year"] = 2026, ["ewt_quarter"] = 1 });
            foreach (var l in lines) db.Create(new("ewt_oracleline") { ["ewt_reconbatchid"] = new EntityReference("ewt_reconbatch", b), ["ewt_reference"] = l.Ref, ["ewt_amount"] = l.Amount, ["ewt_partner"] = "Alon" });
            return b.ToString();
        }
        Assert.Equal(1, db.Call<RunRecon>(tax, ("ReconBatchId", Batch(("s1", 6))))["Pending"]); // not paired yet
        db.Call<PairSupportForm>(tax, ("IntakeFileId", file), ("CertificateId", paid)); Assert.Contains("already paired", db.Fails<PairSupportForm>(tax, ("IntakeFileId", file), ("CertificateId", paid)));
        var batch = Batch(("s1", 6), ("S9", 5), (null, 1));
        var r = db.Call<RunRecon>(ar, ("ReconBatchId", batch)); Assert.Equal((1, 0, 1), ((int)r["Matched"], (int)r["AmountDifference"], (int)r["Pending"]));
        Assert.Equal(4, db.Rows("ewt_reconline").Count(x => ((EntityReference)x["ewt_reconbatchid"]).Id.ToString() == batch)); // S2 is reported as not in Oracle
        Assert.Contains("already reconciled", db.Fails<RunRecon>(ar, ("ReconBatchId", batch)));
    }

    [Fact] public void Large_quarter_reads_every_page()
    {
        db.PageSize = 7; for (var i = 1; i <= 40; i++) Finish(Scan(Data(i)));
        // One payor and ATC: a single DAT line, but every certificate stays on record.
        Assert.Equal(3, ((string)Sawt(tax)["Content"]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        var lines = db.Rows("ewt_sawtrunline").ToList(); Assert.Equal(40, lines.Select(l => ((EntityReference)l["ewt_certificateid"]).Id).Distinct().Count());
        Assert.Equal(820m, lines.Sum(l => (decimal)l["ewt_taxbase"])); Assert.All(lines, l => Assert.Equal(1, l["ewt_lineno"]));
    }

    [Fact] public void Date_rules_file_matches_the_built_in_rules()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory); while (!Directory.Exists(Path.Combine(dir!.FullName, "data"))) dir = dir.Parent;
        var file = File.ReadAllLines(Path.Combine(dir.FullName, "data", "date-rules.csv")).Skip(1).Select(l => l.Split(','))
            .Select(c => $"{c[1]},{c[2]},{c[3].Replace(" ", "").ToLower()},{c[4]},{c[5]}");
        Assert.Equal(QuarterRules.Default.Select(r => $"{r.From},{r.To},{r.Period.ToString().ToLower()},{r.Quarter},{r.YearOffset}"), file);
    }
}
