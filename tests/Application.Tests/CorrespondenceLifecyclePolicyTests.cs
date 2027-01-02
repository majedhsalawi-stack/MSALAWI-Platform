using MSALAWI.Application.Correspondence;
using Xunit;

namespace MSALAWI.Application.Tests;

public sealed class CorrespondenceLifecyclePolicyTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherTenant = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Creator = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Reviewer = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Unit = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid NextUnit = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Case = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Template = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly DateTimeOffset Now = new(2027,1,2,9,0,0,TimeSpan.FromHours(3));
    private const CorrespondencePermission Full = CorrespondencePermission.CreateDraft |
        CorrespondencePermission.Register | CorrespondencePermission.Route |
        CorrespondencePermission.Review | CorrespondencePermission.Approve |
        CorrespondencePermission.Close | CorrespondencePermission.Archive |
        CorrespondencePermission.AccessConfidential | CorrespondencePermission.UseOfficialLetterhead;
    private static CorrespondenceActorContext Context() => new(Tenant, Creator, Unit, true, true, Full, Now);
    private static CorrespondenceDraftInput Input() => new(CorrespondenceDirection.Internal,
        CorrespondenceClassification.Standard, "  معاملة تجريبية  ", "  EXT-01  ", "  نص تجريبي  ", null);
    private static LetterheadSelection Selection(LetterheadUse use = LetterheadUse.OfficialLetter) => new(Template, 3, use);
    private static LetterheadTemplateSnapshot Letterhead() => new(Tenant, Template, 3, true, true, 210, 297, new string('A',64));
    private static CorrespondenceSnapshot Snapshot(CorrespondenceState state) => new(Tenant, Case,
        CorrespondenceDirection.Internal, CorrespondenceClassification.Standard, state, Unit, Creator, 5, Now.ToUniversalTime());
    private static CorrespondenceUnitSnapshot Destination() => new(Tenant, NextUnit, true);
    private static CorrespondenceTransitionInput Command(CorrespondenceAction action, Guid? target = null, string? reason = null) =>
        new(Case, 5, action, target, reason);

    [Theory]
    [InlineData(CorrespondenceDirection.Inbound)]
    [InlineData(CorrespondenceDirection.Outbound)]
    [InlineData(CorrespondenceDirection.Internal)]
    public void Metadata_draft_is_supported_in_each_direction(CorrespondenceDirection direction)
    {
        var result = CorrespondenceLifecyclePolicy.PrepareDraft(Context(),Case,Input() with { Direction = direction });
        var plan = Assert.IsType<CorrespondenceDraftPlan>(result.Plan);
        Assert.True(result.Accepted);
        Assert.Equal(Tenant,plan.Record.TenantId);
        Assert.Equal(Case,plan.Record.CorrespondenceId);
        Assert.Equal(direction,plan.Record.Direction);
        Assert.Equal(Unit,plan.Record.ResponsibleUnitId);
        Assert.Equal(Creator,plan.Record.CreatedBy);
        Assert.Equal(CorrespondenceState.Draft,plan.Record.State);
        Assert.Equal(1,plan.Record.Version);
        Assert.Equal("معاملة تجريبية",plan.Subject);
        Assert.Equal("EXT-01",plan.ExternalReference);
        Assert.Equal("نص تجريبي",plan.DocumentText);
        Assert.Null(plan.Letterhead);
        Assert.Equal(TimeSpan.Zero,plan.Record.ChangedAtUtc.Offset);
        Assert.Equal(CorrespondenceAction.CreateDraft,plan.Audit.Action);
        Assert.Null(plan.Audit.PreviousState);
        Assert.Equal(CorrespondenceState.Draft,plan.Audit.NewState);
    }

    [Theory]
    [InlineData(CorrespondenceDirection.Internal, LetterheadUse.OfficialLetter)]
    [InlineData(CorrespondenceDirection.Outbound, LetterheadUse.OfficialLetter)]
    [InlineData(CorrespondenceDirection.Inbound, LetterheadUse.RegistrationCover)]
    public void Official_A4_binding_pins_approved_identity_version(CorrespondenceDirection direction, LetterheadUse use)
    {
        var template = Letterhead();
        var result = CorrespondenceLifecyclePolicy.PrepareDraft(Context(),Case,
            Input() with { Direction = direction, Letterhead = Selection(use) },template);
        Assert.True(result.Accepted);
        var binding = Assert.IsType<LetterheadBinding>(result.Plan!.Letterhead);
        Assert.Equal(Template,binding.TemplateId);
        Assert.Equal(3,binding.Version);
        Assert.Equal(use,binding.Use);
        Assert.Equal(210,binding.WidthMm);
        Assert.Equal(297,binding.HeightMm);
        Assert.Equal(new string('a',64),binding.AssetSha256);
        // Changing the active template cannot retroactively change this binding.
        var updated = template with { Version = 4, AssetSha256 = new string('b',64) };
        Reject(CorrespondenceLifecyclePolicy.PrepareDraft(Context(),Case,
            Input() with { Direction = direction, Letterhead = Selection(use) },updated), CorrespondenceFailure.InvalidLetterhead);
        Assert.Equal(3,binding.Version);
        Assert.Equal(new string('a',64),binding.AssetSha256);
    }

    [Theory]
    [InlineData("foreign-tenant")]
    [InlineData("foreign-id")]
    [InlineData("inactive")]
    [InlineData("unapproved")]
    [InlineData("wrong-version")]
    [InlineData("letter-size")]
    [InlineData("landscape")]
    [InlineData("bad-hash")]
    [InlineData("missing-hash")]
    [InlineData("missing-snapshot")]
    [InlineData("invalid-purpose")]
    [InlineData("unexpected-snapshot")]
    [InlineData("inbound-authored")]
    public void Rejects_wrong_or_untrusted_letterhead(string scenario)
    {
        var input = Input() with { Letterhead = Selection() };
        LetterheadTemplateSnapshot? template = Letterhead();
        switch (scenario)
        {
            case "foreign-tenant": template = template with { TenantId = OtherTenant }; break;
            case "foreign-id": template = template with { TemplateId = NextUnit }; break;
            case "inactive": template = template with { Active = false }; break;
            case "unapproved": template = template with { Approved = false }; break;
            case "wrong-version": template = template with { Version = 2 }; break;
            case "letter-size": template = template with { WidthMm = 216, HeightMm = 279 }; break;
            case "landscape": template = template with { WidthMm = 297, HeightMm = 210 }; break;
            case "bad-hash": template = template with { AssetSha256 = new string('z',64) }; break;
            case "missing-hash": template = template with { AssetSha256 = null }; break;
            case "missing-snapshot": template = null; break;
            case "invalid-purpose": input = input with { Letterhead = Selection((LetterheadUse)99) }; break;
            case "unexpected-snapshot": input = input with { Letterhead = null }; break;
            case "inbound-authored": input = input with { Direction = CorrespondenceDirection.Inbound }; break;
        }
        Reject(CorrespondenceLifecyclePolicy.PrepareDraft(Context(),Case,input,template), CorrespondenceFailure.InvalidLetterhead);
    }

    [Theory]
    [InlineData("missing-membership")]
    [InlineData("inactive-unit")]
    [InlineData("empty-actor")]
    [InlineData("empty-tenant")]
    [InlineData("empty-unit")]
    [InlineData("missing-time")]
    public void Rejects_untrusted_actor_context(string scenario)
    {
        var context = scenario switch
        {
            "missing-membership" => Context() with { ActiveMembership = false },
            "inactive-unit" => Context() with { ActiveUnit = false },
            "empty-actor" => Context() with { ActorId = Guid.Empty },
            "empty-tenant" => Context() with { TenantId = Guid.Empty },
            "empty-unit" => Context() with { UnitId = Guid.Empty },
            _ => Context() with { Now = default }
        };
        Reject(CorrespondenceLifecyclePolicy.PrepareDraft(context,Case,Input()), CorrespondenceFailure.InvalidContext);
        Reject(CorrespondenceLifecyclePolicy.PrepareTransition(context,Snapshot(CorrespondenceState.Draft),
            Command(CorrespondenceAction.Register)), CorrespondenceFailure.InvalidContext);
    }

    [Fact]
    public void Requires_separate_permission_to_use_letterhead_and_confidential_data()
    {
        var noLetterhead = Context() with { Permissions = Full & ~CorrespondencePermission.UseOfficialLetterhead };
        Reject(CorrespondenceLifecyclePolicy.PrepareDraft(noLetterhead, Case,
            Input() with { Letterhead = Selection() }, Letterhead()), CorrespondenceFailure.Denied);
        var noConfidential = Context() with { Permissions = Full & ~CorrespondencePermission.AccessConfidential };
        Reject(CorrespondenceLifecyclePolicy.PrepareDraft(noConfidential, Case,
            Input() with { Classification = CorrespondenceClassification.Confidential }), CorrespondenceFailure.Denied);
        Reject(CorrespondenceLifecyclePolicy.PrepareTransition(noConfidential,
            Snapshot(CorrespondenceState.Draft) with { Classification = CorrespondenceClassification.Confidential },
            Command(CorrespondenceAction.Register)), CorrespondenceFailure.Denied);
        Reject(CorrespondenceLifecyclePolicy.PrepareDraft(Context() with { Permissions = CorrespondencePermission.None },
            Case,Input()), CorrespondenceFailure.Denied);
    }

    [Theory]
    [InlineData("empty-subject")]
    [InlineData("long-subject")]
    [InlineData("subject-lines")]
    [InlineData("long-reference")]
    [InlineData("control-in-body")]
    [InlineData("large-body")]
    public void Validates_draft_content(string scenario)
    {
        var input = scenario switch
        {
            "empty-subject" => Input() with { Subject = "   " },
            "long-subject" => Input() with { Subject = new string('x',251) },
            "subject-lines" => Input() with { Subject = "a\nb" },
            "long-reference" => Input() with { ExternalReference = new string('x',121) },
            "control-in-body" => Input() with { DocumentText = "a\0b" },
            _ => Input() with { DocumentText = new string('x',12001) }
        };
        Reject(CorrespondenceLifecyclePolicy.PrepareDraft(Context(),Case,input), CorrespondenceFailure.InvalidContent);
    }

    [Fact]
    public void Full_lifecycle_routes_between_units_and_preserves_history()
    {
        var draft = Assert.IsType<CorrespondenceDraftPlan>(
            CorrespondenceLifecyclePolicy.PrepareDraft(Context(),Case,Input()).Plan);
        var state = draft.Record;
        var actor = Context();
        var steps = new[]
        {
            CorrespondenceAction.Register, CorrespondenceAction.Route, CorrespondenceAction.StartReview,
            CorrespondenceAction.Approve, CorrespondenceAction.Close, CorrespondenceAction.Archive
        };
        var expectedStates = new[]
        {
            CorrespondenceState.Registered, CorrespondenceState.Assigned, CorrespondenceState.InReview,
            CorrespondenceState.Approved, CorrespondenceState.Closed, CorrespondenceState.Archived
        };
        for (var i=0; i<steps.Length; i++)
        {
            var action = steps[i];
            var input = new CorrespondenceTransitionInput(Case,state.Version,action,
                action == CorrespondenceAction.Route ? NextUnit : null);
            var plan = Assert.IsType<CorrespondenceTransitionPlan>(CorrespondenceLifecyclePolicy.PrepareTransition(
                actor,state,input,action == CorrespondenceAction.Route ? Destination() : null).Plan);
            Assert.Equal(state.Version,plan.ExpectedVersion);
            Assert.Equal(state.Version+1,plan.Next.Version);
            Assert.Equal(expectedStates[i],plan.Next.State);
            if (i==0) Assert.True(plan.AllocateRegistrationNumber);
            else Assert.False(plan.AllocateRegistrationNumber);
            Assert.Equal<CorrespondenceState?>(state.State,plan.Audit.PreviousState);
            Assert.Equal<Guid?>(state.ResponsibleUnitId,plan.Audit.PreviousUnitId);
            Assert.Equal(plan.Next.ResponsibleUnitId,plan.Audit.NewUnitId);
            Assert.Equal(plan.Next.Version,plan.Audit.RecordVersion);
            Assert.Equal(actor.ActorId,plan.Audit.ActorId);
            Assert.Equal(Creator,plan.Next.CreatedBy);
            state = plan.Next;
            if (action == CorrespondenceAction.Route)
                actor = actor with { UnitId=NextUnit, ActorId=Reviewer };
        }
        Assert.Equal(CorrespondenceState.Archived,state.State);
        Assert.Equal(7,state.Version);
        Assert.Equal(CorrespondenceState.Draft,draft.Record.State);
        Assert.Equal(1,draft.Record.Version);
    }

    [Theory]
    [InlineData(CorrespondenceState.Draft, CorrespondenceAction.Approve)]
    [InlineData(CorrespondenceState.Draft, CorrespondenceAction.Archive)]
    [InlineData(CorrespondenceState.Registered, CorrespondenceAction.Close)]
    [InlineData(CorrespondenceState.Assigned, CorrespondenceAction.Approve)]
    [InlineData(CorrespondenceState.InReview, CorrespondenceAction.Archive)]
    [InlineData(CorrespondenceState.Approved, CorrespondenceAction.Transfer)]
    [InlineData(CorrespondenceState.Closed, CorrespondenceAction.Register)]
    [InlineData(CorrespondenceState.Archived, CorrespondenceAction.StartReview)]
    [InlineData(CorrespondenceState.Archived, CorrespondenceAction.Archive)]
    public void Cannot_skip_or_reopen_controlled_states(CorrespondenceState state, CorrespondenceAction action) =>
        Reject(CorrespondenceLifecyclePolicy.PrepareTransition(Context(),Snapshot(state),Command(action)),
            CorrespondenceFailure.InvalidTransition);

    [Fact]
    public void Approval_requires_a_different_actor_and_explicit_permission()
    {
        var source = Snapshot(CorrespondenceState.InReview);
        Reject(CorrespondenceLifecyclePolicy.PrepareTransition(Context(),source,Command(CorrespondenceAction.Approve)),
            CorrespondenceFailure.SeparationOfDuties);
        var reviewer = Context() with { ActorId = Reviewer, Permissions = CorrespondencePermission.Review };
        Reject(CorrespondenceLifecyclePolicy.PrepareTransition(reviewer,source,Command(CorrespondenceAction.Approve)),
            CorrespondenceFailure.Denied);
        Assert.True(CorrespondenceLifecyclePolicy.PrepareTransition(
            reviewer with { Permissions = CorrespondencePermission.Approve },source,Command(CorrespondenceAction.Approve)).Accepted);
    }

    [Theory]
    [InlineData("record-tenant")]
    [InlineData("target-tenant")]
    [InlineData("wrong-unit")]
    [InlineData("wrong-case")]
    [InlineData("stale-version")]
    [InlineData("version-overflow")]
    [InlineData("inactive-target")]
    [InlineData("target-mismatch")]
    [InlineData("missing-target")]
    [InlineData("wrong-clock")]
    [InlineData("no-route-permission")]
    public void Denies_invalid_route_context(string scenario)
    {
        var source = Snapshot(CorrespondenceState.Registered);
        var context = Context();
        var command = Command(CorrespondenceAction.Route,NextUnit);
        CorrespondenceUnitSnapshot? target = Destination();
        var expected = CorrespondenceFailure.InvalidTarget;
        switch (scenario)
        {
            case "record-tenant": source = source with { TenantId=OtherTenant }; expected=CorrespondenceFailure.WrongContext; break;
            case "target-tenant": target = target with { TenantId=OtherTenant }; expected=CorrespondenceFailure.WrongContext; break;
            case "wrong-unit": context = context with { UnitId=NextUnit }; expected=CorrespondenceFailure.Denied; break;
            case "wrong-case": command = command with { CorrespondenceId=NextUnit }; expected=CorrespondenceFailure.StaleRecord; break;
            case "stale-version": command = command with { ExpectedVersion=4 }; expected=CorrespondenceFailure.StaleRecord; break;
            case "version-overflow": source=source with { Version=int.MaxValue }; command=command with { ExpectedVersion=int.MaxValue }; expected=CorrespondenceFailure.StaleRecord; break;
            case "inactive-target": target = target with { Active=false }; break;
            case "target-mismatch": command = command with { TargetUnitId=Unit }; break;
            case "missing-target": target = null; break;
            case "wrong-clock": context=context with { Now=Now.AddSeconds(-1) }; expected=CorrespondenceFailure.InvalidTime; break;
            case "no-route-permission": context=context with { Permissions=CorrespondencePermission.Review }; expected=CorrespondenceFailure.Denied; break;
        }
        Reject(CorrespondenceLifecyclePolicy.PrepareTransition(context,source,command,target),expected);
    }

    [Fact]
    public void Transfers_and_returns_require_reason_and_restart_review()
    {
        var source = Snapshot(CorrespondenceState.InReview);
        Reject(CorrespondenceLifecyclePolicy.PrepareTransition(Context(),source,
            Command(CorrespondenceAction.Transfer,NextUnit),Destination()),CorrespondenceFailure.InvalidContent);
        Reject(CorrespondenceLifecyclePolicy.PrepareTransition(Context(),source,
            Command(CorrespondenceAction.ReturnForCorrection,reason:" ")),CorrespondenceFailure.InvalidContent);
        var transfer = Assert.IsType<CorrespondenceTransitionPlan>(CorrespondenceLifecyclePolicy.PrepareTransition(
            Context(),source,Command(CorrespondenceAction.Transfer,NextUnit,"  إعادة توجيه  "), Destination()).Plan);
        Assert.Equal(CorrespondenceState.Assigned,transfer.Next.State);
        Assert.Equal(NextUnit,transfer.Next.ResponsibleUnitId);
        Assert.Equal("إعادة توجيه",transfer.RestrictedReason);
        Assert.Equal(Unit,source.ResponsibleUnitId);
        var correction = Assert.IsType<CorrespondenceTransitionPlan>(CorrespondenceLifecyclePolicy.PrepareTransition(
            Context(),source,Command(CorrespondenceAction.ReturnForCorrection,reason:"  بيانات ناقصة  ")).Plan);
        Assert.Equal(CorrespondenceState.Assigned,correction.Next.State);
        Assert.Equal(Unit,correction.Next.ResponsibleUnitId);
        Assert.Equal("بيانات ناقصة",correction.RestrictedReason);
    }

    [Fact]
    public void Audit_contains_metadata_only_and_does_not_expose_document_text()
    {
        var plan = Assert.IsType<CorrespondenceDraftPlan>(CorrespondenceLifecyclePolicy.PrepareDraft(Context(),Case,Input()).Plan);
        var json = System.Text.Json.JsonSerializer.Serialize(plan.Audit);
        Assert.DoesNotContain("Subject",json);
        Assert.DoesNotContain("DocumentText",json);
        Assert.DoesNotContain("ExternalReference",json);
        Assert.DoesNotContain("Letterhead",json);
        Assert.DoesNotContain("Reason",json);
    }

    private static void Reject<T>(CorrespondenceDecision<T> result, CorrespondenceFailure failure) where T : class
    {
        Assert.False(result.Accepted);
        Assert.Null(result.Plan);
        Assert.Equal<CorrespondenceFailure?>(failure,result.Failure);
    }
}
