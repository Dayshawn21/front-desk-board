using System.Net;
using System.Net.Http.Json;

namespace FrontDesk.Api.Tests.Api;

// Patient accounts and sessions on the server (docs/specs/patient-auth-server.md):
// sign up, sign in, sign out, session expiry, forgot / reset / change password,
// and what is stored. Numbers refer to the spec's acceptance criteria.
public sealed class PatientAuthTests : IDisposable
{
    private readonly ManualClock _clock = new();
    private readonly ApiFactory _factory;

    public PatientAuthTests() => _factory = Patients.Factory(_clock);

    public void Dispose() => _factory.Dispose();

    private Task<HttpResponseMessage> Me(string? token) =>
        _factory.Client(token).GetAsync("/api/patient/me?date=2026-11-17");

    // ── Sign up (1, 2, 3) ──

    [Fact]
    public async Task Sign_up_creates_the_patient_in_their_practice_and_signs_them_in()
    {
        var token = await _factory.SignUp("avery.quinn@example.com");

        var me = await (await Me(token)).Json();
        Assert.Equal("Avery", me.GetProperty("patient").GetProperty("firstName").GetString());
        Assert.Equal("avery.quinn@example.com", me.GetProperty("patient").GetProperty("email").GetString());
        Assert.Equal("maple", me.GetProperty("practice").GetProperty("id").GetString());
        Assert.Equal(0, me.GetProperty("visits").GetArrayLength());

        // The desk sees the new patient on their practice's list, and only there.
        var maple = await (await _factory.As("u-rosa").GetAsync("/api/practices/maple/schedule?date=2026-11-17")).Json();
        Assert.Contains(maple.GetProperty("patients").EnumerateArray(), p => p.GetProperty("lastName").GetString() == "Quinn");
        var riverbend = await (await _factory.As("u-theo").GetAsync("/api/practices/riverbend/schedule?date=2026-11-17")).Json();
        Assert.DoesNotContain(riverbend.GetProperty("patients").EnumerateArray(), p => p.GetProperty("lastName").GetString() == "Quinn");
    }

    [Theory]
    [InlineData("avery.quinn@example.com")]
    [InlineData("  Avery.Quinn@EXAMPLE.com ")]
    [InlineData("owen.hart@example.com")] // a seeded demo login
    public async Task A_taken_email_in_any_case_is_409(string email)
    {
        await _factory.SignUp("avery.quinn@example.com");

        var response = await _factory.SignUpResponse(Patients.NewPatient(email));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("An account with that email already exists. Sign in instead.", await response.Detail());
    }

