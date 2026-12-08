using System.Globalization;
using System.Net;
using FrontDesk.Api.Data;
using FrontDesk.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FrontDesk.Api.Auth;

public record Limit(int Tries, TimeSpan Window);

// The patient side's per-account rate limits, kept in the database (the
// LimitTries table) so they hold across restarts and instances. Each limit
// counts recent tries under a key such as "sign-in:owen.hart@example.com",
// stored as its SHA-256. Once a key has `Tries` within `Window`, it's locked
// until the oldest of those is `Window` old. While locked nothing is checked
// and tries aren't counted, so the lock doesn't keep growing. Two tries in
// flight at the same moment can both be checked before either is counted, so
// a limit can be passed by the number of requests in flight at once; the
// per-IP gate bounds that.
public class PatientLimits(FrontDeskDb db, [FromKeyedServices(SecurityClock.Key)] TimeProvider clock)
{
    private static readonly TimeSpan FifteenMinutes = TimeSpan.FromMinutes(15);
    public static readonly Limit SignIn = new(5, FifteenMinutes); // wrong passwords, per email
    public static readonly Limit ChangePassword = new(5, FifteenMinutes); // wrong current passwords, per patient
    public static readonly Limit ResetEmail = new(3, FifteenMinutes); // reset emails, per address

    // Minutes until the key unlocks, or 0 if it isn't locked.
    public async Task<int> LockedForMinutes(string key, Limit limit)
    {
        var now = clock.NowMs();
        var recent = await Recent(Secrets.Hash(key), limit, now);
        if (recent.Count < limit.Tries) return 0;
        var unlocksAt = recent[^limit.Tries] + (long)limit.Window.TotalMilliseconds;
        return Math.Max(1, (int)Math.Ceiling((unlocksAt - now) / 60_000.0));
    }

    public async Task Record(string key, Limit limit)
    {
        var hash = Secrets.Hash(key);
        var now = clock.NowMs();
        var cutoff = now - (long)limit.Window.TotalMilliseconds;
        await db.LimitTries.Where(t => t.KeyHash == hash && t.AtMs <= cutoff).ExecuteDeleteAsync();
        db.LimitTries.Add(new LimitTry { KeyHash = hash, AtMs = now });
        await db.SaveChangesAsync();
    }

    public async Task Clear(string key)
    {
        var hash = Secrets.Hash(key);
        await db.LimitTries.Where(t => t.KeyHash == hash).ExecuteDeleteAsync();
    }

    public static string TooManyTries(int minutes) =>
        $"Too many tries. Try again in {Plural(minutes)}, or reset your password.";

    public static string Plural(int minutes) =>
        minutes == 1 ? "1 minute" : $"{minutes.ToString(CultureInfo.InvariantCulture)} minutes";

    private async Task<List<long>> Recent(string hash, Limit limit, long now)
    {
        var cutoff = now - (long)limit.Window.TotalMilliseconds;
        return await db.LimitTries.Where(t => t.KeyHash == hash && t.AtMs > cutoff)
            .OrderBy(t => t.AtMs).ThenBy(t => t.Id).Select(t => t.AtMs).ToListAsync();
    }
}

// Port of server/signInGate.ts: at most 20 sign-in, sign-up and
// forgot-password requests per IP address in 15 minutes, against one
// attacker trying many accounts. In memory, so per instance and forgotten on
// restart (the Azure demo runs one instance; a shared store such as Redis is
// the next step for more). IPs are kept in memory only, never logged.
public class PatientIpGate([FromKeyedServices(SecurityClock.Key)] TimeProvider clock)
{
    public static readonly Limit PerIp = new(20, TimeSpan.FromMinutes(15));
    private const int MaxTrackedIps = 10_000;

    private readonly Dictionary<string, List<long>> _tries = new();
    private readonly LinkedList<string> _order = new(); // oldest-active first, for the size cap
    private readonly Lock _lock = new();

    // Records a try for this IP; returns ms until it may try again, or 0.
    public long Attempt(IPAddress? ip)
    {
        var key = ip?.ToString() ?? "unknown";
        var now = clock.NowMs();
        var window = (long)PerIp.Window.TotalMilliseconds;
        lock (_lock)
        {
            var recent = _tries.TryGetValue(key, out var times) ? times.Where(t => t > now - window).ToList() : [];
            if (recent.Count >= PerIp.Tries)
            {
                _tries[key] = recent;
                return recent[^PerIp.Tries] + window - now; // refused tries aren't counted
            }
            recent.Add(now);
            _tries[key] = recent;
            _order.Remove(key);
            _order.AddLast(key);
            while (_order.Count > MaxTrackedIps)
            {
                _tries.Remove(_order.First!.Value);
                _order.RemoveFirst();
            }
            return 0;
        }
    }

    public static IResult TooMany(long waitMs)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(waitMs / 60_000.0));
        return new RetryAfter(
            Results.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                detail: $"Too many sign-in attempts from your network. Try again in {PatientLimits.Plural(minutes)}."),
            (int)Math.Ceiling(waitMs / 1000.0));
    }

    private sealed class RetryAfter(IResult inner, int seconds) : IResult, IStatusCodeHttpResult
    {
        public int? StatusCode => StatusCodes.Status429TooManyRequests;

        public Task ExecuteAsync(HttpContext context)
        {
            context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            return inner.ExecuteAsync(context);
        }
    }
}

// Patient passwords: ASP.NET Core Identity's hasher (salted PBKDF2, its
// default iteration count), without the rest of Identity.
public static class PatientPasswords
{
    public const int MinLength = 8;
    public const int MaxLength = 128; // so a huge password can't tie up the hasher

    private static readonly PasswordHasher<PatientAccount> Hasher = new();

    // Checked against when the email has no account, so a wrong email takes
    // as long as a wrong password and timing doesn't say who has an account.
    private static readonly Lazy<string> Decoy = new(() => Hash(Secrets.NewToken()));

    public static string Hash(string password) => Hasher.HashPassword(null!, password);

    public static bool Matches(string? hash, string password)
    {
        var result = Hasher.VerifyHashedPassword(null!, hash ?? Decoy.Value, password);
        return hash is not null && result != PasswordVerificationResult.Failed;
    }

    // The page's message for a new password that won't do, or null.
    public static string? Problem(string password) => password.Length switch
    {
        < MinLength => "Use a password of at least 8 characters.",
        > MaxLength => "Use a password of at most 128 characters.",
        _ => null,
    };
}
