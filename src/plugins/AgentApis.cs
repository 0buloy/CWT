using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;

namespace EasyWT.Plugins
{
    [DataContract] public sealed class FoundJson
    {
        [DataMember(Name = "count", Order = 0)] public int Count; [DataMember(Name = "taxWithheld", Order = 1)] public decimal TaxWithheld; [DataMember(Name = "searched", Order = 2)] public string Searched = "";
        [DataMember(Name = "shown", Order = 3)] public List<FoundRow> Shown = new List<FoundRow>();
    }
    [DataContract] public sealed class FoundRow
    {
        [DataMember(Name = "controlNumber", Order = 0)] public string ControlNumber = ""; [DataMember(Name = "payor", Order = 1)] public string Payor = ""; [DataMember(Name = "status", Order = 2)] public string Status = "";
        [DataMember(Name = "validation", Order = 3)] public string Validation = ""; [DataMember(Name = "scanned", Order = 4)] public string Scanned = ""; [DataMember(Name = "taxWithheld", Order = 5)] public decimal TaxWithheld;
    }

    /// <summary>ewt_FindCertificates: read-only search for the assistant. TINs, addresses and signatories are never returned.</summary>
    public sealed class FindCertificates : ApiPlugin
    {
        internal const int Most = 20;
        internal static readonly Dictionary<string, Stage> Names = new Dictionary<string, Stage>(StringComparer.OrdinalIgnoreCase)
        {
            ["Extracting"] = Stage.Extracting, ["Needs review"] = Stage.NeedsReview, ["Tax Approver"] = Stage.TaxApprover, ["Tax Sr. Manager"] = Stage.TaxSeniorManager,
            ["Controller"] = Stage.Controller, ["Completed"] = Stage.Completed, ["With AR/AP"] = Stage.WithArAp
        };

        protected override void Run(Call call)
        {
            call.Caller.RequireMember();
            var search = call.Text("Search")?.Trim() ?? ""; var status = call.Text("Status")?.Trim() ?? ""; var result = call.Text("Validation")?.Trim() ?? "";
            var stages = Stages(status, call.Caller);
            ValidationStatus? validation = null;
            if (result.Length > 0) validation = new[] { ValidationStatus.Valid, ValidationStatus.Provisional, ValidationStatus.Invalid }.Where(v => v.ToString().Equals(result, StringComparison.OrdinalIgnoreCase)).Select(v => (ValidationStatus?)v).FirstOrDefault()
                ?? throw new RuleException("Validation must be Valid, Provisional or Invalid.");
            var columns = new[] { "ewt_name", "ewt_payorname", "ewt_stage", "ewt_validation", "ewt_rejected", "ewt_scandate", "ewt_totaltax" };
            var hasDates = !string.IsNullOrWhiteSpace(call.Text("From")) || !string.IsNullOrWhiteSpace(call.Text("To"));

            string searched;
            var rows = search.Length > 0 ? call.Db.All("ewt_certificate", columns, ("ewt_name", search)) : new List<Entity>();
            if (rows.Count > 0) searched = "control number " + search;
            else if (stages != null && !hasDates && !stages.Contains(Stage.Completed))
            {
                // What is waiting counts whatever its age.
                rows = call.Db.AllIn("ewt_certificate", columns, "ewt_stage", stages.Select(s => EntityText.Choice(s).Value)); searched = "all scan dates";
            }
            else
            {
                var today = ManilaDate.FromUtc(call.Now).Date;
                var to = Day(call.Text("To"), "To") ?? today; var from = Day(call.Text("From"), "From") ?? to.AddYears(-1).AddDays(1);
                if (from > to) throw new RuleException("The From date is after the To date.");
                if (to >= from.AddYears(1)) throw new RuleException("Choose a period of one year or less.");
                rows = call.Db.Between("ewt_certificate", columns, "ewt_scandate", from, to.AddDays(1)); searched = $"scanned {Text(from)} to {Text(to)}";
            }
            var found = rows.Where(c => (stages == null || stages.Contains(c.Choice<Stage>("ewt_stage"))) && (validation == null || c.Choice<Stage>("ewt_stage") != Stage.Extracting && c.Choice<ValidationStatus>("ewt_validation") == validation)
                    && (search.Length == 0 || Has(c.Read<string>("ewt_name"), search) || Has(c.Read<string>("ewt_payorname"), search)))
                .OrderBy(c => c.Read<DateTime>("ewt_scandate")).ThenBy(c => c.Read<string>("ewt_name"), StringComparer.Ordinal).ToList();
            call.Return("Json", Json.Write(new FoundJson
            {
                Count = found.Count, TaxWithheld = Money(found.Sum(c => c.Read<decimal>("ewt_totaltax"))), Searched = searched + (found.Count > Most ? $"; only the oldest {Most} are shown" : ""),
                Shown = found.Take(Most).Select(c => new FoundRow
                {
                    ControlNumber = c.Read<string>("ewt_name"), Payor = c.Read<string>("ewt_payorname") ?? "", Status = ExportReport.Status(c), Validation = c.Choice<Stage>("ewt_stage") == Stage.Extracting ? "" : c.Choice<ValidationStatus>("ewt_validation").ToString(),
                    Scanned = Text(c.Read<DateTime>("ewt_scandate")), TaxWithheld = Money(c.Read<decimal>("ewt_totaltax"))
                }).ToList()
            }));
        }

