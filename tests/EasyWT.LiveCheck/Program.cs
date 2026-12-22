using EasyWT.Plugins;
// Loads reference data and checks the EasyWT actions in a real DEVELOPMENT environment.
//   dotnet run -- <environment url> <token cache file> [login|seed|check]
// All data is made up. "check" gives the signed-in user every EasyWT role in that environment.
using System.Globalization;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Identity.Client;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

var url = args[0].TrimEnd('/'); var cache = args[1]; var step = args[2];
// Microsoft's public sample client for Dataverse.
var app = PublicClientApplicationBuilder.Create("51f81489-12ee-4a9e-aaae-a2591f45987d").WithAuthority("https://login.microsoftonline.com/organizations").Build();
app.UserTokenCache.SetBeforeAccess(a => { if (File.Exists(cache)) a.TokenCache.DeserializeMsalV3(File.ReadAllBytes(cache)); });
app.UserTokenCache.SetAfterAccess(a =>
{
    if (!a.HasStateChanged) return;
    using (var f = new FileStream(cache, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite })) f.Write(a.TokenCache.SerializeMsalV3());
});
string[] scopes = [url + "/user_impersonation"];
if (step == "login")
{
    var r = await app.AcquireTokenWithDeviceCode(scopes, c => { Console.WriteLine(c.Message); return Task.CompletedTask; }).ExecuteAsync();
    Console.WriteLine("Signed in as " + r.Account.Username); return 0;
}
var account = (await app.GetAccountsAsync()).First();
using var db = new ServiceClient(new Uri(url), async _ => (await app.AcquireTokenSilent(scopes, account).ExecuteAsync()).AccessToken, true);
if (!db.IsReady) { Console.WriteLine(db.LastError); return 1; }
var type = ((RetrieveCurrentOrganizationResponse)db.Execute(new RetrieveCurrentOrganizationRequest())).Detail.OrganizationType;
Console.WriteLine($"{db.ConnectedOrgFriendlyName} ({type})");
if (type == Microsoft.Xrm.Sdk.Organization.OrganizationType.Customer) { Console.WriteLine("This is a production environment. Stopped."); return 1; }

var root = new DirectoryInfo(System.AppContext.BaseDirectory); while (!Directory.Exists(Path.Combine(root!.FullName, "data"))) root = root.Parent;
List<Entity> Find(string table, params (string, object)[] eq)
{
    var q = new QueryExpression(table) { ColumnSet = new(true) }; foreach (var (c, v) in eq) q.Criteria.AddCondition(c, ConditionOperator.Equal, v); return [.. db.RetrieveMultiple(q).Entities];
}
return step == "seed" ? Seed() : Check();

int Seed()
{
    int Load(string file, string table, Func<string[], Entity> map)
    {
        var n = 0;
        foreach (var line in File.ReadLines(Path.Combine(root.FullName, "data", file)).Skip(1).Where(l => l.Length > 0))
        {
            var e = map(Csv(line)); if (Find(table, ("ewt_name", e["ewt_name"])).Count > 0) continue;
            db.Create(e); n++;
        }
        Console.WriteLine($"{table}: {n} added, {Find(table).Count} in total"); return n;
    }
    static string[] Csv(string l) => [.. System.Text.RegularExpressions.Regex.Matches(l, "(?:^|,)(?:\"([^\"]*)\"|([^,]*))").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)];
    int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);
    Load("companies.sample.csv", "ewt_legalentity", c => new("ewt_legalentity") { ["ewt_name"] = c[0], ["ewt_tin"] = c[1], ["ewt_registeredname"] = c[2], ["ewt_rdocode"] = c[3] });
    Load("branches.sample.csv", "ewt_branch", c => new("ewt_branch") { ["ewt_name"] = c[0], ["ewt_legalentityid"] = Find("ewt_legalentity", ("ewt_name", c[1]))[0].ToEntityReference(), ["ewt_tin"] = c[2], ["ewt_address"] = c[3], ["ewt_zip"] = c[4] });
    Load("payors.sample.csv", "ewt_payor", c => new("ewt_payor") { ["ewt_name"] = c[0], ["ewt_tin"] = c[1], ["ewt_address"] = c[2], ["ewt_zip"] = c[3], ["ewt_email"] = c[4] });
    Load("atc-codes.sample.csv", "ewt_atccode", c => new("ewt_atccode") { ["ewt_name"] = c[0], ["ewt_nature"] = c[1], ["ewt_ratepercent"] = decimal.Parse(c[2], CultureInfo.InvariantCulture) });
    Load("date-rules.csv", "ewt_daterule", c => new("ewt_daterule") { ["ewt_name"] = c[0], ["ewt_fromday"] = I(c[1]), ["ewt_untilday"] = I(c[2]), ["ewt_period"] = new OptionSetValue(256030000 + Array.IndexOf(["Any", "Current year", "Earlier year"], c[3])), ["ewt_quarter"] = I(c[4]), ["ewt_yearoffset"] = I(c[5]) });
    Load("settings.csv", "ewt_setting", c => new("ewt_setting") { ["ewt_name"] = c[0], ["ewt_value"] = c[1], ["ewt_description"] = c[2] });
    return 0;
}

