namespace MSALAWI.Application.Governance;

// Only the proposed change is caller input. The writer generates the new ID,
// resolves the actor/tenant snapshots, and records server time independently.
public sealed record GovernanceRevisionWriteInput(
    Guid SourceRecordId, int ExpectedLineageVersion, int ExpectedRecordVersion,
    GovernanceRevisionKind Kind, Guid MeetingId, Guid ResponsibleUnitId, DateOnly DueDate,
    string? Code, string? Title, string? DecisionText, string? ExternalAuthorityReference, string? Reason);

public enum GovernanceRevisionWriteStatus { Created, Denied, Invalid, Conflict }

public sealed record GovernanceRevisionWriteResult(
    GovernanceRevisionWriteStatus Status, Guid? ResolutionId = null, GovernanceRevisionFailure? Failure = null);
