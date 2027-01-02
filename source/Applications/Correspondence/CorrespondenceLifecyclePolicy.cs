namespace MSALAWI.Application.Correspondence;

public enum CorrespondenceDirection { Inbound = 1, Outbound = 2, Internal = 3 }
public enum CorrespondenceClassification { Standard = 1, Confidential = 2 }
public enum CorrespondenceState
{
    Draft = 1, Registered, Assigned, InReview, Approved, Closed, Archived
}
public enum CorrespondenceAction
{
    CreateDraft = 1, Register, Route, StartReview, ReturnForCorrection,
    Transfer, Approve, Close, Archive
}
[Flags]
public enum CorrespondencePermission
{
    None = 0, CreateDraft = 1, Register = 2, Route = 4, Review = 8,
    Approve = 16, Close = 32, Archive = 64, AccessConfidential = 128,
    UseOfficialLetterhead = 256
}
public enum CorrespondenceFailure
{
    InvalidContext, WrongContext, Denied, InvalidRequest, InvalidContent,
    InvalidLetterhead, InvalidTarget, StaleRecord, InvalidTransition,
    InvalidTime, SeparationOfDuties
}

// Trusted context and snapshots must be resolved server-side. Inactive
// membership/unit and ungranted permissions cannot be supplied by clients.
public sealed record CorrespondenceActorContext(
    Guid TenantId, Guid ActorId, Guid UnitId, bool ActiveMembership,
    bool ActiveUnit, CorrespondencePermission Permissions, DateTimeOffset Now);

public sealed record CorrespondenceUnitSnapshot(Guid TenantId, Guid UnitId, bool Active);

public sealed record CorrespondenceDraftInput(
    CorrespondenceDirection Direction, CorrespondenceClassification Classification,
    string? Subject, string? ExternalReference, string? DocumentText,
    LetterheadSelection? Letterhead);

public sealed record CorrespondenceSnapshot(
    Guid TenantId, Guid CorrespondenceId, CorrespondenceDirection Direction,
    CorrespondenceClassification Classification, CorrespondenceState State,
    Guid ResponsibleUnitId, Guid CreatedBy, int Version, DateTimeOffset ChangedAtUtc);

public sealed record CorrespondenceTransitionInput(
    Guid CorrespondenceId, int ExpectedVersion, CorrespondenceAction Action,
    Guid? TargetUnitId = null, string? Reason = null);

// Audit metadata deliberately excludes subject, message body, external
// reference, letterhead data and correction reason.
public sealed record CorrespondenceAuditPlan(
    Guid TenantId, Guid CorrespondenceId, Guid ActorId, Guid ActorUnitId,
    CorrespondenceAction Action, CorrespondenceState? PreviousState,
    CorrespondenceState NewState, Guid? PreviousUnitId, Guid NewUnitId,
    int RecordVersion, DateTimeOffset OccurredAtUtc);

public sealed record CorrespondenceDraftPlan(
    CorrespondenceSnapshot Record, string Subject, string? ExternalReference,
    string? DocumentText, LetterheadBinding? Letterhead, CorrespondenceAuditPlan Audit);

public sealed record CorrespondenceTransitionPlan(
    int ExpectedVersion, CorrespondenceSnapshot Next, string? RestrictedReason,
    bool AllocateRegistrationNumber, CorrespondenceAuditPlan Audit);

public sealed record CorrespondenceDecision<T>(T? Plan, CorrespondenceFailure? Failure) where T : class
{
    public bool Accepted => Plan is not null && Failure is null;
}

