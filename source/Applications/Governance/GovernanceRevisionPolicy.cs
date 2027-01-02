namespace MSALAWI.Application.Governance;

// A pure planning contract. All snapshots/context must eventually be resolved
// server-side under live authorization and a consistent transaction. This
// policy neither authorizes nor persists a revision.
public enum GovernanceRevisionKind { Correction = 1, Supersession = 2 }

public enum GovernanceRevisionFailure
{
    InvalidContext,
    InvalidRequest,
    WrongContext,
    StaleRecord,
    InvalidReference,
    InvalidResponsibility,
    InvalidDates,
    InvalidContent
}

public sealed record GovernanceRevisionContext(Guid TenantId, Guid ActorId, DateTimeOffset RecordedAt);
public sealed record GovernanceResolutionSnapshot(
    Guid TenantId, Guid RootResolutionId, Guid RecordId, int LineageVersion,
    int RecordVersion, int Progress, bool IsCurrent);
public sealed record GovernanceMeetingSnapshot(Guid TenantId, Guid MeetingId, DateOnly MeetingDate);
public sealed record GovernanceUnitSnapshot(Guid TenantId, Guid UnitId, bool Active);

// The request is deliberately not an authority or a snapshot.
public sealed record GovernanceRevisionRequest(
    Guid NewRecordId, Guid SourceRecordId, int ExpectedLineageVersion, int ExpectedRecordVersion,
    GovernanceRevisionKind Kind, Guid MeetingId, Guid ResponsibleUnitId, DateOnly DueDate,
    string? Code, string? Title, string? DecisionText, string? ExternalAuthorityReference, string? Reason);

public sealed record GovernanceRevisionPlan(
    Guid TenantId, Guid RootResolutionId, Guid PreviousRecordId, Guid NewRecordId, int LineageVersion,
    int ExpectedPreviousRecordVersion, GovernanceRevisionKind Kind, Guid MeetingId, Guid ResponsibleUnitId,
    DateOnly DueDate, string Code, string Title, string DecisionText, string ExternalAuthorityReference,
    string Reason, Guid RecordedBy, DateTimeOffset RecordedAt, int PriorProgress, int NewProgress);

public sealed record GovernanceRevisionResult(GovernanceRevisionPlan? Plan, GovernanceRevisionFailure? Failure)
{
    public bool Accepted => Plan is not null && Failure is null;
}

public static class GovernanceRevisionPolicy
{
    private static readonly DateOnly EarliestMeeting = new(1900, 1, 1);

    // No I/O, side effects, clock access, mutation, or assumption of approval.
    public static GovernanceRevisionResult Evaluate(
        GovernanceRevisionContext context, GovernanceResolutionSnapshot source,
        GovernanceMeetingSnapshot meeting, GovernanceUnitSnapshot unit, GovernanceRevisionRequest request)
    {
        if (context.TenantId == Guid.Empty || context.ActorId == Guid.Empty ||
            context.RecordedAt == default)
            return Reject(GovernanceRevisionFailure.InvalidContext);

        if (source.TenantId != context.TenantId || meeting.TenantId != context.TenantId ||
            unit.TenantId != context.TenantId)
            return Reject(GovernanceRevisionFailure.WrongContext);

        if (source.RootResolutionId == Guid.Empty || source.RecordId == Guid.Empty ||
            source.LineageVersion < 1 || source.RecordVersion < 1 ||
            source.Progress is < 0 or > 100 ||
            (source.LineageVersion == 1) != (source.RootResolutionId == source.RecordId) ||
            request.NewRecordId == Guid.Empty || request.NewRecordId == source.RecordId ||
            request.NewRecordId == source.RootResolutionId ||
            request.SourceRecordId == Guid.Empty ||
            request.ExpectedLineageVersion < 1 || request.ExpectedRecordVersion < 1 ||
            request.Kind is not (GovernanceRevisionKind.Correction or GovernanceRevisionKind.Supersession))
            return Reject(GovernanceRevisionFailure.InvalidRequest);

        if (!source.IsCurrent || request.SourceRecordId != source.RecordId ||
            request.ExpectedLineageVersion != source.LineageVersion ||
            request.ExpectedRecordVersion != source.RecordVersion || source.LineageVersion == int.MaxValue)
            return Reject(GovernanceRevisionFailure.StaleRecord);

        if (meeting.MeetingId == Guid.Empty || request.MeetingId != meeting.MeetingId)
            return Reject(GovernanceRevisionFailure.InvalidReference);
        if (unit.UnitId == Guid.Empty || request.ResponsibleUnitId != unit.UnitId || !unit.Active)
            return Reject(GovernanceRevisionFailure.InvalidResponsibility);

        var recordedAt = context.RecordedAt.ToUniversalTime();
        var recordedDate = DateOnly.FromDateTime(recordedAt.UtcDateTime);
        if (meeting.MeetingDate < EarliestMeeting || meeting.MeetingDate > recordedDate ||
            request.DueDate < meeting.MeetingDate)
            return Reject(GovernanceRevisionFailure.InvalidDates);

        var rawCode = request.Code?.Trim() ?? string.Empty;
        // Restrict the input alphabet before case conversion; do not alias
        // non-ASCII lookalikes to ASCII codes.
        if (rawCode.Length is < 1 or > 80 || !IsAsciiAlphanumeric(rawCode[0]) ||
            rawCode.Any(c => !IsAsciiAlphanumeric(c) && c is not ('.' or '_' or '-')))
            return Reject(GovernanceRevisionFailure.InvalidReference);
        var code = rawCode.ToUpperInvariant();

        if (!TryText(request.Title, 1, 160, false, out var title) ||
            !TryText(request.DecisionText, 1, 2000, true, out var decision) ||
            !TryText(request.ExternalAuthorityReference, 3, 160, false, out var authority) ||
            !TryText(request.Reason, 3, 500, true, out var reason))
            return Reject(GovernanceRevisionFailure.InvalidContent);

        // Progress from the predecessor remains historical, never implicitly carried
        // to the new revision. Even 100% does not attest to approval or cancellation.
        return new GovernanceRevisionResult(new GovernanceRevisionPlan(
            context.TenantId, source.RootResolutionId, source.RecordId, request.NewRecordId,
            source.LineageVersion + 1, source.RecordVersion, request.Kind, meeting.MeetingId, unit.UnitId,
            request.DueDate, code, title, decision, authority, reason,
            context.ActorId, recordedAt, source.Progress, 0), null);
    }

    private static bool IsAsciiAlphanumeric(char c) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9';

    private static bool TryText(string? value, int min, int max, bool multiline, out string normalized)
    {
        normalized = value?.Trim() ?? string.Empty;
        return normalized.Length >= min && normalized.Length <= max &&
            !normalized.Any(c => char.IsControl(c) && !(multiline && c is '\n' or '\r' or '\t'));
    }

    private static GovernanceRevisionResult Reject(GovernanceRevisionFailure failure) => new(null, failure);
}
