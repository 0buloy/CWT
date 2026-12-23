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
            var scanDate = ManilaDate.FromUtc(call.Now);
            var sequence = new DataverseSequence(call.Db);
            // Taken before the check, so the same file arriving twice at once is still caught.
            sequence.Hold(ControlNumbers.Month(scanDate));
            var same = call.Db.All("ewt_intakefile", null, ("ewt_filehash", hash)).FirstOrDefault(f => f.Choice<IntakeStatus>("ewt_status") != IntakeStatus.Duplicate);
            if (same != null && same.Read<string>("ewt_documenturl") == url && (same.Choice<IntakeStatus>("ewt_status") == IntakeStatus.Failed || same.Choice<IntakeStatus>("ewt_status") == IntakeStatus.Extracting))
            {
                // A retry of the same upload keeps its control number.
                call.Db.Update(new Entity("ewt_intakefile", same.Id) { ["ewt_status"] = EntityText.Choice(IntakeStatus.Extracting), ["ewt_detail"] = null });
                var known = same.Read<EntityReference>("ewt_certificateid");
                call.Return("IntakeFileId", same.Id.ToString()); call.Return("CertificateId", known?.Id.ToString() ?? "");
                call.Return("ControlNumber", known == null ? "" : call.Db.Get("ewt_certificate", known.Id).Read<string>("ewt_name")); call.Return("IsDuplicate", false);
                return;
            }
            // A file that failed before it was registered has a row without a hash.
            var earlier = call.Db.All("ewt_intakefile", new[] { "ewt_filehash" }, ("ewt_documenturl", url), ("ewt_status", EntityText.Choice(IntakeStatus.Failed).Value)).FirstOrDefault(f => f.Read<string>("ewt_filehash") == null);
            var file = new Entity("ewt_intakefile", earlier?.Id ?? Guid.Empty)
            {
                ["ewt_name"] = EntityText.Cut(call.Required("FileName"), 400), ["ewt_filehash"] = hash, ["ewt_documenturl"] = url, ["ewt_issupportform"] = support,
                ["ewt_uploadedbyid"] = user.ToEntityReference(), ["ewt_status"] = EntityText.Choice(same == null ? IntakeStatus.Extracting : IntakeStatus.Duplicate),
                ["ewt_detail"] = same == null ? null : EntityText.Cut("Same file as " + same.Read<string>("ewt_name"), 2000)
            };
            var controlNumber = "";
            var id = Guid.Empty;
            if (same == null && !support)
            {
                controlNumber = ControlNumbers.Issue(scanDate, sequence);
                id = call.Db.Create(new Entity("ewt_certificate")
                {
                    ["ewt_name"] = controlNumber, ["ewt_scandate"] = scanDate, ["ewt_stage"] = EntityText.Choice(Stage.Extracting), ["ewt_validation"] = EntityText.Choice(ValidationStatus.Invalid),
                    ["ewt_rejected"] = false, ["ewt_documenturl"] = url, ["ewt_uploadedbyid"] = user.ToEntityReference(), ["ewt_lastactivityon"] = call.Now
                });
                file["ewt_certificateid"] = new EntityReference("ewt_certificate", id);
            }
            var fileId = earlier?.Id ?? Guid.Empty;
            if (earlier == null) fileId = call.Db.Create(file); else call.Db.Update(file);
            call.Return("IntakeFileId", fileId.ToString());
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
            var data = Json.Parse<CertificateJson>(call.Required("DataJson"));
            var state = Store(call, call.Id("CertificateId"), data.ToRules);
            call.Return("Stage", state.Stage.ToString());
            call.Return("Validation", state.Validation.ToString());
        }

        internal static CertificateState Store(Call call, Guid id, Func<DateTime, CertificateData> read)
        {
            var (row, state) = Certificates.Load(call.Db, id);
            if (state.Stage != Stage.Extracting) throw new RuleException($"{state.ControlNumber} was already extracted.");
            var outcome = Certificates.SaveData(call.Db, id, read(row.Read<DateTime>("ewt_scandate")));
            var known = state.History.Count;
            Approvals.Extracted(state, outcome, call.Now);
            Certificates.Save(call.Db, id, state, known, call.Now);
            foreach (var f in call.Db.All("ewt_intakefile", new[] { "ewt_name" }, ("ewt_certificateid", id)))
                call.Db.Update(new Entity("ewt_intakefile", f.Id) { ["ewt_status"] = EntityText.Choice(IntakeStatus.Ready), ["ewt_detail"] = null });
            return state;
        }
    }

    /// <summary>ewt_SaveSupportForm: stores a support form, paired when the flow knows its certificate.</summary>
    public sealed class SaveSupportForm : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireService();
            call.Return("SupportFormId", Store(call, call.Id("IntakeFileId"), Json.Parse<SupportFormJson>(call.Required("DataJson")), call.OptionalId("CertificateId"), null).ToString());
        }

        /// <summary>A different payor means the TIN was misread or the form belongs to another 2307. Branch codes may differ.</summary>
        internal static string? OtherPayor(Entity form, Entity cert)
        {
            string Main(Entity e) { var d = System.Text.RegularExpressions.Regex.Replace(e.Read<string>("ewt_payortin") ?? "", @"\D", ""); return d.Length > 9 ? d.Substring(0, 9) : d; }
            var (a, b) = (Main(form), Main(cert));
            return a == "" || b == "" || a == b ? null : $"the payor TIN on the form is {form.Read<string>("ewt_payortin")}, but on the 2307 it is {cert.Read<string>("ewt_payortin")}";
        }

        internal static Guid Store(Call call, Guid fileId, SupportFormJson data, Guid? cert, string? note)
        {
            var file = call.Db.Lock("ewt_intakefile", fileId);
            if (call.Db.All("ewt_supportform", new[] { "ewt_name" }, ("ewt_intakefileid", fileId)).Count > 0) throw new RuleException("This support form was already saved.");
            var lines = data.Lines ?? new List<SupportLineJson>();
            if (lines.Count == 0) throw new RuleException("The support form has no lines.");
            var form = new Entity("ewt_supportform")
            {
                ["ewt_name"] = file.Read<string>("ewt_name"), ["ewt_intakefileid"] = file.ToEntityReference(), ["ewt_documenturl"] = file.Read<string>("ewt_documenturl"),
                ["ewt_payorname"] = EntityText.Cut(data.PayorName, 200), ["ewt_payortin"] = EntityText.Cut(data.PayorTin, 30)
            };
            if (cert is Guid c)
            {
                var paid = call.Db.Get("ewt_certificate", c);
                form["ewt_certificateid"] = paid.ToEntityReference();
                if (OtherPayor(form, paid) is string other) note = note == null ? "Please check: " + other : note + "; " + other;
            }
            var id = call.Db.Create(form);
            call.Db.CreateMany("ewt_supportline", lines.Select(l => new Entity("ewt_supportline")
            {
                ["ewt_name"] = EntityText.Cut(string.IsNullOrWhiteSpace(l.Reference) ? "(no reference)" : l.Reference, 200), ["ewt_refkey"] = EntityText.Cut(Reconciliation.Key(l.Reference), 200),
                ["ewt_supportformid"] = new EntityReference("ewt_supportform", id), ["ewt_refdate"] = Json.Date(l.RefDate), ["ewt_taxbase"] = l.TaxBase, ["ewt_vat"] = l.Vat, ["ewt_cwt"] = l.Cwt
            }));
            call.Db.Update(new Entity("ewt_intakefile", fileId)
            {
                ["ewt_status"] = EntityText.Choice(cert == null ? IntakeStatus.Unpaired : IntakeStatus.Ready), ["ewt_detail"] = EntityText.Cut(cert == null ? "Support form with no matching 2307" + (note == null ? "" : ". " + note) : note, 2000),
                ["ewt_certificateid"] = cert is Guid g ? new EntityReference("ewt_certificate", g) : null
            });
            return id;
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
            // What the AI was unsure about still matters after pairing.
            var detail = file.Read<string>("ewt_detail") ?? ""; var warning = detail.IndexOf("Please check: ", StringComparison.Ordinal);
            call.Db.Update(new Entity("ewt_supportform", form.Id) { ["ewt_certificateid"] = cert.ToEntityReference() });
            var notes = new[] { warning < 0 ? null : detail.Substring(warning + 14), SaveSupportForm.OtherPayor(form, cert) }.Where(n => n != null).ToList();
            call.Db.Update(new Entity("ewt_intakefile", file.Id) { ["ewt_certificateid"] = cert.ToEntityReference(), ["ewt_status"] = EntityText.Choice(IntakeStatus.Ready), ["ewt_detail"] = EntityText.Cut("Paired by hand" + (notes.Count == 0 ? "" : ". Please check: " + string.Join("; ", notes)), 2000) });
        }
    }

    /// <summary>ewt_GetFileHash: flows cannot compute a hash, and the duplicate check needs one.</summary>
    public sealed class GetFileHash : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireService();
            byte[] content;
            try { content = Convert.FromBase64String(call.Required("Content")); } catch (FormatException) { throw new RuleException("The file content could not be read."); }
            using (var sha = System.Security.Cryptography.SHA256.Create()) call.Return("Hash", BitConverter.ToString(sha.ComputeHash(content)).Replace("-", ""));
        }
    }

    /// <summary>ewt_SaveReading: takes the raw AI result for a registered 2307 or support form.</summary>
    public sealed class SaveReading : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireService();
            var fileId = call.Id("IntakeFileId");
            var file = call.Db.Lock("ewt_intakefile", fileId);
            var reading = new Reading(call.Required("PredictionJson"));
            if (!file.Read<bool>("ewt_issupportform"))
            {
                var cert = file.Read<EntityReference>("ewt_certificateid") ?? throw new RuleException("This file has no certificate.");
                var state = SaveExtraction.Store(call, cert.Id, reading.Certificate);
                if (reading.Problems.Count > 0) call.Db.Update(new Entity("ewt_intakefile", fileId) { ["ewt_detail"] = Note(reading) });
                call.Return("Result", state.Stage.ToString());
                return;
            }
            var form = reading.SupportForm();
            // A control number in the file name pairs the form without anyone's help.
            var number = System.Text.RegularExpressions.Regex.Match(file.Read<string>("ewt_name") ?? "", @"(?<!\d)\d{4}-\d{5}(?!\d)");
            var match = number.Success ? call.Db.All("ewt_certificate", new[] { "ewt_stage" }, ("ewt_name", number.Value)).FirstOrDefault(c => c.Choice<Stage>("ewt_stage") != Stage.Completed) : null;
            SaveSupportForm.Store(call, fileId, form, match?.Id, reading.Problems.Count == 0 ? null : Note(reading));
            call.Return("Result", match == null ? "Unpaired" : "Paired");
        }
        private static string? Note(Reading r) => EntityText.Cut("Please check: " + string.Join("; ", r.Problems), 1900);
    }

    /// <summary>ewt_ReportFailure: shows a file that could not be processed on the Intake screen.</summary>
    public sealed class ReportFailure : ApiPlugin
    {
        protected override void Run(Call call)
        {
            call.Caller.RequireService();
            var url = call.Required("DocumentUrl");
            var detail = EntityText.Cut(call.Required("Detail"), 2000);
            var rows = call.Db.All("ewt_intakefile", new[] { "ewt_status" }, ("ewt_documenturl", url)).Where(f => f.Choice<IntakeStatus>("ewt_status") != IntakeStatus.Duplicate).ToList();
            var open = rows.FirstOrDefault(f => f.Choice<IntakeStatus>("ewt_status") == IntakeStatus.Extracting || f.Choice<IntakeStatus>("ewt_status") == IntakeStatus.Failed);
            if (open != null) call.Db.Update(new Entity("ewt_intakefile", open.Id) { ["ewt_status"] = EntityText.Choice(IntakeStatus.Failed), ["ewt_detail"] = detail });
            // Already processed files stay as they are.
            else if (rows.Count == 0) call.Db.Create(new Entity("ewt_intakefile")
            {
                ["ewt_name"] = EntityText.Cut(call.Required("FileName"), 400), ["ewt_documenturl"] = url, ["ewt_issupportform"] = call.Flag("IsSupportForm"), ["ewt_status"] = EntityText.Choice(IntakeStatus.Failed), ["ewt_detail"] = detail
            });
            call.Return("NotifyEmails", Recipients.Admins(call.Db));
        }
    }
}
