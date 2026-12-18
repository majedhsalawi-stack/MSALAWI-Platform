using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using MSALAWI.Application.Access;

namespace MSALAWI.Presentation.Api.Security;

public static class InstitutionalAuthentication
{
    public static void AddInstitutionalAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var authority = configuration["Authentication:Authority"];
        var audience = configuration["Authentication:Audience"];
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(audience))
            throw new InvalidOperationException("HTTPS authentication authority and audience are required.");

        services.AddAuthentication(HttpVerifiedIdentityContext.Scheme)
            .AddJwtBearer(HttpVerifiedIdentityContext.Scheme, options =>
            {
                options.Authority = authority;
                options.Audience = audience;
                options.RequireHttpsMetadata = true;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.FromMinutes(1)
                };
            });
        services.AddHttpContextAccessor();
        services.AddScoped<IVerifiedIdentityContext, HttpVerifiedIdentityContext>();
        services.AddAuthorization();
    }
}
