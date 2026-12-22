using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;

namespace EasyWT.Plugins
{
    /// <summary>Moves certificates between Dataverse rows and the rules library.</summary>
    public static class Certificates
    {
        public static (Entity Row, CertificateState State) Load(Store db, Guid id)
        {
            var row = db.Lock("ewt_certificate", id);
            return (row, State(db, row));
        }

        /// <summary>Reads the state without locking or changing the row.</summary>
        public static CertificateState State(Store db, Entity row) => new CertificateState
            {
                ControlNumber = row.Read<string>("ewt_name"), UploadedBy = row.Read<EntityReference>("ewt_uploadedbyid")?.Id.ToString() ?? "",
                Stage = row.Choice<Stage>("ewt_stage"), Rejected = row.Read<bool>("ewt_rejected"), Validation = row.Choice<ValidationStatus>("ewt_validation"),
                History = db.All("ewt_approvalhistory", null, ("ewt_certificateid", row.Id)).OrderBy(h => h.Read<int>("ewt_step")).Select(h => new HistoryEntry
                {
                    Action = h.Choice<ActionType>("ewt_action"), From = h.Choice<Stage>("ewt_fromstage"), To = h.Choice<Stage>("ewt_tostage"),
                    ActorId = h.Read<EntityReference>("ewt_actorid")?.Id.ToString() ?? "", On = h.Read<DateTime>("ewt_on"), Reason = h.Read<string>("ewt_reason")
                }).ToList()
            };

        /// <summary>Saves the new stage and only the history added since the load.</summary>
        public static void Save(Store db, Guid id, CertificateState s, int knownHistory, DateTime now)
        {
            db.Update(new Entity("ewt_certificate", id)
            {
                ["ewt_stage"] = EntityText.Choice(s.Stage), ["ewt_validation"] = EntityText.Choice(s.Validation), ["ewt_rejected"] = s.Rejected, ["ewt_lastactivityon"] = now
            });
            for (var i = knownHistory; i < s.History.Count; i++)
            {
                var h = s.History[i];
                db.Create(new Entity("ewt_approvalhistory")
                {
                    ["ewt_name"] = $"{s.ControlNumber} {h.Action}", ["ewt_certificateid"] = new EntityReference("ewt_certificate", id), ["ewt_step"] = i + 1,
                    ["ewt_action"] = EntityText.Choice(h.Action), ["ewt_fromstage"] = EntityText.Choice(h.From), ["ewt_tostage"] = EntityText.Choice(h.To),
                    ["ewt_actorid"] = Guid.TryParse(h.ActorId, out var a) ? new EntityReference("systemuser", a) : null, ["ewt_on"] = h.On, ["ewt_reason"] = EntityText.Cut(h.Reason, 2000)
                });
            }
        }