        /// <summary>Null means every stage. "Mine" is the same list as the daily summary email.</summary>
        private static HashSet<Stage>? Stages(string status, Caller caller)
        {
            if (status.Length == 0) return null;
            if (Names.TryGetValue(status, out var one)) return new HashSet<Stage> { one };
            if (!status.Equals("Mine", StringComparison.OrdinalIgnoreCase)) throw new RuleException("Status must be Mine, " + string.Join(", ", Names.Keys) + ".");
            return new HashSet<Stage>(GetDailySummary.Queues.Where(q => caller.Actor.Roles.Contains(q.Role)).Select(q => q.Stage));
        }
        private static DateTime? Day(string? text, string name) => string.IsNullOrWhiteSpace(text) ? (DateTime?)null : Json.Date(text!.Trim()) ?? throw new RuleException($"{name} must be a date like 2026-01-31.");
        private static bool Has(string? text, string part) => text != null && text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        /// <summary>Dataverse returns ten decimals.</summary>
        internal static decimal Money(decimal d) => Math.Round(d, 2);
        internal static string Text(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    [DataContract] public sealed class ExplainedJson
    {
        [DataMember(Name = "controlNumber", Order = 0)] public string ControlNumber = ""; [DataMember(Name = "payor", Order = 1)] public string Payor = ""; [DataMember(Name = "status", Order = 2)] public string Status = "";
        [DataMember(Name = "nextStep", Order = 3)] public string NextStep = ""; [DataMember(Name = "yourApproval", Order = 4)] public string YourApproval = ""; [DataMember(Name = "validation", Order = 5)] public string Validation = "";
        [DataMember(Name = "scanned", Order = 6)] public string Scanned = ""; [DataMember(Name = "period", Order = 7)] public string Period = ""; [DataMember(Name = "sawtQuarter", Order = 8)] public string SawtQuarter = "";
        [DataMember(Name = "taxBase", Order = 9)] public decimal TaxBase; [DataMember(Name = "taxWithheld", Order = 10)] public decimal TaxWithheld;
        [DataMember(Name = "supportForms", Order = 11)] public int SupportForms; [DataMember(Name = "checksPassed", Order = 12)] public int ChecksPassed;
        [DataMember(Name = "failedChecks", Order = 13)] public List<FailedCheck> FailedChecks = new List<FailedCheck>(); [DataMember(Name = "history", Order = 14)] public List<HistoryRow> History = new List<HistoryRow>();
    }
    [DataContract] public sealed class FailedCheck { [DataMember(Name = "check", Order = 0)] public string Check = ""; [DataMember(Name = "makesIt", Order = 1)] public string MakesIt = ""; [DataMember(Name = "howToFix", Order = 2)] public string HowToFix = ""; }
    [DataContract] public sealed class HistoryRow { [DataMember(Name = "on", Order = 0)] public string On = ""; [DataMember(Name = "action", Order = 1)] public string Action = ""; [DataMember(Name = "atStage", Order = 2)] public string AtStage = ""; [DataMember(Name = "reason", Order = 3)] public string Reason = ""; }

    /// <summary>ewt_ExplainCertificate: where one certificate is, why checks failed and what to do next. It changes nothing.</summary>
    public sealed class ExplainCertificate : ApiPlugin
    {
        private const string Compare = "Compare with the scan and correct it on the Review screen. ";
        internal static readonly IReadOnlyDictionary<string, string> Fixes = new Dictionary<string, string>
        {
            ["Period"] = "Compare the period on the scan with the SAWT quarter. Correct it if it was read wrongly. If the scan is right, the certificate belongs to another year: ask the Tax team before returning it to AR/AP.",
            ["PayeeTin"] = Compare + "If the scan shows another TIN, the customer must issue a corrected 2307.",
            ["PayeeName"] = Compare + "If the scan shows another name, the approver decides, with a reason.",
            ["PayeeAddress"] = Compare + "The address must be the one registered for the branch TIN.",
            ["PayeeZip"] = Compare + "The ZIP code must be the one registered for the branch TIN.",
            ["PayorTin"] = Compare + "If the scan is right, ask an Admin to add the customer to Payors.",
            ["PayorName"] = Compare + "If the scan is right, ask an Admin to check the registered name in Payors.",
            ["PayorAddress"] = "Fill it in from the scan. If the scan has none, the approver decides, with a reason.",
            ["PayorZip"] = "Fill it in from the scan. If the scan has none, the approver decides, with a reason.",
            ["Lines"] = "Add the income payment from Part III of the scan.",
            ["Atc"] = Compare + "If the scan is right, ask an Admin to check the ATC codes list.",
            ["Nature"] = Compare + "The income payment text must belong to the ATC code used.",
            ["Months"] = "Enter the monthly amounts from the scan. At least one is needed and none may be negative.",
            ["Total"] = Compare + "If the scan itself adds up wrongly, return it to AR/AP so the customer can issue a corrected 2307.",
            ["Tax"] = Compare + "The tax must equal the total times the ATC rate. If the scan itself is wrong, return it to AR/AP so the customer can issue a corrected 2307.",
            ["PayorSignatory"] = "Check the signature block on the scan and fill in what was missed. If the scan is unsigned, the approver decides, with a reason.",
            ["PayeeSignatory"] = "Check the signature block on the scan and fill in what was missed. If the scan is unsigned, the approver decides, with a reason.",
            ["Company"] = "The payee TIN is not one of our companies. " + Compare + "If the scan is right, ask an Admin to check Companies.",
            ["Duplicate"] = "Open both certificates. If they are the same 2307, return this one to AR/AP. If not, correct the field that was read wrongly."
        };

        protected override void Run(Call call)
        {
            call.Caller.RequireMember();
            var number = call.Required("ControlNumber");
            var c = call.Db.All("ewt_certificate", null, ("ewt_name", number)).FirstOrDefault() ?? throw new RuleException("No certificate has this control number.");
            var state = Certificates.State(call.Db, c);
            var checks = state.Stage == Stage.Extracting ? new List<Entity>() : call.Db.All("ewt_validationresult", null, ("ewt_certificateid", c.Id)).OrderBy(r => r.Read<int>("ewt_lineno")).ToList();
            var from = c.GetAttributeValue<DateTime?>("ewt_periodfrom"); var to = c.GetAttributeValue<DateTime?>("ewt_periodto");
            call.Return("Json", Json.Write(new ExplainedJson
            {
                ControlNumber = state.ControlNumber, Payor = c.Read<string>("ewt_payorname") ?? "", Status = ExportReport.Status(c), NextStep = Next(state), YourApproval = Approvals.WhyNot(state, call.Caller.Actor) ?? "You can decide on this in EasyWT.",
                Validation = state.Stage == Stage.Extracting ? "" : state.Validation.ToString(), Scanned = FindCertificates.Text(c.Read<DateTime>("ewt_scandate")),
                Period = from is DateTime f && to is DateTime t ? $"{FindCertificates.Text(f)} to {FindCertificates.Text(t)}" : "", SawtQuarter = c.GetAttributeValue<int?>("ewt_sawtquarter") is int q ? $"Q{q} {c.Read<int>("ewt_sawtyear")}" : "",
                TaxBase = FindCertificates.Money(c.Read<decimal>("ewt_totalbase")), TaxWithheld = FindCertificates.Money(c.Read<decimal>("ewt_totaltax")), SupportForms = call.Db.All("ewt_supportform", new[] { "ewt_name" }, ("ewt_certificateid", c.Id)).Count,
                ChecksPassed = checks.Count(r => r.Read<bool>("ewt_passed")),
                FailedChecks = checks.Where(r => !r.Read<bool>("ewt_passed")).Select(r => new FailedCheck { Check = r.Read<string>("ewt_message") ?? "", MakesIt = r.Choice<ValidationStatus>("ewt_iffailed").ToString(), HowToFix = Fixes.TryGetValue(r.Read<string>("ewt_name") ?? "", out var x) ? x : "" }).ToList(),
                History = state.History.Select(h => new HistoryRow { On = FindCertificates.Text(ManilaDate.FromUtc(h.On)), Action = Actions[h.Action], AtStage = FindCertificates.Names.First(n => n.Value == h.From).Key, Reason = h.Reason ?? "" }).ToList()
            }));
        }

        private static readonly Dictionary<ActionType, string> Actions = new Dictionary<ActionType, string>
        {
            [ActionType.Extracted] = "Read", [ActionType.Edited] = "Edited", [ActionType.Submitted] = "Submitted", [ActionType.Approved] = "Approved", [ActionType.Rejected] = "Rejected",
            [ActionType.ReturnedToArAp] = "Returned to AR/AP", [ActionType.SentToTaxUser] = "Sent to Tax User"
        };
        private static string Next(CertificateState c)
        {
            switch (c.Stage)
            {
                case Stage.Extracting: return "EasyWT is still reading the scan.";
                case Stage.NeedsReview: return c.Validation == ValidationStatus.Invalid ? "A Tax User corrects it on the Review screen, or returns it to AR/AP. It cannot be submitted while it is Invalid." : "A Tax User checks it on the Review screen and submits it, or returns it to AR/AP.";
                case Stage.WithArAp: return "AR/AP asks the customer for a corrected 2307, or sends it to the Tax User.";
                case Stage.Completed: return "Nothing. It is approved at all three levels and can go into the SAWT.";
                default: return $"The {FindCertificates.Names.First(n => n.Value == c.Stage).Key} approves or rejects it" + (c.Validation == ValidationStatus.Provisional ? ". It is Provisional, so approving needs a reason." : ".");
            }
        }
    }
}
