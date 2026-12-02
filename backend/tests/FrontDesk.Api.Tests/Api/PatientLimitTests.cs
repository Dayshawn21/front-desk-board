using System.Net;
using System.Net.Http.Json;

namespace FrontDesk.Api.Tests.Api;

// The patient side's rate limits, now on the server
// (docs/specs/patient-auth-server.md, criteria 6, 7, 17 and 19). Each is a
// count of recent tries in a 15-minute window; while locked, nothing is
// checked and tries aren't counted. The clock is the "security" clock.
public sealed class PatientLimitTests : IDisposable
{
    private readonly ManualClock _clock = new();
    private readonly ApiFactory _factory;

    public PatientLimitTests() => _factory = Patients.Factory(_clock);

    public void Dispose() => _factory.Dispose();

    private async Task WrongPasswords(string email, int count)
    {
        for (var i = 0; i < count; i++)
        {
            // From different addresses, so only the per-email count applies.
            var response = await _factory.SignInResponse(email, "wrong-password", ip: $"10.1.0.{i + 1}");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    // ── Sign-in, per email (6) ──

    [Fact]
    public async Task Five_wrong_passwords_lock_the_email_even_for_the_right_one()
    {
        await WrongPasswords(Patients.Owen, 5);

        var response = await _factory.SignInResponse(Patients.Owen, ip: "10.1.1.1");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("Too many tries. Try again in 15 minutes, or reset your password.", await response.Detail());
    }

    [Fact]
    public async Task The_lock_lifts_15_minutes_after_the_oldest_try()
    {
        await WrongPasswords(Patients.Owen, 5);
        _clock.Advance(TimeSpan.FromMinutes(14));

        var stillLocked = await _factory.SignInResponse(Patients.Owen, ip: "10.1.1.1");
        Assert.Equal("Too many tries. Try again in 1 minute, or reset your password.", await stillLocked.Detail());

        _clock.Advance(TimeSpan.FromMinutes(1.5));
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, ip: "10.1.1.2")).StatusCode);
    }

    [Fact]
    public async Task Tries_while_locked_dont_keep_it_locked()
    {
        await WrongPasswords(Patients.Owen, 5);
        for (var i = 0; i < 3; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(4));
            await _factory.SignInResponse(Patients.Owen, "wrong-password", ip: $"10.1.2.{i + 1}");
        }

        _clock.Advance(TimeSpan.FromMinutes(4)); // 16 minutes after the first five
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, ip: "10.1.1.3")).StatusCode);
    }

    [Fact]
    public async Task A_good_sign_in_clears_the_count()
    {
        await WrongPasswords(Patients.Owen, 4);
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, ip: "10.1.1.4")).StatusCode);

        await WrongPasswords(Patients.Owen, 4);
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, ip: "10.1.1.5")).StatusCode);
    }

    [Fact]
    public async Task Unknown_emails_lock_the_same_way()
    {
        await WrongPasswords("nobody@example.com", 5);

        var response = await _factory.SignInResponse("nobody@example.com", "wrong-password", ip: "10.1.1.6");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task One_emails_lock_doesnt_touch_another()
    {
        await WrongPasswords(Patients.Owen, 5);
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Grace, ip: "10.1.1.7")).StatusCode);
    }

    // ── Per IP (7) ──

    [Fact]
    public async Task Twenty_tries_from_one_address_and_the_next_is_429()
    {
        const string ip = "203.0.113.7";
        for (var i = 0; i < 20; i++)
        {
            // Spread over sign-in, sign-up and forgot password, and over emails,
            // so only the per-IP count can be what stops the 21st.
            var response = (i % 3) switch
            {
                0 => await _factory.SignInResponse($"guess{i}@example.com", "wrong-password", ip),
                1 => await _factory.SignUpResponse(Patients.NewPatient($"new{i}@example.com"), ip),
                _ => await _factory.Client(ip: ip).PostAsJsonAsync("/api/patient/forgot-password", new { email = $"x{i}@example.com" }),
            };
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }

        var refused = await _factory.SignInResponse(Patients.Owen, ip: ip);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("Too many sign-in attempts from your network. Try again in 15 minutes.", await refused.Detail());
        Assert.True(refused.Headers.RetryAfter?.Delta > TimeSpan.FromMinutes(14));

        // Another address is unaffected, and the right password still works there.
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, ip: "203.0.113.8")).StatusCode);

        _clock.Advance(TimeSpan.FromMinutes(15.5));
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, ip: ip)).StatusCode);
    }

    [Fact]
    public async Task Signed_in_pages_dont_count_against_the_address()
    {
        const string ip = "203.0.113.9";
        var token = await _factory.SignIn(Patients.Owen);
        var client = _factory.Client(token, ip);
        for (var i = 0; i < 25; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/patient/me?date=2026-11-17")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, ip: ip)).StatusCode);
    }

    // ── Reset emails, per address (17) ──

    [Fact]
    public async Task Three_reset_emails_per_address_then_nothing_is_sent()
    {
        for (var i = 0; i < 4; i++)
        {
            var response = await _factory.Client(ip: $"10.2.0.{i + 1}")
                .PostAsJsonAsync("/api/patient/forgot-password", new { email = Patients.Owen });
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode); // the same answer every time
        }

        Assert.Equal(3, (await _factory.Inbox()).Length);

        _clock.Advance(TimeSpan.FromMinutes(16));
        await _factory.Client(ip: "10.2.1.1").PostAsJsonAsync("/api/patient/forgot-password", new { email = Patients.Owen });
        Assert.Equal(4, (await _factory.Inbox()).Length);
    }

    // ── Change password, per patient (19) ──

    [Fact]
    public async Task Five_wrong_current_passwords_lock_change_password()
    {
        var client = _factory.Client(await _factory.SignIn(Patients.Owen));
        for (var i = 0; i < 5; i++)
        {
            var wrong = await client.PostAsJsonAsync("/api/patient/change-password", new { current = "wrong-password", next = "brand-new-pass" });
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }

        var locked = await client.PostAsJsonAsync("/api/patient/change-password", new { current = Patients.DemoPassword, next = "brand-new-pass" });

        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, ip: "10.3.0.1")).StatusCode); // unchanged

        _clock.Advance(TimeSpan.FromMinutes(16));
        var after = await client.PostAsJsonAsync("/api/patient/change-password", new { current = Patients.DemoPassword, next = "brand-new-pass" });
        Assert.Equal(HttpStatusCode.NoContent, after.StatusCode);
    }
}