        /// <summary>Checks the data, stores it with its lines and results, and returns the outcome.</summary>
        public static ValidationOutcome SaveData(Store db, Guid id, CertificateData c)
        {
            var companies = db.All("ewt_legalentity", null);
            var names = companies.ToDictionary(e => e.Id, e => e.Read<string>("ewt_registeredname"));
            var settings = db.All("ewt_setting", null).ToDictionary(e => e.Read<string>("ewt_name"), e => e.Read<string>("ewt_value"), StringComparer.OrdinalIgnoreCase);
            var rules = db.All("ewt_daterule", null).Select(r => new DateRule(r.Read<int>("ewt_fromday"), r.Read<int>("ewt_untilday"), r.Choice<PeriodMatch>("ewt_period"), r.Read<int>("ewt_quarter"), r.Read<int>("ewt_yearoffset"))).ToList();
            var reference = new ReferenceData
            {
                Branches = db.All("ewt_branch", null).Select(b => new Branch { Tin = b.Read<string>("ewt_tin") ?? "", Address = b.Read<string>("ewt_address") ?? "", Zip = b.Read<string>("ewt_zip") ?? "",
                    RegisteredName = b.Read<EntityReference>("ewt_legalentityid") is EntityReference r && names.TryGetValue(r.Id, out var n) ? n ?? "" : "" }).ToList(),
                Payors = db.All("ewt_payor", null).Select(p => new Payor { Tin = p.Read<string>("ewt_tin") ?? "", RegisteredName = p.Read<string>("ewt_name") ?? "" }).ToList(),
                AtcCodes = AtcCodes(db), DateRules = rules.Count == 0 ? QuarterRules.Default : rules,
                TaxTolerance = Setting(settings, "TaxTolerance", 0.01m), MinimumConfidence = Setting(settings, "MinimumConfidence", 0.80m)
            };

            var outcome = Validator.Validate(c, reference);
            var company = Tin.TryParse(c.PayeeTin, out var payee) ? companies.FirstOrDefault(e => Tin.TryParse(e.Read<string>("ewt_tin"), out var t) && t.Base == payee.Base) : null;
            if (company == null && companies.Count == 1) company = companies[0];
            var key = Duplicates.Key(c) is string k ? Hash(k) : null;
            // Saves for one company wait for each other, so two copies read at once cannot both pass.
            if (company != null) db.Lock("ewt_legalentity", company.Id);
            // A copy sent back to the customer does not block its replacement.
            var original = key == null ? null : db.All("ewt_certificate", new[] { "ewt_name", "ewt_stage" }, ("ewt_contenthash", key)).FirstOrDefault(e => e.Id != id && e.Choice<Stage>("ewt_stage") != Stage.WithArAp);
            var checks = outcome.Checks.ToList();
            checks.Add(new Check("Company", company != null, ValidationStatus.Invalid, "Payee TIN must identify one of our companies"));
            checks.Add(new Check("Duplicate", original == null, ValidationStatus.Invalid, original == null ? "Not a duplicate" : $"Same payor, period and amounts as {original.Read<string>("ewt_name")}"));
            outcome = new ValidationOutcome(checks, outcome.LowConfidence, outcome.Quarter);

            db.Update(new Entity("ewt_certificate", id)
            {
                ["ewt_legalentityid"] = company?.ToEntityReference(), ["ewt_contenthash"] = key, ["ewt_lowconfidence"] = outcome.LowConfidence, ["ewt_confidence"] = c.Confidence,
                ["ewt_sawtyear"] = outcome.Quarter?.Year, ["ewt_sawtquarter"] = outcome.Quarter?.Quarter, ["ewt_periodfrom"] = c.PeriodFrom, ["ewt_periodto"] = c.PeriodTo,
                ["ewt_payeetin"] = EntityText.Cut(c.PayeeTin, 30), ["ewt_payeename"] = EntityText.Cut(c.PayeeName, 200), ["ewt_payeeaddress"] = EntityText.Cut(c.PayeeAddress, 500), ["ewt_payeezip"] = EntityText.Cut(c.PayeeZip, 10),
                ["ewt_payortin"] = EntityText.Cut(c.PayorTin, 30), ["ewt_payorname"] = EntityText.Cut(c.PayorName, 200), ["ewt_payoraddress"] = EntityText.Cut(c.PayorAddress, 500), ["ewt_payorzip"] = EntityText.Cut(c.PayorZip, 10),
                ["ewt_payorsigned"] = c.PayorSignatory.Signed, ["ewt_payorsignname"] = EntityText.Cut(c.PayorSignatory.Name, 200), ["ewt_payorsigntitle"] = EntityText.Cut(c.PayorSignatory.Title, 200), ["ewt_payorsigntin"] = EntityText.Cut(c.PayorSignatory.Tin, 30),
                ["ewt_payeesigned"] = c.PayeeSignatory.Signed, ["ewt_payeesignname"] = EntityText.Cut(c.PayeeSignatory.Name, 200), ["ewt_payeesigntitle"] = EntityText.Cut(c.PayeeSignatory.Title, 200), ["ewt_payeesigntin"] = EntityText.Cut(c.PayeeSignatory.Tin, 30),
                ["ewt_totalbase"] = c.TotalBase, ["ewt_totaltax"] = c.TotalTax
            });
            foreach (var table in new[] { "ewt_incomeline", "ewt_validationresult" })
                foreach (var old in db.All(table, new[] { "ewt_name" }, ("ewt_certificateid", id))) db.Delete(table, old.Id);
            var parent = new EntityReference("ewt_certificate", id);
            db.CreateMany("ewt_incomeline", c.Lines.Select((l, i) => new Entity("ewt_incomeline")
            {
                ["ewt_name"] = $"Line {i + 1}", ["ewt_certificateid"] = parent, ["ewt_lineno"] = i + 1, ["ewt_atc"] = EntityText.Cut(l.AtcCode, 20), ["ewt_nature"] = EntityText.Cut(l.Nature, 500),
                ["ewt_month1"] = l.Month1, ["ewt_month2"] = l.Month2, ["ewt_month3"] = l.Month3, ["ewt_total"] = l.Total, ["ewt_taxwithheld"] = l.TaxWithheld
            }));
            db.CreateMany("ewt_validationresult", checks.Select((x, i) => new Entity("ewt_validationresult")
            {
                ["ewt_name"] = x.Field, ["ewt_certificateid"] = parent, ["ewt_lineno"] = i + 1, ["ewt_passed"] = x.Passed, ["ewt_iffailed"] = EntityText.Choice(x.IfFailed), ["ewt_message"] = EntityText.Cut(x.Message, 500)
            }));
            return outcome;
        }

        public static List<AtcCode> AtcCodes(Store db) => db.All("ewt_atccode", null).Select(a => new AtcCode { Code = a.Read<string>("ewt_name") ?? "", Nature = a.Read<string>("ewt_nature") ?? "", RatePercent = a.Read<decimal>("ewt_ratepercent") }).ToList();

        private static decimal Setting(Dictionary<string, string> all, string name, decimal fallback)
        {
            if (!all.TryGetValue(name, out var text)) return fallback;
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d >= 0 ? d : throw new RuleException($"The {name} setting is not a valid number.");
        }

        private static string Hash(string text) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", ""); }
    }

    /// <summary>One row per month. The row lock makes numbers unique across parallel imports.</summary>
    public sealed class DataverseSequence : ISequence
    {
        private readonly Store db;
        public DataverseSequence(Store db) { this.db = db; }
        /// <summary>Makes other imports of the month wait until this one is saved.</summary>
        public Entity Hold(string key)
        {
            var row = db.All("ewt_sequence", new[] { "ewt_name" }, ("ewt_name", key)).FirstOrDefault();
            // Two first imports of a month can both get here: the unique key fails one, and the flow retries it.
            var id = row?.Id ?? db.Create(new Entity("ewt_sequence") { ["ewt_name"] = key, ["ewt_lastnumber"] = 0 });
            return db.Lock("ewt_sequence", id);
        }
        public int Next(string key)
        {
            var row = Hold(key);
            var next = row.Read<int>("ewt_lastnumber") + 1;
            db.Update(new Entity("ewt_sequence", row.Id) { ["ewt_lastnumber"] = next });
            return next;
        }
    }
}
