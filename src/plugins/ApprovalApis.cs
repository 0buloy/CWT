using System;
using System.Linq;
using EasyWT.Rules;

namespace EasyWT.Plugins
{
    /// <summary>One certificate, one action, one saved result.</summary>
    public abstract class StageAction : ApiPlugin
    {
        protected override void Run(Call call)
        {
            var id = call.Id("CertificateId");
            var (_, state) = Certificates.Load(call.Db, id);
            var known = state.History.Count;
            Act(call, state);
            Certificates.Save(call.Db, id, state, known, call.Now);
            call.Return("Stage", state.Stage.ToString());
        }
        protected abstract void Act(Call call, CertificateState state);
    }

    public sealed class Reject : StageAction
    { protected override void Act(Call call, CertificateState s) => Approvals.Reject(s, call.Caller.Actor, call.Now, call.Text("Reason")); }

    public sealed class ReturnToArAp : StageAction
    { protected override void Act(Call call, CertificateState s) => Approvals.ReturnToArAp(s, call.Caller.Actor, call.Now, call.Text("Reason")); }

    public sealed class SendToTaxUser : StageAction
    { protected override void Act(Call call, CertificateState s) => Approvals.SendToTaxUser(s, call.Caller.Actor, call.Now, call.Text("Reason")); }

    /// <summary>ewt_Approve: one id with an optional reason, or several ids separated by commas.</summary>
    public sealed class Approve : ApiPlugin
    {
        protected override void Run(Call call)
        {
            var ids = call.Required("CertificateIds").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => Guid.TryParse(x.Trim(), out var g) ? g : throw new RuleException("CertificateIds has an invalid id.")).ToList();
            if (ids.Count == 0) throw new RuleException("Select at least one certificate.");
            if (ids.Count > 200) throw new RuleException("Approve at most 200 certificates at a time.");
            // Same lock order for everyone, so two approvers cannot block each other.
            var items = ids.OrderBy(x => x).Select(id => (Id: id, Certificates.Load(call.Db, id).State)).ToList();
            var known = items.Select(i => i.State.History.Count).ToList();
            if (items.Count == 1) Approvals.Approve(items[0].State, call.Caller.Actor, call.Now, call.Text("Reason"));
            else Approvals.ApproveMany(items.Select(i => i.State).ToList(), call.Caller.Actor, call.Now);
            for (var i = 0; i < items.Count; i++) Certificates.Save(call.Db, items[i].Id, items[i].State, known[i], call.Now);
            call.Return("ApprovedCount", items.Count);
        }
    }

    /// <summary>ewt_SaveCorrection: a Tax User corrects the reading and can submit it in the same step.</summary>
    public sealed class SaveCorrection : ApiPlugin
    {
        protected override void Run(Call call)
        {
            var id = call.Id("CertificateId");
            var (row, state) = Certificates.Load(call.Db, id);
            var known = state.History.Count;
            call.Caller.RequireAny(Role.TaxUser);
            if (state.Stage != Stage.NeedsReview) throw new RuleException($"{state.ControlNumber} can only be corrected while it needs review.");
            var data = Json.Parse<CertificateJson>(call.Required("DataJson")).ToRules(row.Read<DateTime>("ewt_scandate"));
            data.Confidence = 1m; // a person has read it
            Approvals.Edited(state, Certificates.SaveData(call.Db, id, data), call.Caller.Actor, call.Now);
            // An invalid certificate keeps its correction and stays in review.
            if (call.Flag("Submit") && state.Validation != ValidationStatus.Invalid) Approvals.Submit(state, call.Caller.Actor, call.Now);
            Certificates.Save(call.Db, id, state, known, call.Now);
            call.Return("Stage", state.Stage.ToString());
            call.Return("Validation", state.Validation.ToString());
        }
    }
}
