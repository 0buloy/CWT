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
    ParameterCollection Register(string? hash = null, bool support = false, string by = "tax", string url = "https://example.com/a.pdf") => db.Call<RegisterDocument>(svc,
        ("FileName", "a.pdf"), ("FileHash", hash ?? "H" + ++files), ("DocumentUrl", url), ("UploadedByEmail", by + "@example.com"), ("IsSupportForm", support));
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
        Assert.EndsWith("CSAWT,C1702Q,000111222,0000,03/2026,1000.00,10.00\r\n", (string)first["Content"]);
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
        Register("same"); var again = Register("SAME", url: "https://example.com/copy.pdf"); Assert.True((bool)again["IsDuplicate"]); Assert.Equal("", again["ControlNumber"]);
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
        Assert.Equal(42, ((string)Sawt(tax)["Content"]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact] public void Date_rules_file_matches_the_built_in_rules()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory); while (!Directory.Exists(Path.Combine(dir!.FullName, "data"))) dir = dir.Parent;
        var file = File.ReadAllLines(Path.Combine(dir.FullName, "data", "date-rules.csv")).Skip(1).Select(l => l.Split(','))
            .Select(c => $"{c[1]},{c[2]},{c[3].Replace(" ", "").ToLower()},{c[4]},{c[5]}");
        Assert.Equal(QuarterRules.Default.Select(r => $"{r.From},{r.To},{r.Period.ToString().ToLower()},{r.Quarter},{r.YearOffset}"), file);
    }

    // Shape of predictionOutput from an AI Builder document model.
    static string Cell(object? v, double? c = 0.97) => v == null ? """{"value":null}""" : c == null ? $$"""{"value":"{{v}}"}""" : FormattableString.Invariant($$"""{"text":"x","value":"{{v}}","confidence":{{c}},"@odata.type":"#x"}""");
    static string Prediction(string? drop = null, string from = "0 1 0 1 2 0 2 6", string total = "1,000.00", string extra = "", double? cells = 0.9, double low = 0.95)
    {
        var f = new Dictionary<string, string> { ["PeriodFrom"] = from, ["PeriodTo"] = "03/31/2026", ["PayeeTin"] = "000 111 222 00000", ["PayeeName"] = "Sample Stores Inc", ["PayeeAddress"] = "Unit 1", ["PayeeZip"] = "1 0 0 0",
            ["PayorTin"] = "900-100-200-00000", ["PayorName"] = "Alon Corp", ["PayorAddress"] = "x", ["PayorZip"] = "1100", ["PayorSignature"] = "signed", ["PayorSignatoryName"] = "A", ["PayorSignatoryTitle"] = "B", ["PayorSignatoryTin"] = "1",
            ["PayeeSignature"] = "signed", ["PayeeSignatoryName"] = "A", ["PayeeSignatoryTitle"] = "B", ["PayeeSignatoryTin"] = "1" };
        var labels = string.Join(",", f.Select(x => $"\"{x.Key}\":{(x.Key == drop ? Cell(null) : Cell(x.Value, x.Key == "PayeeAddress" ? low : 0.97))}"));
        return $$$"""{"@odata.type":"#expando","labels":{"@odata.type":"#expando",{{{labels}}} },"tables":{"IncomePayments":{"entries":[{"Nature":{{{Cell(Nature, cells)}}},"Atc":{{{Cell("wc 158", cells)}}},"Month1":{{{Cell("₱ 1,000.00", cells)}}},"Month2":{{{Cell("-", cells)}}},"Month3":{{{Cell(null)}}},"Total":{{{Cell(total, cells)}}},"TaxWithheld":{{{Cell("10.00", cells)}}} },{"Nature":{{{Cell(null)}}} },{"Nature":{{{Cell("Total")}}},"Total":{{{Cell("1,000.00")}}} }{{{extra}}}]} } }""";
    }
    string Read(string prediction, out string file)
    {
        var r = Register(); file = (string)r["IntakeFileId"]; db.Call<SaveReading>(svc, ("IntakeFileId", file), ("PredictionJson", prediction)); return (string)r["CertificateId"];
    }
    Entity Certificate(string id) => db.Row("ewt_certificate", id);

    [Fact] public void Reading_becomes_a_valid_certificate()
    {
        var id = Read(Prediction(), out var file); var c = Certificate(id);
        Assert.Equal(Stage.TaxApprover, StageOf(id)); Assert.DoesNotContain(db.Rows("ewt_validationresult"), r => !(bool)r["ewt_passed"]);
        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 3, 31), 1000m, 10m, 0.9m), (c["ewt_periodfrom"], c["ewt_periodto"], c["ewt_totalbase"], c["ewt_totaltax"], c["ewt_confidence"]));
        Assert.Equal("WC158", Assert.Single(db.Rows("ewt_incomeline"))["ewt_atc"]);
        Assert.Contains("already extracted", db.Fails<SaveReading>(svc, ("IntakeFileId", file), ("PredictionJson", Prediction())));
    }

    public static TheoryData<string, string> Doubtful => new()
    {
        { Prediction(drop: "PayorTin"), "PayorTin was not read" }, { Prediction(from: "13/45/2026"), "PeriodFrom is not a date" }, { Prediction(total: "1,0O0.00"), "Total was not read: 1,0O0.00" },
        { Prediction(low: 0.4), "" }, { Prediction(cells: 0.5), "" }, { """{"labels":{"PayorName":{"value":"A","confidence":0.9}}}""", "No income lines were read" }
    };
    [Theory, MemberData(nameof(Doubtful))] public void Doubtful_reading_waits_for_a_person(string prediction, string note)
    {
        var id = Read(prediction, out var file); Assert.Equal(Stage.NeedsReview, StageOf(id)); Assert.True((bool)Certificate(id)["ewt_lowconfidence"]);
        Assert.Contains(note, db.Row("ewt_intakefile", file).GetAttributeValue<string>("ewt_detail") ?? "");
    }

    // Shape of the answer from the Copilot Studio prompt, as seen in its editor.
    static string Answer(string total = "1000.00", string unsure = "[]", string signed = "true", string signTin = "900-000-001-00000") => $$"""
        {"PeriodFrom":"01012026","PeriodTo":"03312026","PayeeTin":"00011122200000","PayeeName":"Sample Stores Inc","PayeeAddress":"Unit 1","PayeeZip":"1000","PayorTin":"90010020000000","PayorName":"Alon Corp","PayorAddress":"x","PayorZip":"1100",
        "IncomePayments":[{"Nature":"{{Nature}}","Atc":"WC158","Month1":"1000.00","Month2":"","Month3":"","Total":"{{total}}","TaxWithheld":"10.00"}],
        "PayorSigned":true,"PayorSignatoryName":"A","PayorSignatoryTitle":"B","PayorSignatoryTin":"{{signTin}}","PayeeSigned":{{signed}},"PayeeSignatoryName":"A","PayeeSignatoryTitle":"B","PayeeSignatoryTin":"900000101","Unsure":{{unsure}}}
        """;
    [Theory, InlineData("[]", null), InlineData("""["PayorTin","PayeeZip"]""", "unsure about PayorTin, PayeeZip"), InlineData("""[{"item":"PayorTin"}]""", "unsure about PayorTin")]
    public void Prompt_answer_always_waits_for_a_person(string unsure, string? note)
    {
        var id = Read(Answer(unsure: unsure), out var file); var c = Certificate(id);
        Assert.Equal((Stage.NeedsReview, true, 0m), (StageOf(id), (bool)c["ewt_lowconfidence"], (decimal)c["ewt_confidence"]));
        Assert.DoesNotContain(db.Rows("ewt_validationresult"), r => !(bool)r["ewt_passed"]);
        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 3, 31), 1000m, 10m, true, true), (c["ewt_periodfrom"], c["ewt_periodto"], c["ewt_totalbase"], c["ewt_totaltax"], c["ewt_payorsigned"], c["ewt_payeesigned"]));
        var detail = db.Row("ewt_intakefile", file).GetAttributeValue<string>("ewt_detail") ?? ""; if (note == null) Assert.DoesNotContain("Please check", detail); else Assert.Contains(note, detail);
    }
    [Fact] public void Prompt_answer_with_gaps_names_them()
    {
        var id = Read(Answer(total: "", signed: "false"), out var file); Assert.False((bool)Certificate(id)["ewt_payeesigned"]);
        Assert.Contains("Total was not read", db.Row("ewt_intakefile", file).GetAttributeValue<string>("ewt_detail"));
    }

    [Theory, InlineData("900-000-001-00000", "90000000100000", false), InlineData("900 000 001 000", "900000001000", false), InlineData("9000000100000", "9000000100000", true), InlineData("90O-000-001", "90O000001", true)]
    public void A_tin_with_a_missed_digit_is_pointed_out(string read, string stored, bool noted)
    {
        var id = Read(Answer(signTin: read), out var file); Assert.Equal(stored, Certificate(id)["ewt_payorsigntin"]);
        Assert.Equal(noted, (db.Row("ewt_intakefile", file).GetAttributeValue<string>("ewt_detail") ?? "").Contains("PayorSignatoryTin is not a full TIN: " + read));
    }

    [Fact] public void Older_model_without_cell_confidence_is_accepted() => Assert.Equal(Stage.TaxApprover, StageOf(Read(Prediction(cells: null), out _)));

    [Theory, InlineData("not json"), InlineData("{}"), InlineData("null"), InlineData("""{"labels":{}}""")] public void Empty_reading_is_refused(string bad)
    { var f = (string)Register()["IntakeFileId"]; Assert.Contains("The AI reading", db.Fails<SaveReading>(svc, ("IntakeFileId", f), ("PredictionJson", bad))); }

    [Theory, InlineData("1,234.50", 1234.50), InlineData("₱1 234.5", 1234.5), InlineData("-", 0.0), InlineData("12.345", null), InlineData("1.234,50", null), InlineData("(5.00)", null), InlineData("", null)]
    public void Amounts(string text, double? expected) => Assert.Equal((decimal?)expected, Reading.ParseAmount(text));

    [Theory, InlineData("2026-01-31", 1, 31), InlineData("2026-01-31T00:00:00Z", 1, 31), InlineData("1/31/2026", 1, 31), InlineData("0 1 | 3 1 | 2 0 2 6", 1, 31), InlineData("31/01/2026", 0, 0), InlineData("0131 26", 0, 0), InlineData(null, 0, 0)]
    public void Dates(string? text, int month, int day) => Assert.Equal(month == 0 ? null : new DateTime(2026, month, day), Reading.ParseDate(text));

    [Theory, InlineData("0526-00001 support.pdf", "Paired"), InlineData("support.pdf", "Unpaired"), InlineData("0526-000012.pdf", "Unpaired"), InlineData("0526-00009.pdf", "Unpaired")]
    public void Support_form_pairs_by_file_name(string name, string expected)
    {
        var cert = Scan(Data());
        var r = db.Call<RegisterDocument>(svc, ("FileName", name), ("FileHash", "S"), ("DocumentUrl", "https://example.com/s"), ("UploadedByEmail", "tax@example.com"), ("IsSupportForm", true));
        var json = $$$"""{"labels":{"PayorName":{"value":"Alon Corp","confidence":0.9} },"tables":{"SupportLines":{"entries":[{"Reference":{{{Cell("SI-1")}}},"RefDate":{{{Cell("01/05/2026")}}},"TaxBase":{{{Cell("600.00")}}},"Vat":{{{Cell(null)}}},"Cwt":{{{Cell("6,00")}}} },{"Reference":{{{Cell("TOTAL")}}},"Cwt":{{{Cell("6.00")}}} }]} } }""";
        Assert.Equal(expected, db.Call<SaveReading>(svc, ("IntakeFileId", r["IntakeFileId"]), ("PredictionJson", json))["Result"]);
        var form = Assert.Single(db.Rows("ewt_supportform")); Assert.Equal(expected == "Paired" ? cert : null, form.GetAttributeValue<EntityReference>("ewt_certificateid")?.Id.ToString());
        Assert.Equal(new DateTime(2026, 1, 5), Assert.Single(db.Rows("ewt_supportline"))["ewt_refdate"]);
    }

    // Shape of the answer from the support form prompt.
    (string Detail, List<Entity> Lines, string File) ReadSupport(string lines, string totalCwt = "", string tin = "900-100-200-00000", string unsure = "[]")
    {
        var file = (string)Register(support: true)["IntakeFileId"];
        db.Call<SaveReading>(svc, ("IntakeFileId", file), ("PredictionJson", $$$"""{"PayorName":"Alon Corp","PayorTin":"{{{tin}}}","SupportLines":[{{{lines}}}],"TotalTaxBase":"","TotalVat":"","TotalCwt":"{{{totalCwt}}}","Unsure":{{{unsure}}}}"""));
        return (db.Row("ewt_intakefile", file).GetAttributeValue<string>("ewt_detail") ?? "", db.Rows("ewt_supportline").ToList(), file);
    }
    const string Good = """{"Reference":"SI-1","RefDate":"01052026","TaxBase":"600.00","Vat":"72.00","Cwt":"6.00"},{"Reference":"SI-2","RefDate":"01062026","TaxBase":"400.00","Vat":"48.00","Cwt":"4.00"}""";
    [Fact] public void Support_prompt_answer_is_stored()
    {
        var (detail, lines, _) = ReadSupport(Good, "10.00"); Assert.Equal("Support form with no matching 2307", detail);
        Assert.Equal([("SI-1", new DateTime(2026, 1, 5), 600m, 72m, 6m), ("SI-2", new DateTime(2026, 1, 6), 400m, 48m, 4m)], lines.Select(l => ((string)l["ewt_name"], (DateTime)l["ewt_refdate"], (decimal)l["ewt_taxbase"], (decimal)l["ewt_vat"], (decimal)l["ewt_cwt"])));
        Assert.Equal("90010020000000", Assert.Single(db.Rows("ewt_supportform"))["ewt_payortin"]);
    }
    [Theory, InlineData(Good, "11.00", "the lines add up to CWT 10.00, but the form's total is 11.00"), InlineData(Good, "1O.00", "TotalCwt was not read: 1O.00"),
     InlineData("""{"Reference":"","RefDate":"13452026","TaxBase":"5","Vat":"","Cwt":"1"}""", "1.00", "Line 1: Reference was not read; Line 1: RefDate is not a date: 13452026"), InlineData("""{"Reference":"SI-1","RefDate":"","TaxBase":"5","Vat":"","Cwt":""}""", "", "Line 1: Cwt was not read")]
    public void Support_form_problems_are_listed_and_survive_pairing(string lines, string total, string problem)
    {
        var cert = Scan(Data()); var (detail, _, file) = ReadSupport(lines, total); Assert.Contains("Please check: ", detail); Assert.Contains(problem, detail);
        db.Call<PairSupportForm>(tax, ("IntakeFileId", file), ("CertificateId", cert)); var after = (string)db.Row("ewt_intakefile", file)["ewt_detail"];
        Assert.StartsWith("Paired by hand. Please check: ", after); Assert.Contains(problem, after);
    }
    [Theory, InlineData("900-100-200-00000", false), InlineData("900-100-200-00001", false), InlineData("", false), InlineData("890-100-200-00000", true)]
    public void Support_form_of_another_payor_is_pointed_out(string tin, bool noted)
    {
        const string warning = "the payor TIN on the form is 89010020000000, but on the 2307 it is ";
        var cert = Scan(Data()); var (_, _, file) = ReadSupport(Good, "10.00", tin); db.Call<PairSupportForm>(tax, ("IntakeFileId", file), ("CertificateId", cert));
        var detail = (string)db.Row("ewt_intakefile", file)["ewt_detail"]; Assert.Equal(noted, detail.Contains(warning)); if (!noted) Assert.Equal("Paired by hand", detail);
        var number = (string)Certificate(cert)["ewt_name"];
        var other = db.Call<RegisterDocument>(svc, ("FileName", number + " support.pdf"), ("FileHash", "T"), ("DocumentUrl", "https://example.com/t"), ("UploadedByEmail", "tax@example.com"), ("IsSupportForm", true))["IntakeFileId"];
        db.Call<SaveSupportForm>(svc, ("IntakeFileId", other), ("DataJson", $$"""{"payorTin":"{{tin.Replace("-", "")}}","lines":[{"reference":"S1","cwt":1}]}"""), ("CertificateId", cert));
        Assert.Equal(noted, (db.Row("ewt_intakefile", (string)other).GetAttributeValue<string>("ewt_detail") ?? "").StartsWith("Please check: " + warning));
    }
    [Fact] public void Support_form_with_a_credit_memo()
    {
        var (detail, lines, _) = ReadSupport("""{"Reference":"SI-1","TaxBase":"600.00","Cwt":"6.00"},{"Reference":"CM-1","TaxBase":"(100.00)","Cwt":"-1.00"}""", "5.00");
        Assert.DoesNotContain("Please check", detail); Assert.Equal([6m, -1m], lines.Select(l => (decimal)l["ewt_cwt"]));
    }
    [Theory, InlineData("-", 0.0), InlineData("- 1,000.50", -1000.5), InlineData("(1,000.50)", -1000.5), InlineData("12", 12.0), InlineData("--5", null), InlineData("(x)", null), InlineData("", null)]
    public void Signed_amounts(string text, double? amount) => Assert.Equal((decimal?)amount, Reading.ParseSigned(text));

    [Fact] public void Failed_file_can_be_retried_with_its_number()
    {
        (string, object)[] fail = [("FileName", "a.pdf"), ("DocumentUrl", "https://example.com/a.pdf"), ("Detail", "AI Builder is out of credits"), ("IsSupportForm", false)];
        db.Call<ReportFailure>(svc, fail); db.Call<ReportFailure>(svc, fail); Assert.Single(db.Rows("ewt_intakefile"));
        var first = Register("h1"); Assert.Single(db.Rows("ewt_intakefile")); // the early failure row is reused
        db.Call<ReportFailure>(svc, fail); Assert.Equal((int)IntakeStatus.Failed, db.Row("ewt_intakefile", (string)first["IntakeFileId"]).GetAttributeValue<OptionSetValue>("ewt_status").Value - 256030000);
        var again = Register("h1"); Assert.Equal((first["CertificateId"], first["ControlNumber"], (object)false), (again["CertificateId"], again["ControlNumber"], again["IsDuplicate"]));
        db.Call<SaveReading>(svc, ("IntakeFileId", again["IntakeFileId"]), ("PredictionJson", Prediction()));
        db.Call<ReportFailure>(svc, fail); Assert.Equal((int)IntakeStatus.Ready, Assert.Single(db.Rows("ewt_intakefile")).GetAttributeValue<OptionSetValue>("ewt_status").Value - 256030000); // a late failure does not undo it
        Assert.True((bool)Register("h1")["IsDuplicate"]);
    }

    [Fact] public void Hash_and_service_only()
    {
        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", db.Call<GetFileHash>(svc, ("Content", Convert.ToBase64String("abc"u8.ToArray())))["Hash"]);
        Assert.Contains("could not be read", db.Fails<GetFileHash>(svc, ("Content", "***")));
        foreach (var u in new[] { nobody, tax, admin }) { Assert.Contains("service account", db.Fails<GetFileHash>(u)); Assert.Contains("service account", db.Fails<SaveReading>(u)); Assert.Contains("service account", db.Fails<ReportFailure>(u)); }
    }
}