// Pure preparation policy, not an authorization token, database transaction,
// digital signature, delivery service or PDF renderer. Persistence must repeat
// identity, ACL, version and unit checks under consistent concurrency control.
public static class CorrespondenceLifecyclePolicy
{
    public static CorrespondenceDecision<CorrespondenceDraftPlan> PrepareDraft(
        CorrespondenceActorContext context, Guid newId, CorrespondenceDraftInput input,
        LetterheadTemplateSnapshot? template = null)
    {
        if (!ValidContext(context))
            return Reject<CorrespondenceDraftPlan>(CorrespondenceFailure.InvalidContext);
        if (newId == Guid.Empty || !Enum.IsDefined(input.Direction) || !Enum.IsDefined(input.Classification))
            return Reject<CorrespondenceDraftPlan>(CorrespondenceFailure.InvalidRequest);
        if (!Has(context, CorrespondencePermission.CreateDraft) || !CanAccess(context, input.Classification) ||
            (input.Letterhead is not null && !Has(context, CorrespondencePermission.UseOfficialLetterhead)))
            return Reject<CorrespondenceDraftPlan>(CorrespondenceFailure.Denied);
        if (!TryText(input.Subject, 1, 250, false, out var subject) ||
            !TryOptionalText(input.ExternalReference, 120, false, out var externalReference) ||
            !TryOptionalText(input.DocumentText, 12000, true, out var documentText))
            return Reject<CorrespondenceDraftPlan>(CorrespondenceFailure.InvalidContent);
        if (!CorrespondenceLetterheadPolicy.TryBind(context.TenantId, input.Direction,
                input.Letterhead, template, out var binding))
            return Reject<CorrespondenceDraftPlan>(CorrespondenceFailure.InvalidLetterhead);

        var record = new CorrespondenceSnapshot(context.TenantId, newId, input.Direction,
            input.Classification, CorrespondenceState.Draft, context.UnitId, context.ActorId,
            1, context.Now.ToUniversalTime());
        return Accept(new CorrespondenceDraftPlan(record, subject, externalReference,
            documentText, binding, Audit(context, null, record, CorrespondenceAction.CreateDraft)));
    }

