using Microsoft.AspNetCore.Authentication;
using MSALAWI.Application.Access;

namespace MSALAWI.Presentation.Api.Security;

// Only the explicitly configured bearer authentication scheme is trusted.
public sealed class HttpVerifiedIdentityContext(IHttpContextAccessor accessor) : IVerifiedIdentityContext
{
    public const string Scheme = "InstitutionalBearer";

    public VerifiedIdentity? GetIdentity()
    {
        var context = accessor.HttpContext;
        if (context is null) return null;
        var result = context.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult;
        if (result?.Succeeded != true || result.Ticket?.AuthenticationScheme != Scheme)
            return null;
        var principal = result.Principal;
        if (principal is null || principal.Identity?.IsAuthenticated != true) return null;
        var issuers = principal.FindAll("iss").ToArray();
        var subjects = principal.FindAll("sub").ToArray();
        if (issuers.Length != 1 || subjects.Length != 1 ||
            string.IsNullOrWhiteSpace(issuers[0].Value) || string.IsNullOrWhiteSpace(subjects[0].Value))
            return null;
        return new VerifiedIdentity(issuers[0].Value, subjects[0].Value);
    }
}
