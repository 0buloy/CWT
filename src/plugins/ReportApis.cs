using System;
using System.Linq;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;

namespace EasyWT.Plugins
{
    /// <summary>ewt_GenerateSawt: builds the next version of a quarter's DAT file and keeps a copy.</summary>
    public sealed class GenerateSawt : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireAny(Role.TaxUser, Role.Approver1, Role.Approver2, Role.Approver3, Role.Admin);
            var quarter = new TaxQuarter(call.Number("Year"), call.Number("Quarter"));
            var company = call.Db.Lock("ewt_legalentity", call.Id("LegalEntityId"));
            var last = call.Db.All("ewt_sawtrun", new[] { "ewt_version" }, ("ewt_legalentityid", company.Id), ("ewt_year", quarter.Year), ("ewt_quarter", quarter.Quarter)).Select(r => r.Read<int>("ewt_version")).DefaultIfEmpty(0).Max();
            var certs = call.Db.All("ewt_certificate", new[] { "ewt_name", "ewt_payortin", "ewt_payorname" }, ("ewt_legalentityid", company.Id), ("ewt_sawtyear", quarter.Year), ("ewt_sawtquarter", quarter.Quarter), ("ewt_stage", EntityText.Choice(Stage.Completed).Value));
            var lines = call.Db.AllIn("ewt_incomeline", null, "ewt_certificateid", certs.Select(c => c.Id)).ToLookup(l => l.Read<EntityReference>("ewt_certificateid").Id);
            var tin = company.Read<string>("ewt_tin");
            var file = Sawt.Build(new LegalEntity { Tin = tin, RegisteredName = company.Read<string>("ewt_registeredname"), RdoCode = company.Read<string>("ewt_rdocode") ?? "" }, quarter,
                certs.Select(c => new SawtSource
                {
                    ControlNumber = c.Read<string>("ewt_name"), Stage = Stage.Completed, Quarter = quarter, EntityTin = tin, PayorTin = c.Read<string>("ewt_payortin") ?? "", PayorName = c.Read<string>("ewt_payorname") ?? "",
                    Lines = lines[c.Id].OrderBy(l => l.Read<int>("ewt_lineno")).Select(l => new IncomeLine { AtcCode = l.Read<string>("ewt_atc"), Total = l.Read<decimal>("ewt_total"), TaxWithheld = l.Read<decimal>("ewt_taxwithheld") }).ToList()
                }), Certificates.AtcCodes(call.Db), last);
            if (file.Content.Length > 1000000) throw new RuleException("This SAWT file is too large to store. Please contact support.");

