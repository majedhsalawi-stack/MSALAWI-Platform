namespace MSALAWI.Application.Correspondence;

public enum LetterheadUse { OfficialLetter = 1, RegistrationCover = 2 }

public sealed record LetterheadSelection(Guid TemplateId, int Version, LetterheadUse Use);

// The template snapshot must come from the tenant's trusted, versioned template
// store, never from a browser or a submitted document. The hash identifies the
// complete approved visual asset bundle (including its layout and identity).
public sealed record LetterheadTemplateSnapshot(
    Guid TenantId, Guid TemplateId, int Version, bool Active, bool Approved,
    int WidthMm, int HeightMm, string? AssetSha256);

public sealed record LetterheadBinding(
    Guid TemplateId, int Version, LetterheadUse Use,
    int WidthMm, int HeightMm, string AssetSha256);

public static class CorrespondenceLetterheadPolicy
{
    public const int A4WidthMm = 210;
    public const int A4HeightMm = 297;

    public static bool TryBind(Guid tenantId, CorrespondenceDirection direction,
        LetterheadSelection? selection, LetterheadTemplateSnapshot? template,
        out LetterheadBinding? binding)
    {
        binding = null;
        if (tenantId == Guid.Empty || !Enum.IsDefined(direction))
            return false;
        // Metadata-only intake is permitted, and never silently attaches a template.
        if (selection is null)
            return template is null;
        if (template is null || template.TenantId != tenantId ||
            selection.TemplateId == Guid.Empty || template.TemplateId != selection.TemplateId ||
            selection.Version < 1 || template.Version != selection.Version ||
            !template.Active || !template.Approved ||
            template.WidthMm != A4WidthMm || template.HeightMm != A4HeightMm ||
            !Enum.IsDefined(selection.Use) ||
            (direction == CorrespondenceDirection.Inbound && selection.Use == LetterheadUse.OfficialLetter))
            return false;

        // Preserve an incoming document as received. A tenant's A4 letterhead
        // can accompany it as a cover, not impersonate the original sender.
        var hash = template.AssetSha256;
        if (hash is null || hash.Length != 64 || hash.Any(c => !Uri.IsHexDigit(c)))
            return false;

        binding = new LetterheadBinding(template.TemplateId, template.Version,
            selection.Use, A4WidthMm, A4HeightMm, hash.ToLowerInvariant());
        return true;
    }
}
