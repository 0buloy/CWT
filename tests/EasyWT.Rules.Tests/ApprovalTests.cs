using EasyWT.Rules;
namespace EasyWT.Rules.Tests;

public class ApprovalTests
{
    static readonly DateTime On = new(2026, 5, 6);
    static readonly Actor Tax = new("tax", Role.TaxUser), Ar = new("ar", Role.ArAp), A1 = new("a1", Role.Approver1), A2 = new("a2", Role.Approver2), A3 = new("a3", Role.Approver3),
        Many = new("many", Role.TaxUser, Role.Approver1, Role.Approver2, Role.Approver3);
    static ValidationOutcome V(ValidationStatus s, bool low = false) => new([new("x", s == ValidationStatus.Valid, s, "")], low, null);
    static CertificateState New(ValidationStatus s = ValidationStatus.Valid, bool low = false, string by = "tax", string no = "1")
    { var c = new CertificateState { ControlNumber = no, UploadedBy = by }; Approvals.Extracted(c, V(s, low), On); return c; }
    static void Fails(Action a) => Assert.Throws<RuleException>(a);

    [Fact] public void Three_levels_complete()
    {
        var c = New(); Approvals.Approve(c, A1, On); Assert.Equal(Stage.TaxSeniorManager, c.Stage);
        Approvals.Approve(c, A2, On); Assert.Equal(Stage.Controller, c.Stage);
        Approvals.Approve(c, A3, On); Assert.Equal(Stage.Completed, c.Stage);
        Fails(() => Approvals.Approve(c, A3, On)); Fails(() => Approvals.Reject(c, A3, On, "late")); Assert.Equal(4, c.History.Count);
    }
    [Theory]
    [InlineData(ValidationStatus.Valid, false, Stage.TaxApprover)]
    [InlineData(ValidationStatus.Provisional, false, Stage.TaxApprover)]
    [InlineData(ValidationStatus.Valid, true, Stage.NeedsReview)]
    [InlineData(ValidationStatus.Invalid, false, Stage.NeedsReview)]
    public void Extraction_routes(ValidationStatus s, bool low, Stage expected) => Assert.Equal(expected, New(s, low).Stage);

    [Fact] public void Wrong_role_or_level_is_refused()
    { var c = New(); foreach (var a in new[] { Tax, Ar, A2, A3, new Actor("ad", Role.Admin), new Actor("sa", Role.SuperAdmin) }) { Fails(() => Approvals.Approve(c, a, On)); Fails(() => Approvals.Reject(c, a, On, "x")); } Assert.Equal(Stage.TaxApprover, c.Stage); }

    [Fact] public void First_level_reject_goes_to_ArAp_and_restarts()
    {
        var c = New(); Fails(() => Approvals.Reject(c, A1, On, " ")); Approvals.Reject(c, A1, On, "why");
        Assert.Equal(Stage.WithArAp, c.Stage); Assert.True(c.Rejected);
        Fails(() => Approvals.SendToTaxUser(c, Tax, On, "x")); Fails(() => Approvals.SendToTaxUser(c, Ar, On, null));
        Approvals.SendToTaxUser(c, Ar, On, "fixed"); Assert.Equal(Stage.NeedsReview, c.Stage);
        Approvals.Submit(c, Tax, On); Assert.Equal(Stage.TaxApprover, c.Stage); Assert.False(c.Rejected);
    }
    [Theory, InlineData(1), InlineData(2)]
    public void Later_reject_goes_to_tax_user_and_restarts_at_level_one(int approvals)
    {
        var c = New(); Approvals.Approve(c, A1, On); if (approvals == 2) Approvals.Approve(c, A2, On);
        Approvals.Reject(c, approvals == 1 ? A2 : A3, On, "why"); Assert.Equal(Stage.NeedsReview, c.Stage); Assert.True(c.Rejected);
        Approvals.Submit(c, Tax, On); Assert.Equal(Stage.TaxApprover, c.Stage);
        Approvals.Approve(c, A1, On); // a new round, so the same approver may act again
    }
    [Fact] public void Uploader_cannot_approve() => Fails(() => Approvals.Approve(New(by: "A1"), A1, On));
    [Fact] public void Corrector_cannot_approve()
    { var c = New(low: true); Approvals.Edited(c, V(ValidationStatus.Valid), Many, On); Approvals.Submit(c, Tax, On); Fails(() => Approvals.Approve(c, Many, On)); Approvals.Approve(c, A1, On); }
    [Fact] public void Same_person_cannot_approve_two_levels() { var c = New(); Approvals.Approve(c, Many, On); Fails(() => Approvals.Approve(c, Many, On)); Approvals.Approve(c, A2, On); }

    [Fact] public void Provisional_needs_reason_at_each_level()
    { var c = New(ValidationStatus.Provisional); Fails(() => Approvals.Approve(c, A1, On)); Approvals.Approve(c, A1, On, "ok"); Fails(() => Approvals.Approve(c, A2, On, "")); Assert.Equal("ok", c.History.Last().Reason); }
    [Fact] public void Invalid_never_enters_approval()
    { var c = New(ValidationStatus.Invalid); Fails(() => Approvals.Submit(c, Tax, On)); Fails(() => Approvals.Approve(c, A1, On)); Fails(() => Approvals.ReturnToArAp(c, Tax, On, "")); Approvals.ReturnToArAp(c, Tax, On, "tax wrong"); Assert.Equal(Stage.WithArAp, c.Stage); }

    [Fact] public void Bulk_approves_valid() { var l = Enumerable.Range(1, 30).Select(i => New(no: i.ToString())).ToList(); Approvals.ApproveMany(l, A1, On); Assert.All(l, c => Assert.Equal(Stage.TaxSeniorManager, c.Stage)); }
    [Fact] public void Bulk_with_a_provisional_changes_nothing()
    { var l = new[] { New(no: "1"), New(ValidationStatus.Provisional, no: "2") }; Fails(() => Approvals.ApproveMany(l, A1, On)); Assert.All(l, c => Assert.Equal(Stage.TaxApprover, c.Stage)); }
    [Fact] public void Bulk_refuses_empty_and_repeated() { var c = New(); Fails(() => Approvals.ApproveMany([], A1, On)); Fails(() => Approvals.ApproveMany([c, c], A1, On)); Assert.Equal(Stage.TaxApprover, c.Stage); }
}
