using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using FrontDesk.Api.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FrontDesk.Api.Auth;

// Patient sign-in (docs/specs/patient-auth-server.md). Separate from staff
// sign-in and registered whatever Auth:Mode is: a patient sends
// "Authorization: Bearer fdp_…", a random token the API handed out at sign-in.
// The database keeps only the token's SHA-256, so a copy of the table can't
// sign anyone in. A patient principal carries only a "patient" claim, never
// the role and practice the staff routes need.
public class PatientSessionHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "PatientSession";
    public const string Policy = "Patient";
    public const string PatientClaim = "patient";
    public const string SessionClaim = "patient_session";
    public const string TokenPrefix = "fdp_";

    public static readonly TimeSpan IdleLimit = TimeSpan.FromHours(8);
    public static readonly TimeSpan AgeLimit = TimeSpan.FromDays(7);

    // "Last used" is written at most this often, so parallel requests don't
    // all write the same row.
    private static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(1);

    public const string SignedOut = "Please sign in again.";

    // The bearer token, if the request carries a patient session token.
    public static string? TokenFrom(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        const string bearer = "Bearer ";
        if (!header.StartsWith(bearer, StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[bearer.Length..].Trim();
        return token.StartsWith(TokenPrefix, StringComparison.Ordinal) ? token : null;
    }

    public static bool IsPatientToken(HttpRequest request) => TokenFrom(request) is not null;

    public static string NewToken() => TokenPrefix + Secrets.NewToken();

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = TokenFrom(Request);
        if (token is null) return AuthenticateResult.NoResult();

        var db = Context.RequestServices.GetRequiredService<FrontDeskDb>();
        var now = Context.RequestServices.GetRequiredKeyedService<TimeProvider>(SecurityClock.Key).GetUtcNow().ToUnixTimeMilliseconds();
        var hash = Secrets.Hash(token);

        var session = await db.PatientSessions.FirstOrDefaultAsync(s => s.TokenHash == hash);
        if (session is null) return AuthenticateResult.Fail(SignedOut);
        if (now - session.LastSeenAtMs > IdleLimit.TotalMilliseconds || now - session.CreatedAtMs > AgeLimit.TotalMilliseconds)
        {
            await db.PatientSessions.Where(s => s.TokenHash == hash).ExecuteDeleteAsync();
            return AuthenticateResult.Fail(SignedOut);
        }
        if (now - session.LastSeenAtMs > TouchEvery.TotalMilliseconds)
        {
            await db.PatientSessions.Where(s => s.TokenHash == hash)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAtMs, now));
        }

        var identity = new ClaimsIdentity(
            [new Claim(PatientClaim, session.PatientId), new Claim(SessionClaim, hash)], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    // Every refusal says the same thing, so the page can show "sign in again".
    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        await Results.Problem(statusCode: StatusCodes.Status401Unauthorized, detail: SignedOut).ExecuteAsync(Context);
    }
}

// The clock for sessions, reset links and rate limits: the real one, even
// when Demo:Now stops the schedule's clock (which would never let a lock or a
// session run out). A keyed TimeProvider so the tests can move it.
public static class SecurityClock
{
    public const string Key = "security";

    public static long NowMs(this TimeProvider clock) => clock.GetUtcNow().ToUnixTimeMilliseconds();
}

public static class Secrets
{
    // 256 random bits, URL-safe.
    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
