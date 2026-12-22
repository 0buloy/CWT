using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;

namespace EasyWT.Plugins
{
    /// <summary>ewt_GetMyAccess: lets the app show only the buttons a person can use. The actions still check every call.</summary>
    public sealed class GetMyAccess : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Return("Roles", string.Join(",", call.Caller.Actor.Roles.Distinct().OrderBy(r => r)));
            call.Return("UserId", call.Caller.UserId.ToString());
        }
    }

    [DataContract] public sealed class MonthCount { [DataMember(Name = "month")] public int Month; [DataMember(Name = "valid")] public int Valid; [DataMember(Name = "provisional")] public int Provisional; }
    [DataContract] public sealed class StageCount { [DataMember(Name = "stage")] public string Stage = ""; [DataMember(Name = "count")] public int Count; [DataMember(Name = "oldest")] public string Oldest = ""; }
    [DataContract] public sealed class DashboardJson
    {
        [DataMember(Name = "loaded")] public int Loaded; [DataMember(Name = "valid")] public int Valid; [DataMember(Name = "provisional")] public int Provisional; [DataMember(Name = "invalid")] public int Invalid;
        [DataMember(Name = "rejected")] public int Rejected; [DataMember(Name = "completed")] public int Completed;
        [DataMember(Name = "months")] public List<MonthCount> Months = new List<MonthCount>(); [DataMember(Name = "waiting")] public List<StageCount> Waiting = new List<StageCount>();
    }

    /// <summary>ewt_GetDashboard: counts for certificates scanned in a year, and what is waiting now from any year.</summary>
    public sealed class GetDashboard : ApiPlugin
    {
        internal static readonly Stage[] Open = { Stage.TaxApprover, Stage.TaxSeniorManager, Stage.Controller, Stage.NeedsReview, Stage.WithArAp };
        protected override void Run(Call call)
        {
            call.Caller.RequireMember();
            var year = call.Number("Year");
            if (year < 2000 || year > 2100) throw new RuleException("Choose a valid year.");
            // A certificate still being read has no result yet.
            var rows = call.Db.Between("ewt_certificate", new[] { "ewt_stage", "ewt_validation", "ewt_rejected", "ewt_scandate" }, "ewt_scandate", new DateTime(year, 1, 1), new DateTime(year + 1, 1, 1))
                .Select(r => (Stage: r.Choice<Stage>("ewt_stage"), Validation: r.Choice<ValidationStatus>("ewt_validation"), Rejected: r.Read<bool>("ewt_rejected"), r.Read<DateTime>("ewt_scandate").Month)).ToList();
            var read = rows.Where(r => r.Stage != Stage.Extracting).ToList();
            int Count(ValidationStatus v) => read.Count(r => r.Validation == v);
            var waiting = call.Db.AllIn("ewt_certificate", new[] { "ewt_stage", "ewt_scandate" }, "ewt_stage", Open.Select(s => EntityText.Choice(s).Value)).ToLookup(r => r.Choice<Stage>("ewt_stage"), r => r.Read<DateTime>("ewt_scandate"));
            call.Return("Json", Json.Write(new DashboardJson
            {
                Loaded = rows.Count, Valid = Count(ValidationStatus.Valid), Provisional = Count(ValidationStatus.Provisional), Invalid = Count(ValidationStatus.Invalid),
                Rejected = rows.Count(r => r.Rejected), Completed = rows.Count(r => r.Stage == Stage.Completed),
                Months = Enumerable.Range(1, 12).Select(m => new MonthCount { Month = m, Valid = read.Count(r => r.Month == m && r.Validation == ValidationStatus.Valid), Provisional = read.Count(r => r.Month == m && r.Validation == ValidationStatus.Provisional) }).ToList(),
                Waiting = Open.Select(s => new StageCount { Stage = s.ToString(), Count = waiting[s].Count(), Oldest = waiting[s].Any() ? waiting[s].Min().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "" }).ToList()
            }));
        }
    }

    /// <summary>ewt_ImportOracleReport: reads the Oracle CWT report from Excel and reconciles it.</summary>
    public sealed class ImportOracleReport : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireAny(Role.TaxUser, Role.ArAp);
            var name = call.Required("FileName");
            var quarter = new TaxQuarter(call.Number("Year"), call.Number("Quarter"));
            byte[] file;
            try { file = Convert.FromBase64String(call.Required("Content")); } catch (FormatException) { throw new RuleException("The file content could not be read."); }
            // Which Oracle column holds the support form's reference is still to be confirmed (decisions.md, open item 9).
            var column = call.Db.All("ewt_setting", null, ("ewt_name", "OracleReferenceColumn")).FirstOrDefault()?.Read<string>("ewt_value") ?? "Transaction Number";
            var lines = OracleReport.Lines(file, column);
            if (lines.Count == 0) throw new RuleException("The Oracle report has no lines.");
            if (lines.Count > 20000) throw new RuleException("The Oracle report has more than 20,000 lines. Split it by quarter.");
            var batch = call.Db.Create(new Entity("ewt_reconbatch") { ["ewt_name"] = EntityText.Cut(Path.GetFileName(name), 200), ["ewt_year"] = quarter.Year, ["ewt_quarter"] = quarter.Quarter, ["ewt_processed"] = false });
            call.Db.CreateMany("ewt_oracleline", lines.Select((l, i) => new Entity("ewt_oracleline")
            {
                ["ewt_name"] = $"Line {i + 1}", ["ewt_reconbatchid"] = new EntityReference("ewt_reconbatch", batch), ["ewt_reference"] = EntityText.Cut(l.Reference, 200), ["ewt_partner"] = EntityText.Cut(l.TradingPartner, 200), ["ewt_amount"] = l.NetCwt
            }));
            var rows = RunRecon.Reconcile(call.Db, batch);
            call.Return("ReconBatchId", batch.ToString());
            call.Return("Matched", rows.Count(r => r.Result == ReconResult.Matched));
            call.Return("AmountDifference", rows.Count(r => r.Result == ReconResult.AmountDifference));
            call.Return("Pending", rows.Count(r => r.Result == ReconResult.Pending2307));
        }
    }

    [DataContract] public sealed class ReportOptions
    {
        [DataMember(Name = "year")] public int Year; [DataMember(Name = "quarter")] public int Quarter; [DataMember(Name = "from")] public string? From; [DataMember(Name = "to")] public string? To;
        [DataMember(Name = "dateColumn")] public string? DateColumn; [DataMember(Name = "columns")] public List<string>? Columns; [DataMember(Name = "batchId")] public string? BatchId;
    }

    /// <summary>ewt_ExportReport: builds an Excel file with every row, not only those loaded in the app.</summary>
    public sealed class ExportReport : ApiPlugin
    {
        private static readonly Dictionary<Stage, string> StageNames = new Dictionary<Stage, string>
        {
            [Stage.Extracting] = "Extracting", [Stage.NeedsReview] = "Needs review", [Stage.TaxApprover] = "Waiting: Tax Approver", [Stage.TaxSeniorManager] = "Waiting: Tax Sr. Manager",
            [Stage.Controller] = "Waiting: Controller", [Stage.Completed] = "Completed", [Stage.WithArAp] = "With AR/AP"
        };
        private static readonly Dictionary<ReconResult, string> ResultNames = new Dictionary<ReconResult, string>
        {
            [ReconResult.Matched] = "Matched", [ReconResult.AmountDifference] = "Amount difference", [ReconResult.Pending2307] = "Pending 2307",
            [ReconResult.MissingReference] = "Missing reference", [ReconResult.Reversed] = "Reversed", [ReconResult.NotInOracle] = "Not in Oracle"
        };

        /// <summary>One certificate line with everything a report can show.</summary>
        private sealed class Source
        {
            public Entity Cert = new Entity(), Line = new Entity(); public decimal? Rate; public Dictionary<string, DateTime> Dates = new Dictionary<string, DateTime>();
            public object? Date(string key) => Dates.TryGetValue(key, out var d) ? d : (object?)null;
        }
        private static readonly Dictionary<string, (string Label, Func<Source, object?> Value)> Columns = new Dictionary<string, (string, Func<Source, object?>)>(StringComparer.OrdinalIgnoreCase)
        {
            ["controlNumber"] = ("Control number", s => s.Cert.Read<string>("ewt_name")), ["payorName"] = ("Payor's registered name", s => s.Cert.Read<string>("ewt_payorname")), ["payorTin"] = ("Payor TIN", s => s.Cert.Read<string>("ewt_payortin")),
            ["nature"] = ("Nature of income", s => s.Line.Read<string>("ewt_nature")), ["atc"] = ("ATC code", s => s.Line.Read<string>("ewt_atc")), ["rate"] = ("Tax rate (%)", s => s.Rate),
            ["taxBase"] = ("Tax base", s => s.Line.Read<decimal>("ewt_total")), ["taxWithheld"] = ("Tax withheld", s => s.Line.Read<decimal>("ewt_taxwithheld")),
            ["validation"] = ("Validation", s => s.Cert.Choice<ValidationStatus>("ewt_validation").ToString()), ["status"] = ("Status", s => Status(s.Cert)),
            ["extractDate"] = ("Extract date", s => s.Date("extractDate")), ["periodTo"] = ("Period to date", s => s.Date("periodTo")), ["a1Date"] = ("A1 date", s => s.Date("a1Date")), ["a2Date"] = ("A2 date", s => s.Date("a2Date")),
            ["a3Date"] = ("A3 date", s => s.Date("a3Date")), ["completedDate"] = ("Completed date", s => s.Date("completedDate")), ["rejectedDate"] = ("Rejected date", s => s.Date("rejectedDate"))
        };
        internal static string Status(Entity cert) => StageNames[cert.Choice<Stage>("ewt_stage")] + (cert.Read<bool>("ewt_rejected") ? " (rejected)" : "");

        protected override void Run(Call call)
        {
            call.Caller.RequireMember();
            var o = Json.Parse<ReportOptions>(call.Required("OptionsJson"));
            var (name, headings, rows) = call.Required("Report") switch
            {
                "support" => Support(call.Db, new TaxQuarter(o.Year, o.Quarter)), "validity" => Validity(call.Db, o), "custom" => Custom(call.Db, o), "recon" => Recon(call.Db, o),
                _ => throw new RuleException("This report does not exist.")
            };
            call.Return("FileName", name + ".xlsx");
            call.Return("Content", Convert.ToBase64String(Workbook.Write("Report", headings, rows)));
            call.Return("RowCount", rows.Count);
        }

        private static (DateTime From, DateTime To) Period(ReportOptions o)
        {
            if (!(Json.Date(o.From) is DateTime from) || !(Json.Date(o.To) is DateTime to)) throw new RuleException("Choose a From and a To date.");
            if (from > to) throw new RuleException("The From date is after the To date.");
            return to < from.AddYears(1) ? (from, to) : throw new RuleException("Choose a period of one year or less.");
        }
        private static string Span((DateTime From, DateTime To) p) => FormattableString.Invariant($"{p.From:yyyyMMdd}-{p.To:yyyyMMdd}");

        private static (string, IReadOnlyList<string>, List<object?[]>) Support(Store db, TaxQuarter q)
        {
            var certs = db.All("ewt_certificate", new[] { "ewt_name", "ewt_payorname", "ewt_payortin" }, ("ewt_sawtyear", q.Year), ("ewt_sawtquarter", q.Quarter), ("ewt_stage", EntityText.Choice(Stage.Completed).Value)).ToDictionary(c => c.Id);
            var forms = db.AllIn("ewt_supportform", new[] { "ewt_certificateid" }, "ewt_certificateid", certs.Keys).ToDictionary(f => f.Id, f => certs[f.Read<EntityReference>("ewt_certificateid").Id]);
            var rows = db.AllIn("ewt_supportline", null, "ewt_supportformid", forms.Keys).Select(l => (Line: l, Cert: forms[l.Read<EntityReference>("ewt_supportformid").Id])).OrderBy(x => x.Cert.Read<string>("ewt_name"), StringComparer.Ordinal).ThenBy(x => x.Line.Read<string>("ewt_name"), StringComparer.Ordinal).Select(x =>
            {
                decimal tax = x.Line.Read<decimal>("ewt_taxbase"), vat = x.Line.Read<decimal>("ewt_vat"), cwt = x.Line.Read<decimal>("ewt_cwt");
                return new object?[] { x.Cert.Read<string>("ewt_name"), x.Cert.Read<string>("ewt_payorname"), x.Cert.Read<string>("ewt_payortin"), x.Line.Read<string>("ewt_name"), Day(x.Line, "ewt_refdate"), tax, vat, tax + vat, cwt, tax + vat - cwt };
            }).ToList();
            return ($"Support form summary Q{q.Quarter} {q.Year}", new[] { "Control number", "Customer", "Customer TIN", "Reference number", "Reference date", "Tax base", "VAT", "Gross", "Less CWT", "Net" }, rows);
        }

        private static (string, IReadOnlyList<string>, List<object?[]>) Validity(Store db, ReportOptions o)
        {
            var p = Period(o);
            var rows = db.Between("ewt_certificate", null, "ewt_scandate", p.From, p.To.AddDays(1)).Where(c => c.Choice<Stage>("ewt_stage") != Stage.Extracting && c.Choice<ValidationStatus>("ewt_validation") != ValidationStatus.Invalid)
                .OrderBy(c => c.Read<DateTime>("ewt_scandate")).ThenBy(c => c.Read<string>("ewt_name"), StringComparer.Ordinal)
                .Select(c => new object?[] { c.Read<string>("ewt_name"), Day(c, "ewt_scandate"), c.Read<string>("ewt_payorname"), c.Read<decimal>("ewt_totalbase"), c.Read<decimal>("ewt_totaltax"), c.Choice<ValidationStatus>("ewt_validation").ToString(), Status(c), Local(c, "ewt_lastactivityon") }).ToList();
            return ("Valid and provisional " + Span(p), new[] { "Control number", "Extract date", "Customer", "Tax base", "Tax withheld", "Validation", "Status", "Last activity" }, rows);
        }

        private static (string, IReadOnlyList<string>, List<object?[]>) Custom(Store db, ReportOptions o)
        {
            var p = Period(o); var until = p.To.AddDays(1);
            var columns = (o.Columns ?? new List<string>()).Select(c => Columns.TryGetValue(c, out var x) ? x : throw new RuleException($"{c} is not a report column.")).ToList();
            if (columns.Count == 0) throw new RuleException("Choose at least one column.");
            var by = o.DateColumn ?? "extractDate";
            List<Entity> certs;
            if (by == "extractDate" || by == "periodTo") certs = db.Between("ewt_certificate", null, by == "periodTo" ? "ewt_periodto" : "ewt_scandate", p.From, until);
            else if (by == "a1Date" || by == "a2Date" || by == "a3Date" || by == "completedDate" || by == "rejectedDate")
                // History is stored in UTC; the dates people choose are Philippine days.
                certs = db.AllIn("ewt_certificate", null, "ewt_certificateid", db.Between("ewt_approvalhistory", new[] { "ewt_certificateid" }, "ewt_on", ManilaDate.StartUtc(p.From), ManilaDate.StartUtc(until)).Select(h => h.Read<EntityReference>("ewt_certificateid").Id).Distinct());
            else throw new RuleException("Choose a date column from the list.");
            var history = db.AllIn("ewt_approvalhistory", new[] { "ewt_certificateid", "ewt_step", "ewt_action", "ewt_fromstage", "ewt_on" }, "ewt_certificateid", certs.Select(c => c.Id)).ToLookup(h => h.Read<EntityReference>("ewt_certificateid").Id);
            var lines = db.AllIn("ewt_incomeline", null, "ewt_certificateid", certs.Select(c => c.Id)).ToLookup(l => l.Read<EntityReference>("ewt_certificateid").Id);
            var rates = db.All("ewt_atccode", new[] { "ewt_name", "ewt_ratepercent" }).ToDictionary(a => a.Read<string>("ewt_name"), a => a.Read<decimal>("ewt_ratepercent"), StringComparer.OrdinalIgnoreCase);
            var rows = new List<object?[]>();
            foreach (var c in certs.OrderBy(c => c.Read<DateTime>("ewt_scandate")).ThenBy(c => c.Read<string>("ewt_name"), StringComparer.Ordinal))
            {
                var dates = Dates(c, history[c.Id]);
                if (!dates.TryGetValue(by, out var on) || on < p.From || on >= until) continue;
                foreach (var l in lines[c.Id].OrderBy(l => l.Read<int>("ewt_lineno")).DefaultIfEmpty(new Entity("ewt_incomeline")))
                {
                    var s = new Source { Cert = c, Line = l, Dates = dates, Rate = rates.TryGetValue(l.Read<string>("ewt_atc") ?? "", out var r) ? r : (decimal?)null };
                    rows.Add(columns.Select(x => x.Value(s)).ToArray());
                }
            }
            return ("Customized report " + Span(p), columns.Select(x => x.Label).ToList(), rows);
        }

        /// <summary>The latest date of each step. An approval that a later rejection undid does not count.</summary>
        private static Dictionary<string, DateTime> Dates(Entity cert, IEnumerable<Entity> history)
        {
            var d = new Dictionary<string, DateTime>();
            if (Day(cert, "ewt_scandate") is DateTime scan) d["extractDate"] = scan;
            if (Day(cert, "ewt_periodto") is DateTime to) d["periodTo"] = to;
            foreach (var h in history.OrderBy(h => h.Read<int>("ewt_step")))
            {
                var on = ManilaDate.FromUtc(h.Read<DateTime>("ewt_on")); var from = h.Choice<Stage>("ewt_fromstage");
                if (h.Choice<ActionType>("ewt_action") == ActionType.Rejected) { foreach (var k in new[] { "a1Date", "a2Date", "a3Date", "completedDate" }) d.Remove(k); d["rejectedDate"] = on; }
                if (h.Choice<ActionType>("ewt_action") != ActionType.Approved) continue;
                d[from == Stage.TaxApprover ? "a1Date" : from == Stage.TaxSeniorManager ? "a2Date" : "a3Date"] = on;
                if (from == Stage.Controller) d["completedDate"] = on;
            }
            return d;
        }

        private static (string, IReadOnlyList<string>, List<object?[]>) Recon(Store db, ReportOptions o)
        {
            // The app sends the Oracle report. The assistant sends a quarter and gets the newest one.
            var batch = Guid.TryParse(o.BatchId, out var id) ? db.All("ewt_reconbatch", null, ("ewt_reconbatchid", id)).FirstOrDefault() ?? throw new RuleException("This Oracle report no longer exists.")
                : o.Year == 0 ? throw new RuleException("Choose an Oracle report.")
                : db.All("ewt_reconbatch", null, ("ewt_year", o.Year), ("ewt_quarter", o.Quarter), ("ewt_processed", true)).OrderByDescending(b => b.Read<DateTime>("createdon")).FirstOrDefault() ?? throw new RuleException($"No Oracle report has been uploaded for Q{o.Quarter} {o.Year}.");
            id = batch.Id;
            var rows = db.All("ewt_reconline", null, ("ewt_reconbatchid", id)).OrderBy(r => r.Choice<ReconResult>("ewt_result")).ThenBy(r => r.Read<string>("ewt_name"), StringComparer.Ordinal)
                .Select(r => new object?[] { r.Read<string>("ewt_name"), r.Read<string>("ewt_partner"), r.Read<decimal>("ewt_oraclecwt"), r.Read<decimal>("ewt_supportcwt"), r.Read<decimal>("ewt_difference"), ResultNames[r.Choice<ReconResult>("ewt_result")], r.Read<string>("ewt_controlnumbers") }).ToList();
            return ($"Oracle recon Q{batch.Read<int>("ewt_quarter")} {batch.Read<int>("ewt_year")}", new[] { "Reference number", "Trading partner", "Oracle CWT", "Support form CWT", "Difference", "Result", "Control numbers" }, rows);
        }

        private static object? Day(Entity e, string column) => e.GetAttributeValue<DateTime?>(column) is DateTime d ? d.Date : (object?)null;
        private static object? Local(Entity e, string column) => e.GetAttributeValue<DateTime?>(column) is DateTime d ? ManilaDate.FromUtc(d) : (object?)null;
    }

    [DataContract] public sealed class MailJson { [DataMember(Name = "to")] public string To = ""; [DataMember(Name = "subject")] public string Subject = ""; [DataMember(Name = "body")] public string Body = ""; }

    /// <summary>People who switched email notifications on, with their EasyWT roles.</summary>
    internal static class Recipients
    {
        public static List<(Guid Id, string Email, Role[] Roles)> All(Store db)
        {
            var ids = db.All("ewt_userprofile", new[] { "ewt_userid" }, ("ewt_receivenotification", true)).Select(p => p.Read<EntityReference>("ewt_userid")).Where(u => u != null).Select(u => u.Id).Distinct();
            return db.AllIn("systemuser", new[] { "internalemailaddress", "isdisabled" }, "systemuserid", ids).Where(u => !u.Read<bool>("isdisabled") && !string.IsNullOrWhiteSpace(u.Read<string>("internalemailaddress")))
                .Select(u => (u.Id, u.Read<string>("internalemailaddress").Trim(), new Caller(db, u.Id).Actor.Roles.ToArray())).ToList();
        }
        public static string Admins(Store db) => string.Join(";", All(db).Where(u => u.Roles.Contains(Role.Admin)).Select(u => u.Email));
    }

    /// <summary>ewt_GetDailySummary: one email per person with something waiting. People with nothing waiting get none.</summary>
    public sealed class GetDailySummary : ApiPlugin
    {
        internal static readonly (Role Role, Stage Stage, string Label)[] Queues =
        {
            (Role.Approver1, Stage.TaxApprover, "waiting for the Tax Approver"), (Role.Approver2, Stage.TaxSeniorManager, "waiting for the Tax Sr. Manager"), (Role.Approver3, Stage.Controller, "waiting for the Controller"),
            (Role.TaxUser, Stage.NeedsReview, "that need review"), (Role.ArAp, Stage.WithArAp, "returned to AR/AP")
        };
        protected override void Run(Call call)
        {
            call.Caller.RequireService();
            var waiting = call.Db.AllIn("ewt_certificate", new[] { "ewt_name", "ewt_payorname", "ewt_scandate", "ewt_stage" }, "ewt_stage", Queues.Select(q => EntityText.Choice(q.Stage).Value)).ToLookup(c => c.Choice<Stage>("ewt_stage"));
            var failed = call.Db.All("ewt_intakefile", new[] { "ewt_name" }, ("ewt_status", EntityText.Choice(IntakeStatus.Failed).Value)).Count;
            var link = call.Db.All("ewt_setting", null, ("ewt_name", "AppUrl")).FirstOrDefault()?.Read<string>("ewt_value");
            string E(string? s) => WebUtility.HtmlEncode(s ?? "");
            var mails = new List<MailJson>();
            foreach (var (_, email, roles) in Recipients.All(call.Db))
            {
                var body = ""; var total = 0;
                foreach (var q in Queues.Where(q => roles.Contains(q.Role) && waiting[q.Stage].Any()))
                {
                    var list = waiting[q.Stage].OrderBy(c => c.Read<DateTime>("ewt_scandate")).ThenBy(c => c.Read<string>("ewt_name"), StringComparer.Ordinal).ToList();
                    total += list.Count;
                    body += $"<p><b>{list.Count} {(list.Count == 1 ? "certificate" : "certificates")} {q.Label}</b>{(list.Count > 5 ? ". The oldest 5:" : "")}</p><ul>" +
                        string.Concat(list.Take(5).Select(c => $"<li>{E(c.Read<string>("ewt_name"))}, {E(c.Read<string>("ewt_payorname"))}, scanned {c.Read<DateTime>("ewt_scandate").ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)}</li>")) + "</ul>";
                }
                if (roles.Contains(Role.Admin) && failed > 0) { total += failed; body += $"<p><b>{failed} scanned {(failed == 1 ? "file" : "files")} could not be read</b>. See the Intake screen.</p>"; }
                if (total == 0) continue;
                if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == "https") body += $"<p><a href=\"{E(uri.AbsoluteUri)}\">Open EasyWT</a></p>";
                mails.Add(new MailJson { To = email, Subject = $"EasyWT: {total} {(total == 1 ? "item" : "items")} waiting for you", Body = body + "<p>You get this because email notifications are on in EasyWT. An Admin can switch them off.</p>" });
            }
            call.Return("Json", Json.Write(mails));
        }
    }
}