int Check()
{
    var failed = 0; var run = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
    void Say(string name, bool ok, object? got = null) { if (!ok) failed++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(ok ? "" : "  got: " + got)}"); }
    ParameterCollection Call(string api, params (string, object)[] p) { var r = new OrganizationRequest(api); foreach (var (k, v) in p) r[k] = v; return db.Execute(r).Results; }
    void Refused(string name, string expected, string api, params (string, object)[] p)
    { try { Call(api, p); Say(name, false, "it was allowed"); } catch (Exception e) { Say(name, e.Message.Contains(expected), e.Message); } }

    var me = ((WhoAmIResponse)db.Execute(new WhoAmIRequest())).UserId;
    var email = db.Retrieve("systemuser", me, new("internalemailaddress")).GetAttributeValue<string>("internalemailaddress");
    (string, object)[] File(string hash, bool support = false) => [("FileName", $"live-check-{hash}.pdf"), ("FileHash", $"{run}-{hash}"), ("DocumentUrl", "https://example.com/live-check.pdf"), ("UploadedByEmail", email), ("IsSupportForm", support)];
    var mine = Find("systemuserroles", ("systemuserid", me)).Select(r => r.GetAttributeValue<Guid>("roleid")).ToHashSet();
    var roles = Enumerable.Range(1, 8).Select(i => new Guid($"e3a10000-0000-4000-8000-{i:D12}")).ToList();
    if (!roles.Any(mine.Contains)) Refused("System Administrator without an EasyWT role is refused", "service account", "ewt_RegisterDocument", File("x"));
    foreach (var r in roles.Where(r => !mine.Contains(r))) db.Associate("systemuser", me, new("systemuserroles_association"), [new("role", r)]);

    // Amounts change per run, so repeated runs do not count as duplicates.
    var amount = 1000 + decimal.Parse(run[^6..], CultureInfo.InvariantCulture); var year = DateTime.UtcNow.AddHours(8).Year;
    var nature = Find("ewt_atccode", ("ewt_name", "WC158"))[0].GetAttributeValue<string>("ewt_nature");
    string Data(decimal total, decimal? tax = null) => FormattableString.Invariant($$"""
        {"periodFrom":"{{year}}-10-01","periodTo":"{{year}}-12-31","payeeTin":"000-111-222-00000","payeeName":"Sample Stores, Inc.","payeeAddress":"Unit 1, Sample Tower, Sample City","payeeZip":"1000",
         "payorTin":"900-100-200-00000","payorName":"Sample Payor Corp","payorAddress":"1 Example Street","payorZip":"1100","confidence":0.95,
         "payorSignatory":{"signed":true,"name":"A Sample","title":"Manager","tin":"900-000-000-00000"},"payeeSignatory":{"signed":true,"name":"B Sample","title":"Manager","tin":"900-000-001-00000"},
         "lines":[{"nature":"{{nature}}","atc":"WC158","month1":{{total}},"month2":null,"month3":null,"total":{{total}},"taxWithheld":{{tax ?? total / 100}}}]}
        """);
    Entity Cert(string id) => db.Retrieve("ewt_certificate", Guid.Parse(id), new(true));
    string Scan(string hash, string data, out ParameterCollection r) { var id = (string)Call("ewt_RegisterDocument", File(hash))["CertificateId"]; r = Call("ewt_SaveExtraction", ("CertificateId", id), ("DataJson", data)); return id; }

    var good = Scan("a", Data(amount), out var a); Say("Valid certificate goes to the Tax Approver", a["Stage"] is "TaxApprover" && a["Validation"] is "Valid", $"{a["Stage"]} {a["Validation"]}");
    foreach (var f in Find("ewt_validationresult", ("ewt_certificateid", Guid.Parse(good))).Where(f => !f.GetAttributeValue<bool>("ewt_passed"))) Console.WriteLine($"      failed check: {f["ewt_name"]}: {f["ewt_message"]}");
    var bad = Scan("b", Data(amount + 1, 1), out var b); Say("Wrong tax goes to Needs review", b["Stage"] is "NeedsReview", b["Stage"]);
    var numbers = new[] { good, bad }.Select(i => (string)Cert(i)["ewt_name"]).ToList();
    Say("Control numbers follow each other: " + string.Join(", ", numbers), int.Parse(numbers[1][5..]) == int.Parse(numbers[0][5..]) + 1);
    Say("Same file is a duplicate", Call("ewt_RegisterDocument", File("a"))["IsDuplicate"] is true);
    Refused("Uploader cannot approve", "someone else", "ewt_Approve", ("CertificateIds", good));
    var c = Call("ewt_SaveCorrection", ("CertificateId", bad), ("DataJson", Data(amount + 1)), ("Submit", true)); Say("Correction is saved and submitted", c["Stage"] is "TaxApprover" && c["Validation"] is "Valid", c["Stage"]);
    Refused("Uploader cannot bulk approve", "someone else", "ewt_Approve", ("CertificateIds", $"{good},{bad}"));
    var third = Scan("c", Data(amount), out var d); Say("Same content is a duplicate", d["Validation"] is "Invalid", d["Validation"]);
    Say("Return to AR/AP", Call("ewt_ReturnToArAp", ("CertificateId", third), ("Reason", "Live check"))["Stage"] is "WithArAp");
    Say("Send back to Tax User", Call("ewt_SendToTaxUser", ("CertificateId", third), ("Reason", "Live check"))["Stage"] is "NeedsReview");
    Say("History has every step", Find("ewt_approvalhistory", ("ewt_certificateid", Guid.Parse(third))).Count == 3);
    try { db.Delete("ewt_certificate", Guid.Parse(good)); Say("A certificate with history cannot be deleted", false, "deleted"); } catch { Say("A certificate with history cannot be deleted", true); }

    // The same raw shape AI Builder returns, so everything after the model is exercised.
    string V(string v) => $$"""{"value":"{{v}}","confidence":0.96}""";
    var fields = new Dictionary<string, string> { ["PeriodFrom"] = $"10/01/{year}", ["PeriodTo"] = $"12/31/{year}", ["PayeeTin"] = "000-111-222-00000", ["PayeeName"] = "Sample Stores, Inc.", ["PayeeAddress"] = "Unit 1, Sample Tower, Sample City", ["PayeeZip"] = "1000", ["PayorTin"] = "900-100-200-00000", ["PayorName"] = "Sample Payor Corp", ["PayorAddress"] = "1 Example Street", ["PayorZip"] = "1100",
        ["PayorSignature"] = "signed", ["PayorSignatoryName"] = "A Sample", ["PayorSignatoryTitle"] = "Manager", ["PayorSignatoryTin"] = "900-000-000-00000", ["PayeeSignature"] = "signed", ["PayeeSignatoryName"] = "B Sample", ["PayeeSignatoryTitle"] = "Manager", ["PayeeSignatoryTin"] = "900-000-001-00000" };
    string N(decimal d) => V(d.ToString("N2", CultureInfo.InvariantCulture)); var next = amount + 100;
    var prediction = "{\"labels\":{" + string.Join(",", fields.Select(f => $"\"{f.Key}\":{V(f.Value)}")) + "},\"tables\":{\"IncomePayments\":{\"entries\":[{\"Nature\":" + V(nature) + ",\"Atc\":" + V("WC158") + ",\"Month1\":" + N(next) + ",\"Total\":" + N(next) + ",\"TaxWithheld\":" + N(next / 100) + "}]}}}";
    var hash = (string)Call("ewt_GetFileHash", ("Content", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(run))))["Hash"]; Say("File hash", hash.Length == 64, hash);
    var fileE = File("e"); fileE[1] = ("FileHash", hash); fileE[2] = ("DocumentUrl", "https://example.com/" + run);
    (string, object)[] fail = [fileE[0], fileE[2], ("Detail", "Live check"), ("IsSupportForm", false)];
    var e1 = Call("ewt_RegisterDocument", fileE); Call("ewt_ReportFailure", fail); var e2 = Call("ewt_RegisterDocument", fileE);
    Say("A failed file keeps its number when retried", e1["ControlNumber"].Equals(e2["ControlNumber"]) && e2["IsDuplicate"] is false, e2["ControlNumber"]);
    var read = Call("ewt_SaveReading", ("IntakeFileId", e2["IntakeFileId"]), ("PredictionJson", prediction))["Result"]; Say("AI reading becomes a valid certificate", read is "TaxApprover", read);

    var file = (string)Call("ewt_RegisterDocument", File("s", true))["IntakeFileId"]; var reference = "LC" + run;
    Call("ewt_SaveSupportForm", ("IntakeFileId", file), ("DataJson", FormattableString.Invariant($$"""{"payorName":"Sample Payor Corp","lines":[{"reference":"{{reference}}","refDate":"{{year}}-10-05","taxBase":{{amount}},"vat":0,"cwt":{{amount / 100}}}]}""")));
    Call("ewt_PairSupportForm", ("IntakeFileId", file), ("CertificateId", good));
    var batch = db.Create(new("ewt_reconbatch") { ["ewt_name"] = "Live check " + run, ["ewt_year"] = year, ["ewt_quarter"] = 4 });
    foreach (var (r, v) in new[] { (reference, amount / 100), ("LCX" + run, 5m) }) db.Create(new("ewt_oracleline") { ["ewt_name"] = r, ["ewt_reconbatchid"] = new EntityReference("ewt_reconbatch", batch), ["ewt_reference"] = r, ["ewt_partner"] = "Sample Payor Corp", ["ewt_amount"] = v });
    var rec = Call("ewt_RunRecon", ("ReconBatchId", batch.ToString())); Say("Recon finds one match and one pending", rec["Matched"] is 1 && rec["Pending"] is 1, $"{rec["Matched"]} {rec["Pending"]}");

    var access = (string)Call("ewt_GetMyAccess")["Roles"]; Say("Access lists the caller's roles", access.Contains("TaxUser") && access.Contains("Approver3"), access);
    var dash = System.Text.Json.JsonDocument.Parse((string)Call("ewt_GetDashboard", ("Year", year))["Json"]).RootElement;
    Say("Dashboard counts this year", dash.GetProperty("loaded").GetInt32() == Find("ewt_certificate").Count(c => ((DateTime)c["ewt_scandate"]).Year == year), dash.GetProperty("loaded"));
    var xlsx = Workbook.Write("S", ["Transaction Number", "Trading Partner", "NET CWT Amount"], [[run + "-X", "Sample Payor Corp", 12.5m], [null, null, 12.5m]]);
    var oracle = Call("ewt_ImportOracleReport", ("FileName", run + ".xlsx"), ("Content", Convert.ToBase64String(xlsx)), ("Year", year), ("Quarter", 4)); Say("Oracle Excel report is imported", oracle["Pending"] is 1, oracle["Pending"]);
    var export = Call("ewt_ExportReport", ("Report", "recon"), ("OptionsJson", $"{{\"batchId\":\"{oracle["ReconBatchId"]}\"}}")); var cells = Workbook.Read(Convert.FromBase64String((string)export["Content"]))[0];
    Say("Recon is exported to Excel", cells.Any(r => r.Contains("Pending 2307")) && cells.Count - 1 == (int)export["RowCount"], export["FileName"]);
    var custom = Call("ewt_ExportReport", ("Report", "custom"), ("OptionsJson", $"{{\"from\":\"{year}-01-01\",\"to\":\"{year}-12-31\",\"dateColumn\":\"a1Date\",\"columns\":[\"controlNumber\"]}}")); Say("Customized report by approval date", custom["RowCount"] is 0, custom["RowCount"]);
    var mails = (string)Call("ewt_GetDailySummary")["Json"]; Say("Daily summary can be read", mails.StartsWith("["), mails.Length);

    // One person cannot approve at three levels, so an administrator sets the stage here only to exercise the SAWT writer, then puts it back.
    var company = Find("ewt_legalentity", ("ewt_name", "Sample Stores"))[0]; var stage = Cert(good)["ewt_stage"]; string sawt = "";
    db.Update(new("ewt_certificate", Guid.Parse(good)) { ["ewt_stage"] = new OptionSetValue(256030005) });
    try
    {
        var s = Call("ewt_GenerateSawt", ("LegalEntityId", company.Id.ToString()), ("Year", year), ("Quarter", 4)); sawt = (string)s["SawtRunId"]; var text = (string)s["Content"];
        Say("SAWT file " + s["FileName"], text.StartsWith("HSAWT") && text.Contains("CSAWT") && text.Contains((amount / 100).ToString("0.00", CultureInfo.InvariantCulture)), text);
    }
    catch (Exception e) { Say("SAWT file", false, e.Message); }
    finally
    {
        db.Update(new("ewt_certificate", Guid.Parse(good)) { ["ewt_stage"] = stage });
        if (sawt != "") { foreach (var l in Find("ewt_sawtrunline", ("ewt_sawtrunid", Guid.Parse(sawt)))) db.Delete(l.LogicalName, l.Id); db.Delete("ewt_sawtrun", Guid.Parse(sawt)); }
    }
    Console.WriteLine(failed == 0 ? "All live checks passed" : $"{failed} failed"); return failed == 0 ? 0 : 1;
}
