using MSALAWI.Application.Correspondence;
using Xunit;

namespace MSALAWI.Application.Tests;

public sealed class LetterheadPdfIntakePolicyTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherTenant = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Actor = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Upload = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Draft = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static PdfStationeryContext Context() => new(Tenant,Actor,true,true);
    private static PdfStationeryIntakeInput Input() => new(Upload,true);
    private static PdfStationeryInspection Inspection() => new(Tenant,Upload,true,4096,1,595.28m,841.89m,
        PdfStationeryScan.Clean,PdfStationeryRisk.None,new string('A',64),true,210,297,new string('B',64));

    [Theory]
    [InlineData(595,842)]
    [InlineData(596,841)]
    public void Existing_ordinary_A4_PDF_can_prepare_an_unapproved_draft(int width,int height)
    {
        var result = LetterheadPdfIntakePolicy.Prepare(Context(),Draft,Input(),
            Inspection() with { EffectiveWidthPt=width, EffectiveHeightPt=height });
        Assert.True(result.Accepted);
        var plan = Assert.IsType<PdfStationeryDraftPlan>(result.Plan);
        Assert.Equal(Tenant,plan.TenantId);
        Assert.Equal(Actor,plan.PreparedBy);
        Assert.Equal(Upload,plan.UploadId);
        Assert.Equal(Draft,plan.DraftTemplateId);
        Assert.Equal(210,plan.WidthMm);
        Assert.Equal(297,plan.HeightMm);
        Assert.Equal(new string('a',64),plan.SourceSha256);
        Assert.Equal(new string('b',64),plan.BackgroundSha256);
        Assert.Equal(new LetterheadContentInsets(45,20,30,20),plan.SuggestedContentInsets);
        Assert.True(plan.RequiresLayoutReview);
    }

    [Fact]
    public void Lets_a_manager_adjust_the_writing_area_without_redesigning_the_paper()
    {
        var insets = new LetterheadContentInsets(60,15,35,15);
        var result = LetterheadPdfIntakePolicy.Prepare(Context(),Draft,Input() with { ContentInsets=insets },Inspection());
        Assert.True(result.Accepted);
        Assert.Equal(insets,result.Plan!.SuggestedContentInsets);
        Assert.True(result.Plan.RequiresLayoutReview);
    }

    [Theory]
    [InlineData("no-membership", PdfStationeryIntakeFailure.InvalidContext)]
    [InlineData("untrusted-actor", PdfStationeryIntakeFailure.InvalidContext)]
    [InlineData("no-permission", PdfStationeryIntakeFailure.Denied)]
    [InlineData("other-tenant", PdfStationeryIntakeFailure.WrongUpload)]
    [InlineData("different-upload", PdfStationeryIntakeFailure.WrongUpload)]
    [InlineData("no-blank-consent", PdfStationeryIntakeFailure.UnconfirmedBlankStationery)]
    [InlineData("not-pdf", PdfStationeryIntakeFailure.InvalidFormat)]
    [InlineData("empty", PdfStationeryIntakeFailure.InvalidFileSize)]
    [InlineData("too-large", PdfStationeryIntakeFailure.InvalidFileSize)]
    [InlineData("multi-page", PdfStationeryIntakeFailure.NonSinglePage)]
    [InlineData("no-pages", PdfStationeryIntakeFailure.NonSinglePage)]
    [InlineData("letter", PdfStationeryIntakeFailure.NonA4Portrait)]
    [InlineData("landscape", PdfStationeryIntakeFailure.NonA4Portrait)]
    [InlineData("absurd-size", PdfStationeryIntakeFailure.NonA4Portrait)]
    [InlineData("scan-pending", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("scan-failed", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("risk-encrypted", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("risk-active", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("risk-embedded", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("risk-external", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("risk-form", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("risk-geometry", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("unknown-risk", PdfStationeryIntakeFailure.UnsafeDocument)]
    [InlineData("not-normalized", PdfStationeryIntakeFailure.BackgroundNotReady)]
    [InlineData("wrong-normalized-size", PdfStationeryIntakeFailure.BackgroundNotReady)]
    [InlineData("source-hash", PdfStationeryIntakeFailure.InvalidFingerprint)]
    [InlineData("background-hash", PdfStationeryIntakeFailure.InvalidFingerprint)]
    [InlineData("empty-draft", PdfStationeryIntakeFailure.InvalidRequest)]
    [InlineData("negative-inset", PdfStationeryIntakeFailure.InvalidContentArea)]
    [InlineData("no-writing-height", PdfStationeryIntakeFailure.InvalidContentArea)]
    [InlineData("no-writing-width", PdfStationeryIntakeFailure.InvalidContentArea)]
    public void Rejects_unsafe_or_unusable_imports(string scenario,PdfStationeryIntakeFailure failure)
    {
        var context=Context();
        var input=Input();
        var inspect=Inspection();
        var draft=Draft;
        switch (scenario)
        {
            case "no-membership": context=context with { ActiveMembership=false }; break;
            case "untrusted-actor": context=context with { ActorId=Guid.Empty }; break;
            case "no-permission": context=context with { CanManageTemplates=false }; break;
            case "other-tenant": inspect=inspect with { TenantId=OtherTenant }; break;
            case "different-upload": inspect=inspect with { UploadId=Draft }; break;
            case "no-blank-consent": input=input with { BlankStationeryConfirmed=false }; break;
            case "not-pdf": inspect=inspect with { ValidPdf=false }; break;
            case "empty": inspect=inspect with { SourceBytes=0 }; break;
            case "too-large": inspect=inspect with { SourceBytes=LetterheadPdfIntakePolicy.MaxUploadBytes+1 }; break;
            case "multi-page": inspect=inspect with { PageCount=2 }; break;
            case "no-pages": inspect=inspect with { PageCount=0 }; break;
            case "letter": inspect=inspect with { EffectiveWidthPt=612,EffectiveHeightPt=792 }; break;
            case "landscape": inspect=inspect with { EffectiveWidthPt=842,EffectiveHeightPt=595 }; break;
            case "absurd-size": inspect=inspect with { EffectiveWidthPt=decimal.MaxValue }; break;
            case "scan-pending": inspect=inspect with { Scan=PdfStationeryScan.Pending }; break;
            case "scan-failed": inspect=inspect with { Scan=PdfStationeryScan.Failed }; break;
            case "risk-encrypted": inspect=inspect with { Risk=PdfStationeryRisk.Encrypted }; break;
            case "risk-active": inspect=inspect with { Risk=PdfStationeryRisk.ActiveContent }; break;
            case "risk-embedded": inspect=inspect with { Risk=PdfStationeryRisk.EmbeddedFiles }; break;
            case "risk-external": inspect=inspect with { Risk=PdfStationeryRisk.ExternalReferences }; break;
            case "risk-form": inspect=inspect with { Risk=PdfStationeryRisk.InteractiveForms }; break;
            case "risk-geometry": inspect=inspect with { Risk=PdfStationeryRisk.UnsafeGeometry }; break;
            case "unknown-risk": inspect=inspect with { Risk=(PdfStationeryRisk)128 }; break;
            case "not-normalized": inspect=inspect with { BackgroundReady=false }; break;
            case "wrong-normalized-size": inspect=inspect with { BackgroundHeightMm=296 }; break;
            case "source-hash": inspect=inspect with { SourceSha256=null }; break;
            case "background-hash": inspect=inspect with { BackgroundSha256=new string('z',64) }; break;
            case "empty-draft": draft=Guid.Empty; break;
            case "negative-inset": input=input with { ContentInsets=new(-1,20,30,20) }; break;
            case "no-writing-height": input=input with { ContentInsets=new(120,20,120,20) }; break;
            case "no-writing-width": input=input with { ContentInsets=new(45,90,30,90) }; break;
        }
        var result=LetterheadPdfIntakePolicy.Prepare(context,draft,input,inspect);
        Assert.False(result.Accepted);
        Assert.Null(result.Plan);
        Assert.Equal<PdfStationeryIntakeFailure?>(failure,result.Failure);
    }
}
