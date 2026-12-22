using System;
using System.Collections.Generic;
using System.Linq;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;

namespace EasyWT.Plugins
{
    public enum IntakeStatus { Extracting, Ready, Failed, Duplicate, Unpaired }

    /// <summary>ewt_RegisterDocument: records a scanned file and gives a 2307 its control number.</summary>
    public sealed class RegisterDocument : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireService();
            var support = call.Flag("IsSupportForm");
            var hash = call.Required("FileHash").ToUpperInvariant();
            var url = call.Required("DocumentUrl");
            var email = call.Required("UploadedByEmail");
            var user = call.Db.All("systemuser", new[] { "internalemailaddress" }, ("internalemailaddress", email)).FirstOrDefault()
                ?? throw new RuleException("The person who uploaded this file is not an EasyWT user.");
            var same = call.Db.All("ewt_intakefile", new[] { "ewt_name", "ewt_status" }, ("ewt_filehash", hash)).FirstOrDefault(f => f.Choice<IntakeStatus>("ewt_status") != IntakeStatus.Duplicate);
            var file = new Entity("ewt_intakefile")
            {
                ["ewt_name"] = EntityText.Cut(call.Required("FileName"), 400), ["ewt_filehash"] = hash, ["ewt_documenturl"] = url, ["ewt_issupportform"] = support,
                ["ewt_uploadedbyid"] = user.ToEntityReference(), ["ewt_status"] = EntityText.Choice(same == null ? IntakeStatus.Extracting : IntakeStatus.Duplicate),
                ["ewt_detail"] = same == null ? null : EntityText.Cut("Same file as " + same.Read<string>("ewt_name"), 2000)
            };
            var controlNumber = "";
            var id = Guid.Empty;
            if (same == null && !support)
            {
                var scanDate = ManilaDate.FromUtc(call.Now);
                controlNumber = ControlNumbers.Issue(scanDate, new DataverseSequence(call.Db));
                id = call.Db.Create(new Entity("ewt_certificate")
                {
                    ["ewt_name"] = controlNumber, ["ewt_scandate"] = scanDate, ["ewt_stage"] = EntityText.Choice(Stage.Extracting), ["ewt_validation"] = EntityText.Choice(ValidationStatus.Invalid),
                    ["ewt_rejected"] = false, ["ewt_documenturl"] = url, ["ewt_uploadedbyid"] = user.ToEntityReference(), ["ewt_lastactivityon"] = call.Now
                });
                file["ewt_certificateid"] = new EntityReference("ewt_certificate", id);
            }
            call.Return("IntakeFileId", call.Db.Create(file).ToString());
            call.Return("CertificateId", id == Guid.Empty ? "" : id.ToString());
            call.Return("ControlNumber", controlNumber);
            call.Return("IsDuplicate", same != null);
        }
    }

    /// <summary>ewt_SaveExtraction: stores what AI Builder read, checks it and routes the certificate.</summary>
    public sealed class SaveExtraction : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireService();
            var id = call.Id("CertificateId");
            var (row, state) = Certificates.Load(call.Db, id);
            if (state.Stage != Stage.Extracting) throw new RuleException($"{state.ControlNumber} was already extracted.");
            var outcome = Certificates.SaveData(call.Db, id, Json.Parse<CertificateJson>(call.Required("DataJson")).ToRules(row.Read<DateTime>("ewt_scandate")));
            var known = state.History.Count;
            Approvals.Extracted(state, outcome, call.Now);
            Certificates.Save(call.Db, id, state, known, call.Now);
            foreach (var f in call.Db.All("ewt_intakefile", new[] { "ewt_name" }, ("ewt_certificateid", id)))
                call.Db.Update(new Entity("ewt_intakefile", f.Id) { ["ewt_status"] = EntityText.Choice(IntakeStatus.Ready), ["ewt_detail"] = null });
            call.Return("Stage", state.Stage.ToString());
            call.Return("Validation", state.Validation.ToString());
        }
    }

    /// <summary>ewt_SaveSupportForm: stores a support form, paired when the flow knows its certificate.</summary>
    public sealed class SaveSupportForm : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireService();
            var fileId = call.Id("IntakeFileId");
            var file = call.Db.Lock("ewt_intakefile", fileId);
            if (call.Db.All("ewt_supportform", new[] { "ewt_name" }, ("ewt_intakefileid", fileId)).Count > 0) throw new RuleException("This support form was already saved.");
            var data = Json.Parse<SupportFormJson>(call.Required("DataJson"));
            var lines = data.Lines ?? new List<SupportLineJson>();
            if (lines.Count == 0) throw new RuleException("The support form has no lines.");
            var cert = call.OptionalId("CertificateId");
            var form = new Entity("ewt_supportform")
            {
                ["ewt_name"] = file.Read<string>("ewt_name"), ["ewt_intakefileid"] = file.ToEntityReference(), ["ewt_documenturl"] = file.Read<string>("ewt_documenturl"),
                ["ewt_payorname"] = EntityText.Cut(data.PayorName, 200), ["ewt_payortin"] = EntityText.Cut(data.PayorTin, 30)
            };
            if (cert is Guid c) form["ewt_certificateid"] = call.Db.Get("ewt_certificate", c).ToEntityReference();
            var id = call.Db.Create(form);
            call.Db.CreateMany("ewt_supportline", lines.Select(l => new Entity("ewt_supportline")
            {
                ["ewt_name"] = EntityText.Cut(string.IsNullOrWhiteSpace(l.Reference) ? "(no reference)" : l.Reference, 200), ["ewt_refkey"] = EntityText.Cut(Reconciliation.Key(l.Reference), 200),
                ["ewt_supportformid"] = new EntityReference("ewt_supportform", id), ["ewt_refdate"] = Json.Date(l.RefDate), ["ewt_taxbase"] = l.TaxBase, ["ewt_vat"] = l.Vat, ["ewt_cwt"] = l.Cwt
            }));
            call.Db.Update(new Entity("ewt_intakefile", fileId)
            {
                ["ewt_status"] = EntityText.Choice(cert == null ? IntakeStatus.Unpaired : IntakeStatus.Ready), ["ewt_detail"] = cert == null ? "Support form with no matching 2307" : null,
                ["ewt_certificateid"] = cert is Guid g ? new EntityReference("ewt_certificate", g) : null
            });
            call.Return("SupportFormId", id.ToString());
        }
    }

    /// <summary>ewt_PairSupportForm: a Tax User links a support form to its 2307.</summary>
    public sealed class PairSupportForm : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireAny(Role.TaxUser);
            var file = call.Db.Lock("ewt_intakefile", call.Id("IntakeFileId"));
            var form = call.Db.All("ewt_supportform", null, ("ewt_intakefileid", file.Id)).FirstOrDefault() ?? throw new RuleException("This file is not a support form.");
            if (form.Read<EntityReference>("ewt_certificateid") != null) throw new RuleException("This support form is already paired.");
            var cert = call.Db.Get("ewt_certificate", call.Id("CertificateId"));
            if (cert.Choice<Stage>("ewt_stage") == Stage.Completed) throw new RuleException($"{cert.Read<string>("ewt_name")} is already completed.");
            call.Db.Update(new Entity("ewt_supportform", form.Id) { ["ewt_certificateid"] = cert.ToEntityReference() });
            call.Db.Update(new Entity("ewt_intakefile", file.Id) { ["ewt_certificateid"] = cert.ToEntityReference(), ["ewt_status"] = EntityText.Choice(IntakeStatus.Ready), ["ewt_detail"] = "Paired by hand" });
        }
    }
}