    [Fact]
    public async Task Two_sign_ups_racing_for_one_email_make_one_account()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            _factory.Client(ip: $"10.0.0.{i + 1}").PostAsJsonAsync("/api/patient/sign-up", Patients.NewPatient("race@example.com"))));

        await Http.AssertNoServerErrors(responses);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Single(_factory.Column("PatientAccounts", "Email"), e => e == "race@example.com");
    }

    public static TheoryData<string, string, string, string, string, string, string> BadSignUps => new()
    {
        { "nowhere", "Avery", "Quinn", "a@example.com", "555-0199", "new-password-1", "Choose your dental office." },
        { "maple", " ", "Quinn", "a@example.com", "555-0199", "new-password-1", "Enter your first and last name." },
        { "maple", new string('A', 51), "Quinn", "a@example.com", "555-0199", "new-password-1", "Enter your first and last name." },
        { "maple", "Avery", "Quinn", "a@example.com", "555-01", "new-password-1", "Enter a phone number we can reach you on." },
        { "maple", "Avery", "Quinn", "not-an-email", "555-0199", "new-password-1", "Enter an email like name@example.com." },
        { "maple", "Avery", "Quinn", "a@example.com", "555-0199", "short", "Use a password of at least 8 characters." },
        { "maple", "Avery", "Quinn", "a@example.com", "555-0199", new string('x', 129), "Use a password of at most 128 characters." },
        // Demo mode: a shared server, so only made-up addresses.
        { "maple", "Avery", "Quinn", "avery@gmail.com", "555-0199", "new-password-1", "On this demo, use a made-up email ending in @example.com." },
    };

    [Theory]
    [MemberData(nameof(BadSignUps))]
    public async Task Bad_sign_up_details_are_400_with_the_mocks_message(
        string practiceId, string firstName, string lastName, string email, string phone, string password, string message)
    {
        var response = await _factory.SignUpResponse(new { practiceId, firstName, lastName, email, phone, dateOfBirth = "1991-04-23", password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await response.Detail());
        Assert.DoesNotContain(_factory.Column("PatientAccounts", "Email"), e => e is "a@example.com" or "avery@gmail.com");
    }

    // ── Sign in (4, 5) ──

    [Fact]
    public async Task A_demo_patient_signs_in_with_the_published_password()
    {
        var token = await _factory.SignIn(Patients.Owen);

        Assert.StartsWith("fdp_", token);
        var me = await (await Me(token)).Json();
        Assert.Equal("Owen", me.GetProperty("patient").GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task Sign_in_ignores_case_and_spaces_in_the_email()
    {
        var response = await _factory.SignInResponse("  Owen.Hart@Example.COM ");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(Patients.Owen, "wrong-password")]
    [InlineData("nobody@example.com", Patients.DemoPassword)]
    public async Task A_wrong_password_and_an_unknown_email_get_the_same_answer(string email, string password)
    {
        var response = await _factory.SignInResponse(email, password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("That email and password don't match.", await response.Detail());
    }

    // ── Sign out and sessions (8, 9, 10) ──

    [Fact]
    public async Task Signing_out_ends_the_session_and_doing_it_again_is_fine()
    {
        var token = await _factory.SignIn(Patients.Owen);
        var client = _factory.Client(token);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/patient/sign-out", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Me(token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/patient/sign-out", null)).StatusCode);
    }

    [Fact]
    public async Task Signing_out_one_session_leaves_the_others()
    {
        var phone = await _factory.SignIn(Patients.Owen);
        var laptop = await _factory.SignIn(Patients.Owen);

        await _factory.Client(phone).PostAsync("/api/patient/sign-out", null);

        Assert.Equal(HttpStatusCode.OK, (await Me(laptop)).StatusCode);
    }

    [Fact]
    public async Task A_session_unused_for_8_hours_ends()
    {
        var token = await _factory.SignIn(Patients.Owen);

        _clock.Advance(TimeSpan.FromHours(7.9));
        Assert.Equal(HttpStatusCode.OK, (await Me(token)).StatusCode); // used: the 8 hours start again
        _clock.Advance(TimeSpan.FromHours(7.9));
        Assert.Equal(HttpStatusCode.OK, (await Me(token)).StatusCode);
        _clock.Advance(TimeSpan.FromHours(8.1));

        var response = await Me(token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Please sign in again.", await response.Detail());
    }

    [Fact]
    public async Task A_session_ends_7_days_after_sign_in_however_much_it_is_used()
    {
        var token = await _factory.SignIn(Patients.Owen);
        for (var hour = 0; hour < 7 * 24 - 4; hour += 4)
        {
            _clock.Advance(TimeSpan.FromHours(4));
            Assert.Equal(HttpStatusCode.OK, (await Me(token)).StatusCode);
        }

        _clock.Advance(TimeSpan.FromHours(5));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Me(token)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fdp_")]
    [InlineData("fdp_not-a-real-session")]
    [InlineData("eyJhbGciOiJSUzI1NiJ9.e30.c2ln")] // a JWT, not a patient session
    public async Task Patient_routes_need_a_live_patient_session(string? token)
    {
        var client = _factory.Client(string.IsNullOrEmpty(token) ? null : token);
        if (token == "") client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer");

        var responses = new[]
        {
            await client.GetAsync("/api/patient/me?date=2026-11-17"),
            await client.GetAsync("/api/patient/visits/a-04"),
            await client.PostAsJsonAsync("/api/patient/visits", new { practiceId = "maple", type = "exam", start = "2026-11-17T12:00:00" }),
            await client.PostAsJsonAsync("/api/patient/visits/a-04/check-in", new { arrived = true }),
            await client.PostAsJsonAsync("/api/patient/change-password", new { current = Patients.DemoPassword, next = "another-pass-1" }),
        };
        // Sign-out isn't in the list: the spec answers 204 for a session that
        // has already ended (Signing_out_ends_the_session_and_doing_it_again_is_fine).

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
    }

    [Fact]
    public async Task A_staff_demo_header_is_not_a_patient_session()
    {
        var response = await _factory.As("u-rosa").GetAsync("/api/patient/me?date=2026-11-17");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Forgot and reset password (17, 18) ──

    private Task<HttpResponseMessage> Forgot(string email, string? ip = null) =>
        _factory.Client(ip: ip).PostAsJsonAsync("/api/patient/forgot-password", new { email });

    private Task<HttpResponseMessage> Reset(string token, string password) =>
        _factory.Client().PostAsJsonAsync("/api/patient/reset-password", new { token, password });

    [Fact]
    public async Task Forgot_password_emails_a_link_to_an_account()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Forgot(Patients.Owen)).StatusCode);

        var email = Assert.Single(await _factory.Inbox());
        Assert.Equal(Patients.Owen, email.GetProperty("to").GetString());
        Assert.Equal("Reset your password", email.GetProperty("subject").GetString());
        Assert.Contains("Maple Street Dental", email.GetProperty("body").GetString());
        Assert.StartsWith("/patient/reset-password?token=", email.GetProperty("link").GetString());
    }

    [Fact]
    public async Task Forgot_password_for_an_unknown_email_answers_the_same_and_sends_nothing()
    {
        var response = await Forgot("nobody@example.com");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await _factory.Inbox());
    }

    [Fact]
    public async Task A_reset_link_sets_the_password_and_signs_out_everywhere()
    {
        var before = await _factory.SignIn(Patients.Owen);
        await Forgot(Patients.Owen);
        var link = await _factory.NewestResetToken();

        Assert.Equal(HttpStatusCode.NoContent, (await Reset(link, "brand-new-pass")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Me(before)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.SignInResponse(Patients.Owen)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, "brand-new-pass")).StatusCode);
    }

    [Fact]
    public async Task A_reset_link_works_once()
    {
        await Forgot(Patients.Owen);
        var link = await _factory.NewestResetToken();
        await Reset(link, "brand-new-pass");

        var again = await Reset(link, "another-new-pass");

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("This reset link has expired or was already used. Ask for a new one.", await again.Detail());
    }

    [Fact]
    public async Task Two_tabs_using_one_reset_link_at_once_change_the_password_once()
    {
        await Forgot(Patients.Owen);
        var link = await _factory.NewestResetToken();

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Reset(link, $"racing-pass-{i}")));

        await Http.AssertNoServerErrors(responses);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_reset_link_expires_after_30_minutes()
    {
        await Forgot(Patients.Owen);
        var link = await _factory.NewestResetToken();
        _clock.Advance(TimeSpan.FromMinutes(31));

        var response = await Reset(link, "brand-new-pass");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen)).StatusCode);
    }

    [Fact]
    public async Task A_newer_reset_link_replaces_the_older_one()
    {
        await Forgot(Patients.Owen);
        var older = await _factory.NewestResetToken();
        await Forgot(Patients.Owen);

        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(older, "brand-new-pass")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Reset(await _factory.NewestResetToken(), "brand-new-pass")).StatusCode);
    }

    [Theory]
    [InlineData("not-a-real-link")]
    [InlineData("")]
    public async Task An_unknown_reset_link_is_refused(string link)
    {
        var response = await Reset(link, "brand-new-pass");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("This reset link has expired or was already used. Ask for a new one.", await response.Detail());
    }

    [Fact]
    public async Task A_reset_needs_a_password_of_8_characters()
    {
        await Forgot(Patients.Owen);
        var response = await Reset(await _factory.NewestResetToken(), "short");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Use a password of at least 8 characters.", await response.Detail());
    }

    // ── Change password (19) ──

    private static Task<HttpResponseMessage> Change(HttpClient client, string current, string next) =>
        client.PostAsJsonAsync("/api/patient/change-password", new { current, next });

    [Fact]
    public async Task Changing_the_password_keeps_this_session_and_ends_the_others()
    {
        var other = await _factory.SignIn(Patients.Owen);
        var mine = await _factory.SignIn(Patients.Owen);

        var response = await Change(_factory.Client(mine), Patients.DemoPassword, "brand-new-pass");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Me(mine)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Me(other)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen, "brand-new-pass")).StatusCode);
    }

    [Theory]
    [InlineData("wrong-password", "brand-new-pass", "Your current password isn't right.")]
    [InlineData(Patients.DemoPassword, "short", "Use a password of at least 8 characters.")]
    [InlineData(Patients.DemoPassword, Patients.DemoPassword, "Choose a new password that is different from the current one.")]
    public async Task A_refused_change_is_400_and_changes_nothing(string current, string next, string message)
    {
        var token = await _factory.SignIn(Patients.Owen);

        var response = await Change(_factory.Client(token), current, next);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await response.Detail());
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen)).StatusCode);
    }

    // ── Demo reset (21) ──

    [Fact]
    public async Task Demo_reset_drops_sign_ups_sessions_and_mail_and_brings_back_the_seed_logins()
    {
        var newcomer = await _factory.SignUp("avery.quinn@example.com");
        var owen = await _factory.SignIn(Patients.Owen);
        await Forgot(Patients.Owen);
        await Reset(await _factory.NewestResetToken(), "brand-new-pass");
        for (var i = 0; i < 5; i++) await _factory.SignInResponse(Patients.Grace, "wrong-password");

        Assert.Equal(HttpStatusCode.NoContent, (await _factory.As("u-theo").PostAsync("/api/demo/reset", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Me(newcomer)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Me(owen)).StatusCode);
        Assert.Empty(await _factory.Inbox());
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Owen)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _factory.SignInResponse(Patients.Grace)).StatusCode); // lock gone
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.SignInResponse("avery.quinn@example.com", "new-password-1")).StatusCode);
    }

    // ── What is stored (22) ──

    [Fact]
    public async Task No_password_token_link_or_email_key_is_stored_in_clear()
    {
        var token = await _factory.SignUp("avery.quinn@example.com");
        await Forgot("avery.quinn@example.com");
        var link = await _factory.NewestResetToken();
        await _factory.SignInResponse("typo@example.com", "wrong-password");

        var hashes = _factory.Column("PatientAccounts", "PasswordHash");
        Assert.DoesNotContain(hashes, h => h.Contains("new-password-1", StringComparison.Ordinal));
        Assert.All(hashes, h => Assert.True(h.Length >= 60, "a PasswordHasher hash (salt and subkey, base64)"));

        var sessionHashes = _factory.Column("PatientSessions", "TokenHash");
        Assert.DoesNotContain(token, sessionHashes);
        Assert.DoesNotContain(token["fdp_".Length..], sessionHashes);
        Assert.All(sessionHashes, h => Assert.Matches("^[0-9a-f]{64}$", h));

        var resetHashes = _factory.Column("PasswordResets", "TokenHash");
        Assert.DoesNotContain(link, resetHashes);
        Assert.All(resetHashes, h => Assert.Matches("^[0-9a-f]{64}$", h));

        var limitKeys = _factory.Column("LimitTries", "KeyHash");
        Assert.NotEmpty(limitKeys);
        Assert.DoesNotContain(limitKeys, k => k.Contains("typo", StringComparison.Ordinal));
        Assert.All(limitKeys, k => Assert.Matches("^[0-9a-f]{64}$", k));
    }
}