    public static CorrespondenceDecision<CorrespondenceTransitionPlan> PrepareTransition(
        CorrespondenceActorContext context, CorrespondenceSnapshot source,
        CorrespondenceTransitionInput input, CorrespondenceUnitSnapshot? target = null)
    {
        if (!ValidContext(context))
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.InvalidContext);
        if (source.TenantId != context.TenantId ||
            (target is not null && target.TenantId != context.TenantId))
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.WrongContext);

        if (source.CorrespondenceId == Guid.Empty || source.ResponsibleUnitId == Guid.Empty ||
            source.CreatedBy == Guid.Empty || source.Version < 1 || source.ChangedAtUtc == default ||
            input.CorrespondenceId == Guid.Empty || input.ExpectedVersion < 1 ||
            !Enum.IsDefined(source.Direction) || !Enum.IsDefined(source.Classification) ||
            !Enum.IsDefined(source.State) || !Enum.IsDefined(input.Action) ||
            input.Action == CorrespondenceAction.CreateDraft)
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.InvalidRequest);
        if (source.ResponsibleUnitId != context.UnitId || !CanAccess(context, source.Classification) ||
            !Has(context, PermissionFor(input.Action)))
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.Denied);

        if (source.CorrespondenceId != input.CorrespondenceId ||
            source.Version != input.ExpectedVersion || source.Version == int.MaxValue)
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.StaleRecord);
        if (context.Now < source.ChangedAtUtc)
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.InvalidTime);

        var nextState = NextState(source.State, input.Action);
        if (nextState is null)
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.InvalidTransition);
        if (input.Action == CorrespondenceAction.Approve && source.CreatedBy == context.ActorId)
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.SeparationOfDuties);

        var nextUnit = source.ResponsibleUnitId;
        if (input.Action is CorrespondenceAction.Route or CorrespondenceAction.Transfer)
        {
            if (target is null || input.TargetUnitId is null || target.UnitId == Guid.Empty ||
                input.TargetUnitId.Value != target.UnitId || !target.Active ||
                (input.Action == CorrespondenceAction.Transfer && target.UnitId == source.ResponsibleUnitId))
                return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.InvalidTarget);
            nextUnit = target.UnitId;
        }
        else if (input.TargetUnitId is not null || target is not null)
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.InvalidTarget);

        string? reason = null;
        if (input.Action is CorrespondenceAction.Transfer or CorrespondenceAction.ReturnForCorrection)
        {
            if (!TryText(input.Reason, 3, 500, true, out var normalizedReason))
                return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.InvalidContent);
            reason = normalizedReason;
        }
        else if (!string.IsNullOrWhiteSpace(input.Reason))
            return Reject<CorrespondenceTransitionPlan>(CorrespondenceFailure.InvalidRequest);

        var next = source with
        {
            State = nextState.Value,
            ResponsibleUnitId = nextUnit,
            Version = source.Version + 1,
            ChangedAtUtc = context.Now.ToUniversalTime()
        };
        return Accept(new CorrespondenceTransitionPlan(source.Version, next, reason,
            input.Action == CorrespondenceAction.Register, Audit(context, source, next, input.Action)));
    }

    private static CorrespondencePermission PermissionFor(CorrespondenceAction action) => action switch
    {
        CorrespondenceAction.Register => CorrespondencePermission.Register,
        CorrespondenceAction.Route or CorrespondenceAction.Transfer => CorrespondencePermission.Route,
        CorrespondenceAction.StartReview or CorrespondenceAction.ReturnForCorrection => CorrespondencePermission.Review,
        CorrespondenceAction.Approve => CorrespondencePermission.Approve,
        CorrespondenceAction.Close => CorrespondencePermission.Close,
        CorrespondenceAction.Archive => CorrespondencePermission.Archive,
        _ => CorrespondencePermission.None
    };

    private static CorrespondenceState? NextState(CorrespondenceState state, CorrespondenceAction action) =>
        (state, action) switch
        {
            (CorrespondenceState.Draft, CorrespondenceAction.Register) => CorrespondenceState.Registered,
            (CorrespondenceState.Registered, CorrespondenceAction.Route) => CorrespondenceState.Assigned,
            (CorrespondenceState.Assigned, CorrespondenceAction.StartReview) => CorrespondenceState.InReview,
            (CorrespondenceState.InReview, CorrespondenceAction.ReturnForCorrection) => CorrespondenceState.Assigned,
            (CorrespondenceState.Assigned or CorrespondenceState.InReview, CorrespondenceAction.Transfer) => CorrespondenceState.Assigned,
            (CorrespondenceState.InReview, CorrespondenceAction.Approve) => CorrespondenceState.Approved,
            (CorrespondenceState.Approved, CorrespondenceAction.Close) => CorrespondenceState.Closed,
            (CorrespondenceState.Closed, CorrespondenceAction.Archive) => CorrespondenceState.Archived,
            _ => null
        };

    private static bool ValidContext(CorrespondenceActorContext context) =>
        context.TenantId != Guid.Empty && context.ActorId != Guid.Empty &&
        context.UnitId != Guid.Empty && context.ActiveMembership && context.ActiveUnit && context.Now != default;

    private static bool Has(CorrespondenceActorContext context, CorrespondencePermission permission) =>
        permission != CorrespondencePermission.None && (context.Permissions & permission) == permission;

    private static bool CanAccess(CorrespondenceActorContext context, CorrespondenceClassification classification) =>
        classification == CorrespondenceClassification.Standard ||
        classification == CorrespondenceClassification.Confidential && Has(context, CorrespondencePermission.AccessConfidential);

    private static CorrespondenceAuditPlan Audit(CorrespondenceActorContext context,
        CorrespondenceSnapshot? prior, CorrespondenceSnapshot next, CorrespondenceAction action) =>
        new(next.TenantId, next.CorrespondenceId, context.ActorId, context.UnitId, action,
            prior?.State, next.State, prior?.ResponsibleUnitId, next.ResponsibleUnitId,
            next.Version, next.ChangedAtUtc);

    private static bool TryText(string? input, int min, int max, bool multiline, out string normalized)
    {
        normalized = input?.Trim() ?? string.Empty;
        return normalized.Length >= min && normalized.Length <= max &&
            !normalized.Any(c => char.IsControl(c) && !(multiline && c is '\r' or '\n' or '\t'));
    }

    private static bool TryOptionalText(string? input, int max, bool multiline, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(input)) return true;
        if (!TryText(input, 1, max, multiline, out var value)) return false;
        normalized = value;
        return true;
    }

    private static CorrespondenceDecision<T> Reject<T>(CorrespondenceFailure failure) where T : class =>
        new(null, failure);
    private static CorrespondenceDecision<T> Accept<T>(T plan) where T : class => new(plan, null);
}
