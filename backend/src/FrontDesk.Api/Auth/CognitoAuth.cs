using System.Security.Claims;
using FrontDesk.Api.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace FrontDesk.Api.Auth;

// Real sign-in: Amazon Cognito access tokens, sent as
// "Authorization: Bearer <token>". The signature, issuer and expiry are
// checked against the user pool's published keys; then the token must be an
// access token issued to this app's client.
//
// Who may do what lives in Cognito groups, because access tokens carry
// groups but not custom attributes:
//   - one role group:     front-desk, provider or office-manager
//   - one practice group: practice-<id>, e.g. practice-maple
// Signed in but missing either (or with two of a kind): 403, not 401.
public static class CognitoAuth
{
    public const string SchemeName = JwtBearerDefaults.AuthenticationScheme;
    public const string PracticeGroupPrefix = "practice-";

    public static readonly IReadOnlyDictionary<string, Role> RoleGroups = new Dictionary<string, Role>
    {
        ["front-desk"] = Role.FrontDesk,
        ["provider"] = Role.Provider,
        ["office-manager"] = Role.OfficeManager,
    };

    public static AuthenticationBuilder AddCognito(this AuthenticationBuilder builder, IConfiguration config)
    {
        var settings = CognitoSettings.From(config);
        return builder.AddJwtBearer(SchemeName, options =>
        {
            options.Authority = settings.Issuer;
            options.MapInboundClaims = false; // keep Cognito's claim names as they are
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = settings.Issuer,
                ValidateIssuer = true,
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(1),
                // Access tokens have no "aud"; client_id is checked below.
                ValidateAudience = false,
            };
            options.Events = new JwtBearerEvents
            {
                // A patient session (fdp_…) is not a Cognito token: leave it
                // to PatientSessionHandler instead of trying to validate it.
                OnMessageReceived = context =>
                {
                    if (PatientSessionHandler.IsPatientToken(context.Request)) context.NoResult();
                    return Task.CompletedTask;
                },
                OnTokenValidated = context =>
                {
                    var principal = context.Principal!;
                    if (principal.FindFirstValue("token_use") != "access")
                    {
                        context.Fail("Send the access token, not the ID token.");
                    }
                    else if (principal.FindFirstValue("client_id") != settings.ClientId)
                    {
                        context.Fail("The token was issued to another app.");
                    }
                    else
                    {
                        principal.AddIdentity(new ClaimsIdentity(StaffClaims(principal)));
                    }
                    return Task.CompletedTask;
                },
            };
        });
    }

    // Turns the token's sub, username and groups into the claims CurrentUser
    // reads. Leaves out role or practice when the groups don't name exactly
    // one of each, so the authorization policy answers 403.
    public static IEnumerable<Claim> StaffClaims(ClaimsPrincipal principal)
    {
        var groups = principal.FindAll("cognito:groups").Select(c => c.Value).ToList();
        yield return new Claim(ClaimTypes.NameIdentifier, principal.FindFirstValue("sub") ?? "");
        yield return new Claim(ClaimTypes.Name, principal.FindFirstValue("username") ?? "");

        var roles = groups.Where(RoleGroups.ContainsKey).Select(g => RoleGroups[g]).Distinct().ToList();
        if (roles.Count == 1) yield return new Claim(ClaimTypes.Role, roles[0].ToString());

        var practices = groups
            .Where(g => g.StartsWith(PracticeGroupPrefix, StringComparison.Ordinal) && g.Length > PracticeGroupPrefix.Length)
            .Select(g => g[PracticeGroupPrefix.Length..])
            .Distinct()
            .ToList();
        if (practices.Count == 1) yield return new Claim(CurrentUser.PracticeClaim, practices[0]);
    }
}

public record CognitoSettings(string Region, string UserPoolId, string ClientId)
{
    public string Issuer => $"https://cognito-idp.{Region}.amazonaws.com/{UserPoolId}";

    public static CognitoSettings From(IConfiguration config)
    {
        var section = config.GetSection("Cognito");
        string Required(string key) => section[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Auth:Mode is Cognito: set Cognito:{key}.");
        return new CognitoSettings(Required("Region"), Required("UserPoolId"), Required("ClientId"));
    }
}
