namespace MSALAWI.Application.Correspondence;

public enum PdfStationeryScan { Pending = 0, Clean = 1, Rejected = 2, Failed = 3 }

[Flags]
public enum PdfStationeryRisk
{
    None = 0, Encrypted = 1, ActiveContent = 2, EmbeddedFiles = 4,
    ExternalReferences = 8, InteractiveForms = 16, UnsafeGeometry = 32
}

public enum PdfStationeryIntakeFailure
{
    InvalidContext, Denied, WrongUpload, InvalidRequest, UnconfirmedBlankStationery,
    InvalidFormat, InvalidFileSize, NonSinglePage, NonA4Portrait, UnsafeDocument,
    BackgroundNotReady, InvalidFingerprint, InvalidContentArea
}

// Resolved from current institutional authorization, not from request fields.
public sealed record PdfStationeryContext(
    Guid TenantId, Guid ActorId, bool ActiveMembership, bool CanManageTemplates);

// Produced exclusively by the isolated server-side PDF inspection/normalization
// pipeline. Dimensions describe the effective, visible page box after rotation;
// Risk includes malformed/ambiguous page geometry. No browser metadata is trusted.
public sealed record PdfStationeryInspection(
    Guid TenantId, Guid UploadId, bool ValidPdf, long SourceBytes, int PageCount,
    decimal EffectiveWidthPt, decimal EffectiveHeightPt, PdfStationeryScan Scan,
    PdfStationeryRisk Risk, string? SourceSha256, bool BackgroundReady,
    int BackgroundWidthMm, int BackgroundHeightMm, string? BackgroundSha256);

public sealed record LetterheadContentInsets(decimal TopMm, decimal RightMm, decimal BottomMm, decimal LeftMm);

public sealed record PdfStationeryIntakeInput(
    Guid UploadId, bool BlankStationeryConfirmed, LetterheadContentInsets? ContentInsets = null);

public sealed record PdfStationeryDraftPlan(
    Guid TenantId, Guid DraftTemplateId, Guid UploadId, Guid PreparedBy,
    string SourceSha256, string BackgroundSha256, int WidthMm, int HeightMm,
    LetterheadContentInsets SuggestedContentInsets)
{
    // Import never approves, publishes, or signs a template. This is a draft
    // requiring a visual check of the writing area and authorized approval.
    public bool RequiresLayoutReview => true;
}

public sealed record PdfStationeryIntakeDecision(PdfStationeryDraftPlan? Plan, PdfStationeryIntakeFailure? Failure)
{
    public bool Accepted => Plan is not null && Failure is null;
}

/// <summary>
/// Prepares a PDF-backed official stationery draft after trusted inspection.
/// This pure policy does NOT parse, scan, store, sanitize or render PDFs.
/// </summary>
public static class LetterheadPdfIntakePolicy
{
    public const long MaxUploadBytes = 10 * 1024 * 1024;
    private const decimal PointsPerMm = 72m / 25.4m;
    private const decimal DimensionTolerancePt = PointsPerMm; // 1 mm for ordinary A4 export rounding
    public static LetterheadContentInsets DefaultContentInsets => new(45, 20, 30, 20);

    public static PdfStationeryIntakeDecision Prepare(
        PdfStationeryContext context, Guid newDraftTemplateId,
        PdfStationeryIntakeInput input, PdfStationeryInspection inspection)
    {
        if (context.TenantId == Guid.Empty || context.ActorId == Guid.Empty || !context.ActiveMembership)
            return Reject(PdfStationeryIntakeFailure.InvalidContext);
        if (!context.CanManageTemplates)
            return Reject(PdfStationeryIntakeFailure.Denied);
        if (input.UploadId == Guid.Empty || newDraftTemplateId == Guid.Empty ||
            input.UploadId == newDraftTemplateId)
            return Reject(PdfStationeryIntakeFailure.InvalidRequest);
        if (inspection.TenantId != context.TenantId || inspection.UploadId != input.UploadId)
            return Reject(PdfStationeryIntakeFailure.WrongUpload);
        if (!input.BlankStationeryConfirmed)
            return Reject(PdfStationeryIntakeFailure.UnconfirmedBlankStationery);
        if (!inspection.ValidPdf)
            return Reject(PdfStationeryIntakeFailure.InvalidFormat);
        if (inspection.SourceBytes < 1 || inspection.SourceBytes > MaxUploadBytes)
            return Reject(PdfStationeryIntakeFailure.InvalidFileSize);
        if (inspection.PageCount != 1)
            return Reject(PdfStationeryIntakeFailure.NonSinglePage);

        var expectedWidth = CorrespondenceLetterheadPolicy.A4WidthMm * PointsPerMm;
        var expectedHeight = CorrespondenceLetterheadPolicy.A4HeightMm * PointsPerMm;
        // Bounded comparisons avoid arbitrary decimal subtraction overflow.
        if (inspection.EffectiveWidthPt < expectedWidth - DimensionTolerancePt ||
            inspection.EffectiveWidthPt > expectedWidth + DimensionTolerancePt ||
            inspection.EffectiveHeightPt < expectedHeight - DimensionTolerancePt ||
            inspection.EffectiveHeightPt > expectedHeight + DimensionTolerancePt)
            return Reject(PdfStationeryIntakeFailure.NonA4Portrait);
        if (inspection.Scan != PdfStationeryScan.Clean || inspection.Risk != PdfStationeryRisk.None)
            return Reject(PdfStationeryIntakeFailure.UnsafeDocument);
        if (!inspection.BackgroundReady || inspection.BackgroundWidthMm != CorrespondenceLetterheadPolicy.A4WidthMm ||
            inspection.BackgroundHeightMm != CorrespondenceLetterheadPolicy.A4HeightMm)
            return Reject(PdfStationeryIntakeFailure.BackgroundNotReady);
        if (!ValidHash(inspection.SourceSha256) || !ValidHash(inspection.BackgroundSha256))
            return Reject(PdfStationeryIntakeFailure.InvalidFingerprint);

        var insets = input.ContentInsets ?? DefaultContentInsets;
        if (!ValidInsets(insets))
            return Reject(PdfStationeryIntakeFailure.InvalidContentArea);

        return new(new PdfStationeryDraftPlan(context.TenantId,newDraftTemplateId,input.UploadId,
            context.ActorId,inspection.SourceSha256!.ToLowerInvariant(),
            inspection.BackgroundSha256!.ToLowerInvariant(),
            CorrespondenceLetterheadPolicy.A4WidthMm, CorrespondenceLetterheadPolicy.A4HeightMm, insets),null);
    }

    private static bool ValidHash(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool ValidInsets(LetterheadContentInsets insets) =>
        insets.TopMm is >= 10 and <= 180 && insets.BottomMm is >= 10 and <= 180 &&
        insets.RightMm is >= 10 and <= 100 && insets.LeftMm is >= 10 and <= 100 &&
        insets.LeftMm + insets.RightMm <= CorrespondenceLetterheadPolicy.A4WidthMm - 60 &&
        insets.TopMm + insets.BottomMm <= CorrespondenceLetterheadPolicy.A4HeightMm - 80;

    private static PdfStationeryIntakeDecision Reject(PdfStationeryIntakeFailure failure) => new(null,failure);
}
