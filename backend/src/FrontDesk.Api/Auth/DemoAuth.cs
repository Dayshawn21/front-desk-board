using System.Security.Claims;
using System.Text.Encodings.Web;
using FrontDesk.Api.Data;
using FrontDesk.Api.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace FrontDesk.Api.Auth;

// Stand-in sign-in for the demo, like the React app's "pick a user" page:
// the request names a demo staff user in the X-Demo-User header, with no
// password. NOT security. With Auth:Mode set to Cognito this scheme isn't
// registered at all and Cognito access tokens are used instead (CognitoAuth);
// the endpoints only read the claims below, so they don't change.
public class DemoAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Demo";
    public const string Header = "X-Demo-User";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Header, out var values))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var user = Seed.Users.FirstOrDefault(u => u.Id == values.ToString());
        if (user is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Unknown demo user."));
        }

        var identity = new ClaimsIdentity(CurrentUser.ClaimsFor(user), SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

// Who is calling, read from the claims (whichever scheme signed them in).
public record CurrentUser(string Id, string Name, Role Role, string PracticeId)
{
    public const string PracticeClaim = "practice";

    public static IEnumerable<Claim> ClaimsFor(StaffUser user) =>
    [
        new(ClaimTypes.NameIdentifier, user.Id),
        new(ClaimTypes.Name, user.Name),
        new(ClaimTypes.Role, user.Role.ToString()),
        new(PracticeClaim, user.PracticeId),
    ];

    public static CurrentUser From(ClaimsPrincipal principal) => new(
        principal.FindFirstValue(ClaimTypes.NameIdentifier)!,
        principal.FindFirstValue(ClaimTypes.Name)!,
        Enum.Parse<Role>(principal.FindFirstValue(ClaimTypes.Role)!),
        principal.FindFirstValue(PracticeClaim)!);

    public bool Can(Permission permission) => Permissions.Can(Role, permission);

    // Staff work in their home practice; only the office manager can switch.
    public bool CanUse(string practiceId) => practiceId == PracticeId || Can(Permission.SwitchPractice);
}
