using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyWT.Rules
{
    public enum Stage { Extracting, NeedsReview, TaxApprover, TaxSeniorManager, Controller, Completed, WithArAp }
    public enum Role { TaxUser, ArAp, Approver1, Approver2, Approver3, Admin, SuperAdmin }
    public enum ActionType { Extracted, Edited, Submitted, Approved, Rejected, ReturnedToArAp, SentToTaxUser }

    public sealed class Actor
    {
        public string Id { get; }
        public IReadOnlyCollection<Role> Roles { get; }
        public Actor(string id, params Role[] roles) { Id = id; Roles = roles; }
    }

    public sealed class HistoryEntry
    {
        public ActionType Action { get; set; }
        public Stage From { get; set; }
        public Stage To { get; set; }
        public string ActorId { get; set; } = "";
        public DateTime On { get; set; }
        public string? Reason { get; set; }
    }

    public sealed class CertificateState
    {
        public string ControlNumber { get; set; } = "";
        public string UploadedBy { get; set; } = "";
        public Stage Stage { get; set; } = Stage.Extracting;
        public bool Rejected { get; set; }
        public ValidationStatus Validation { get; set; }
        public List<HistoryEntry> History { get; set; } = new List<HistoryEntry>();
    }

    public static class Approvals
    {
        private static readonly Dictionary<Stage, (Role Role, Stage Next)> Levels = new Dictionary<Stage, (Role, Stage)>
        {
            [Stage.TaxApprover] = (Role.Approver1, Stage.TaxSeniorManager),
            [Stage.TaxSeniorManager] = (Role.Approver2, Stage.Controller),
            [Stage.Controller] = (Role.Approver3, Stage.Completed)
        };

        /// <summary>After AI extraction: clean readings go to approval, the rest to a person.</summary>
        public static void Extracted(CertificateState c, ValidationOutcome v, DateTime on)
        {
            Require(c.Stage == Stage.Extracting, c, "was already extracted");
            c.Validation = v.Status;
            Move(c, ActionType.Extracted, v.Status == ValidationStatus.Invalid || v.LowConfidence ? Stage.NeedsReview : Stage.TaxApprover, c.UploadedBy, on, null);
        }

        public static void Edited(CertificateState c, ValidationOutcome v, Actor a, DateTime on)
        {
            RequireRole(a, Role.TaxUser);
            Require(c.Stage == Stage.NeedsReview, c, "can only be corrected while it needs review");
            c.Validation = v.Status;
            Move(c, ActionType.Edited, c.Stage, a.Id, on, null);
        }

        public static void Submit(CertificateState c, Actor a, DateTime on)
        {
            RequireRole(a, Role.TaxUser);
            Require(c.Stage == Stage.NeedsReview, c, "is not waiting for review");
            Require(c.Validation != ValidationStatus.Invalid, c, "is invalid and cannot be submitted");
            c.Rejected = false;
            Move(c, ActionType.Submitted, Stage.TaxApprover, a.Id, on, null);
        }

        public static void Approve(CertificateState c, Actor a, DateTime on, string? reason = null)
        {
            CheckApprove(c, a);
            if (c.Validation == ValidationStatus.Provisional) RequireReason(reason);
            Move(c, ActionType.Approved, Levels[c.Stage].Next, a.Id, on, reason);
        }

        /// <summary>All or nothing. Provisional certificates are refused, whatever the caller sends.</summary>
        public static void ApproveMany(IReadOnlyCollection<CertificateState> list, Actor a, DateTime on)
        {
            if (list.Count == 0) throw new RuleException("Select at least one certificate.");
            if (list.Select(c => c.ControlNumber).Distinct().Count() != list.Count) throw new RuleException("The same certificate was selected twice.");
            foreach (var c in list)
            {
                CheckApprove(c, a);
                Require(c.Validation == ValidationStatus.Valid, c, "is not valid and must be reviewed on its own");
            }
            foreach (var c in list) Approve(c, a, on);
        }

        public static void Reject(CertificateState c, Actor a, DateTime on, string? reason)
        {
            RequireLevel(c, a);
            RequireReason(reason);
            c.Rejected = true;
            Move(c, ActionType.Rejected, c.Stage == Stage.TaxApprover ? Stage.WithArAp : Stage.NeedsReview, a.Id, on, reason);
        }

        public static void ReturnToArAp(CertificateState c, Actor a, DateTime on, string? reason)
        {
            RequireRole(a, Role.TaxUser);
            Require(c.Stage == Stage.NeedsReview, c, "is not waiting for review");
            RequireReason(reason);
            c.Rejected = true;
            Move(c, ActionType.ReturnedToArAp, Stage.WithArAp, a.Id, on, reason);
        }

        public static void SendToTaxUser(CertificateState c, Actor a, DateTime on, string? reason)
        {
            RequireRole(a, Role.ArAp);
            Require(c.Stage == Stage.WithArAp, c, "is not with AR/AP");
            RequireReason(reason);
            Move(c, ActionType.SentToTaxUser, Stage.NeedsReview, a.Id, on, reason);
        }

        /// <summary>Why this person cannot approve it, or null if they can.</summary>
        public static string? WhyNot(CertificateState c, Actor a)
        {
            try { CheckApprove(c, a); return null; }
            catch (RuleException e) { return e.Message; }
        }

        private static void CheckApprove(CertificateState c, Actor a)
        {
            RequireLevel(c, a);
            Require(c.Validation != ValidationStatus.Invalid, c, "is invalid and cannot be approved");
            Require(!SameUser(c.UploadedBy, a.Id) && !c.History.Any(h => SameUser(h.ActorId, a.Id) && (h.Action == ActionType.Edited || h.Action == ActionType.Submitted)),
                c, "was uploaded or corrected by you, so someone else must approve it");
            // Approvals before the last submission belong to an earlier round.
            var round = c.History.FindLastIndex(h => h.Action == ActionType.Submitted) + 1;
            Require(!c.History.Skip(round).Any(h => h.Action == ActionType.Approved && SameUser(h.ActorId, a.Id)), c, "was already approved by you at another level");
        }

        private static void RequireLevel(CertificateState c, Actor a)
        {
            Require(Levels.ContainsKey(c.Stage), c, "is not waiting for approval");
            RequireRole(a, Levels[c.Stage].Role);
        }

        private static bool SameUser(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        private static void RequireRole(Actor a, Role role)
        { if (!a.Roles.Contains(role)) throw new RuleException("You do not have the role for this action."); }
        private static void RequireReason(string? reason)
        { if (string.IsNullOrWhiteSpace(reason)) throw new RuleException("Please enter a reason."); }
        private static void Require(bool ok, CertificateState c, string message)
        { if (!ok) throw new RuleException($"{c.ControlNumber} {message}."); }

        private static void Move(CertificateState c, ActionType action, Stage to, string actor, DateTime on, string? reason)
        {
            c.History.Add(new HistoryEntry { Action = action, From = c.Stage, To = to, ActorId = actor, On = on, Reason = reason?.Trim() });
            c.Stage = to;
        }
    }
}
