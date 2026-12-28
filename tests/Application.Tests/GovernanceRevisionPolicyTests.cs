using MSALAWI.Application.Governance;
using Xunit;

namespace MSALAWI.Application.Tests;

public sealed class GovernanceRevisionPolicyTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherTenant = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Actor = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Original = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Replacement = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Meeting = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Unit = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Next = Guid.Parse("88888888-8888-4888-8888-888888888888");

    private static GovernanceRevisionContext Context() =>
        new(Tenant, Actor, new DateTimeOffset(2026, 12, 28, 3, 0, 0, TimeSpan.FromHours(3)));
    private static GovernanceResolutionSnapshot Source() => new(Tenant, Original, Original, 1, 3, 60, true);
    private static GovernanceMeetingSnapshot MeetingSnapshot() => new(Tenant, Meeting, new DateOnly(2026, 12, 20));
    private static GovernanceUnitSnapshot UnitSnapshot() => new(Tenant, Unit, true);
    private static GovernanceRevisionRequest Request() => new(Replacement, Original, 1, 3,
        GovernanceRevisionKind.Correction, Meeting, Unit, new DateOnly(2027, 1, 10),
        " res-02 ", " Title ", " Decision ", " APPROVED-EXT-01 ", " Incorrect original reference ");

    [Theory]
    [InlineData(GovernanceRevisionKind.Correction)]
    [InlineData(GovernanceRevisionKind.Supersession)]
    public void Valid_revision_preserves_lineage_without_carrying_progress(GovernanceRevisionKind kind)
    {
        var predecessor = Source();
        var result = GovernanceRevisionPolicy.Evaluate(Context(), predecessor, MeetingSnapshot(), UnitSnapshot(),
            Request() with { Kind = kind });
        Assert.True(result.Accepted);
        Assert.Null(result.Failure);
        var plan = Assert.IsType<GovernanceRevisionPlan>(result.Plan);
        Assert.Equal(Tenant, plan.TenantId);
        Assert.Equal(Original, plan.RootResolutionId);
        Assert.Equal(Original, plan.PreviousRecordId);
        Assert.Equal(Replacement, plan.NewRecordId);
        Assert.Equal(2, plan.LineageVersion);
        Assert.Equal(3, plan.ExpectedPreviousRecordVersion);
        Assert.Equal(kind, plan.Kind);
        Assert.Equal("RES-02", plan.Code);
        Assert.Equal("Title", plan.Title);
        Assert.Equal("Decision", plan.DecisionText);
        Assert.Equal("APPROVED-EXT-01", plan.ExternalAuthorityReference);
        Assert.Equal("Incorrect original reference", plan.Reason);
        Assert.Equal(Actor, plan.RecordedBy);
        Assert.Equal(TimeSpan.Zero, plan.RecordedAt.Offset);
        Assert.Equal(60, plan.PriorProgress);
        Assert.Equal(0, plan.NewProgress);
        Assert.Equal(60, predecessor.Progress);
        Assert.True(predecessor.IsCurrent); // evaluation cannot mutate the source
    }

    [Fact]
    public void Further_revision_preserves_original_root_and_is_deterministic()
    {
        var source = Source() with { RecordId = Replacement, LineageVersion = 2, RecordVersion = 1, Progress = 100 };
        var request = Request() with { SourceRecordId = Replacement, NewRecordId = Next,
            ExpectedLineageVersion = 2, ExpectedRecordVersion = 1, Kind = GovernanceRevisionKind.Supersession };
        var first = GovernanceRevisionPolicy.Evaluate(Context(), source, MeetingSnapshot(), UnitSnapshot(), request);
        var second = GovernanceRevisionPolicy.Evaluate(Context(), source, MeetingSnapshot(), UnitSnapshot(), request);
        Assert.Equal(first, second);
        var plan = Assert.IsType<GovernanceRevisionPlan>(first.Plan);
        Assert.Equal(Original, plan.RootResolutionId);
        Assert.Equal(Replacement, plan.PreviousRecordId);
        Assert.Equal(3, plan.LineageVersion);
        Assert.Equal(100, plan.PriorProgress);
        Assert.Equal(0, plan.NewProgress);
    }

    [Theory]
    [InlineData("source")]
    [InlineData("meeting")]
    [InlineData("unit")]
    public void Cross_tenant_snapshots_are_rejected(string foreign)
    {
        var result = GovernanceRevisionPolicy.Evaluate(Context(),
            foreign == "source" ? Source() with { TenantId = OtherTenant } : Source(),
            foreign == "meeting" ? MeetingSnapshot() with { TenantId = OtherTenant } : MeetingSnapshot(),
            foreign == "unit" ? UnitSnapshot() with { TenantId = OtherTenant } : UnitSnapshot(), Request());
        Reject(result, GovernanceRevisionFailure.WrongContext);
    }

    [Theory]
    [InlineData("non-current")]
    [InlineData("lineage")]
    [InlineData("record")]
    [InlineData("wrong-id")]
    [InlineData("overflow")]
    public void Outdated_or_noncurrent_predecessor_is_rejected(string stale)
    {
        var source = stale switch
        {
            "non-current" => Source() with { IsCurrent = false },
            "lineage" => Source() with { RootResolutionId = Next, LineageVersion = 2 },
            "record" => Source() with { RecordVersion = 4 },
            "overflow" => Source() with { RootResolutionId = Next, LineageVersion = int.MaxValue },
            _ => Source()
        };
        var request = stale switch
        {
            "wrong-id" => Request() with { SourceRecordId = Next },
            "overflow" => Request() with { ExpectedLineageVersion = int.MaxValue },
            _ => Request()
        };
        Reject(GovernanceRevisionPolicy.Evaluate(Context(), source, MeetingSnapshot(), UnitSnapshot(), request),
            GovernanceRevisionFailure.StaleRecord);
    }

    [Theory]
    [InlineData("missing-new-id")]
    [InlineData("reuse-current-id")]
    [InlineData("unknown-kind")]
    [InlineData("invalid-version")]
    [InlineData("bad-source-progress")]
    [InlineData("bad-root")]
    public void Invalid_lineage_or_request_is_rejected(string invalid)
    {
        var source = invalid switch
        {
            "bad-source-progress" => Source() with { Progress = 101 },
            "bad-root" => Source() with { RootResolutionId = Next },
            _ => Source()
        };
        var request = invalid switch
        {
            "missing-new-id" => Request() with { NewRecordId = Guid.Empty },
            "reuse-current-id" => Request() with { NewRecordId = Original },
            "unknown-kind" => Request() with { Kind = (GovernanceRevisionKind)99 },
            "invalid-version" => Request() with { ExpectedRecordVersion = 0 },
            _ => Request()
        };
        Reject(GovernanceRevisionPolicy.Evaluate(Context(), source, MeetingSnapshot(), UnitSnapshot(), request),
            GovernanceRevisionFailure.InvalidRequest);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" _START")]
    [InlineData("RES / 01")]
    [InlineData("ＲＥＳ-01")]
    [InlineData("RES-١")]
    public void Invalid_reference_code_is_rejected(string? code)
    {
        Reject(GovernanceRevisionPolicy.Evaluate(Context(), Source(), MeetingSnapshot(), UnitSnapshot(),
            Request() with { Code = code }), GovernanceRevisionFailure.InvalidReference);
    }

    [Theory]
    [InlineData("unit-mismatch")]
    [InlineData("inactive")]
    public void Invalid_responsibility_is_rejected(string invalid)
    {
        var unit = invalid == "inactive" ? UnitSnapshot() with { Active = false } : UnitSnapshot();
        var request = invalid == "unit-mismatch" ? Request() with { ResponsibleUnitId = Next } : Request();
        Reject(GovernanceRevisionPolicy.Evaluate(Context(), Source(), MeetingSnapshot(), unit, request),
            GovernanceRevisionFailure.InvalidResponsibility);
    }

    [Theory]
    [InlineData("future-meeting")]
    [InlineData("early-meeting")]
    [InlineData("due-before-meeting")]
    public void Invalid_dates_are_rejected(string invalid)
    {
        var meeting = invalid switch
        {
            "future-meeting" => MeetingSnapshot() with { MeetingDate = new DateOnly(2026, 12, 29) },
            "early-meeting" => MeetingSnapshot() with { MeetingDate = new DateOnly(1899, 12, 31) },
            _ => MeetingSnapshot()
        };
        var request = invalid == "due-before-meeting" ? Request() with { DueDate = new DateOnly(2026, 12, 19) } : Request();
        Reject(GovernanceRevisionPolicy.Evaluate(Context(), Source(), meeting, UnitSnapshot(), request),
            GovernanceRevisionFailure.InvalidDates);
    }

    [Theory]
    [InlineData("blank-reason")]
    [InlineData("missing-authority")]
    [InlineData("authority-control")]
    [InlineData("long-title")]
    [InlineData("blank-decision")]
    [InlineData("long-code")]
    public void Invalid_content_is_rejected(string invalid)
    {
        var request = invalid switch
        {
            "blank-reason" => Request() with { Reason = "   " },
            "missing-authority" => Request() with { ExternalAuthorityReference = null },
            "authority-control" => Request() with { ExternalAuthorityReference = "A\n123" },
            "long-title" => Request() with { Title = new string('x', 161) },
            "blank-decision" => Request() with { DecisionText = "" },
            _ => Request() with { Code = new string('A', 81) }
        };
        Reject(GovernanceRevisionPolicy.Evaluate(Context(), Source(), MeetingSnapshot(), UnitSnapshot(), request),
            invalid == "long-code" ? GovernanceRevisionFailure.InvalidReference : GovernanceRevisionFailure.InvalidContent);
    }

    [Fact]
    public void Missing_trusted_context_and_mismatched_meeting_are_rejected()
    {
        Reject(GovernanceRevisionPolicy.Evaluate(Context() with { ActorId = Guid.Empty }, Source(),
            MeetingSnapshot(), UnitSnapshot(), Request()), GovernanceRevisionFailure.InvalidContext);
        Reject(GovernanceRevisionPolicy.Evaluate(Context(), Source(), MeetingSnapshot(),
            UnitSnapshot(), Request() with { MeetingId = Next }), GovernanceRevisionFailure.InvalidReference);
    }

    private static void Reject(GovernanceRevisionResult result, GovernanceRevisionFailure expected)
    {
        Assert.False(result.Accepted);
        Assert.Null(result.Plan);
        Assert.Equal<GovernanceRevisionFailure?>(expected, result.Failure);
    }
}