            var run = call.Db.Create(new Entity("ewt_sawtrun")
            {
                ["ewt_name"] = file.RegisterFileName, ["ewt_birfilename"] = file.BirFileName, ["ewt_legalentityid"] = company.ToEntityReference(), ["ewt_year"] = quarter.Year, ["ewt_quarter"] = quarter.Quarter,
                ["ewt_version"] = file.Version, ["ewt_linecount"] = file.Lines.Count, ["ewt_totalbase"] = file.TotalBase, ["ewt_totaltax"] = file.TotalTax, ["ewt_content"] = file.Content,
                ["ewt_generatedbyid"] = new EntityReference("systemuser", call.Caller.UserId), ["ewt_generatedon"] = call.Now
            });
            var ids = certs.ToDictionary(c => c.Read<string>("ewt_name"), c => c.ToEntityReference());
            call.Db.CreateMany("ewt_sawtrunline", file.Lines.SelectMany(l => l.Parts.Select(p => new Entity("ewt_sawtrunline")
            {
                ["ewt_name"] = p.ControlNumber, ["ewt_sawtrunid"] = new EntityReference("ewt_sawtrun", run), ["ewt_certificateid"] = ids[p.ControlNumber], ["ewt_lineno"] = l.Sequence, ["ewt_taxbase"] = p.TaxBase, ["ewt_taxwithheld"] = p.TaxWithheld
            })));
            call.Return("SawtRunId", run.ToString());
            call.Return("FileName", file.BirFileName);
            call.Return("Content", file.Content);
        }
    }

    /// <summary>ewt_RunRecon: compares an uploaded Oracle report with the support forms.</summary>
    public sealed class RunRecon : ApiPlugin
    {
        protected override void Run(Call call)
        {
            if (!call.Caller.IsService) call.Caller.RequireAny(Role.TaxUser, Role.ArAp);
            var rows = Reconcile(call.Db, call.Id("ReconBatchId"));
            call.Return("Matched", rows.Count(r => r.Result == ReconResult.Matched));
            call.Return("AmountDifference", rows.Count(r => r.Result == ReconResult.AmountDifference));
            call.Return("Pending", rows.Count(r => r.Result == ReconResult.Pending2307));
        }

        internal static System.Collections.Generic.List<ReconRow> Reconcile(Store db, Guid batchId)
        {
            var batch = db.Lock("ewt_reconbatch", batchId);
            if (batch.Read<bool>("ewt_processed")) throw new RuleException("This report was already reconciled. Upload it again to start over.");
            var oracle = db.All("ewt_oracleline", null, ("ewt_reconbatchid", batch.Id)).Select(o => new OracleLine { Reference = o.Read<string>("ewt_reference"), TradingPartner = o.Read<string>("ewt_partner"), NetCwt = o.Read<decimal>("ewt_amount") }).ToList();
            if (oracle.Count == 0) throw new RuleException("The Oracle report has no lines.");

            // Support lines with a reference in the report, plus everything filed for the same quarter.
            var certs = db.All("ewt_certificate", new[] { "ewt_name" }, ("ewt_sawtyear", batch.Read<int>("ewt_year")), ("ewt_sawtquarter", batch.Read<int>("ewt_quarter")));
            var formsOfQuarter = db.AllIn("ewt_supportform", new[] { "ewt_name" }, "ewt_certificateid", certs.Select(c => c.Id));
            var lines = db.AllIn("ewt_supportline", null, "ewt_supportformid", formsOfQuarter.Select(f => f.Id))
                .Concat(db.AllIn("ewt_supportline", null, "ewt_refkey", oracle.Select(o => Reconciliation.Key(o.Reference)).Where(k => k.Length > 0).Distinct()))
                .GroupBy(l => l.Id).Select(g => g.First()).ToList();
            var forms = db.AllIn("ewt_supportform", new[] { "ewt_certificateid" }, "ewt_supportformid", lines.Select(l => l.Read<EntityReference>("ewt_supportformid").Id).Distinct())
                .Where(f => f.Read<EntityReference>("ewt_certificateid") != null).ToDictionary(f => f.Id, f => f.Read<EntityReference>("ewt_certificateid").Id);
            var owners = db.AllIn("ewt_certificate", new[] { "ewt_name", "ewt_stage", "ewt_validation" }, "ewt_certificateid", forms.Values.Distinct())
                .Where(c => c.Choice<Stage>("ewt_stage") != Stage.WithArAp && c.Choice<Stage>("ewt_stage") != Stage.Extracting).ToDictionary(c => c.Id);
            var support = lines.Where(l => forms.TryGetValue(l.Read<EntityReference>("ewt_supportformid").Id, out var c) && owners.ContainsKey(c)).Select(l =>
            {
                var c = owners[forms[l.Read<EntityReference>("ewt_supportformid").Id]];
                return new SupportLine { Reference = l.Read<string>("ewt_refkey"), Cwt = l.Read<decimal>("ewt_cwt"), ControlNumber = c.Read<string>("ewt_name"), Validation = c.Choice<ValidationStatus>("ewt_validation") };
            });

            var rows = Reconciliation.Run(oracle, support);
            db.CreateMany("ewt_reconline", rows.Select(r => new Entity("ewt_reconline")
            {
                ["ewt_name"] = r.Reference.Length == 0 ? "(no reference)" : EntityText.Cut(r.Reference, 200), ["ewt_reconbatchid"] = batch.ToEntityReference(), ["ewt_partner"] = EntityText.Cut(r.TradingPartner, 200),
                ["ewt_oraclecwt"] = r.OracleCwt, ["ewt_supportcwt"] = r.SupportCwt, ["ewt_difference"] = r.Difference, ["ewt_result"] = EntityText.Choice(r.Result),
                ["ewt_controlnumbers"] = EntityText.Cut(string.Join(", ", r.ControlNumbers), 2000), ["ewt_notifyarap"] = r.NotifyArAp
            }));
            db.Update(new Entity("ewt_reconbatch", batch.Id) { ["ewt_processed"] = true });
            return rows;
        }
    }
}
