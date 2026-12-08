using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using FrontDesk.Api.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace FrontDesk.Api.Tests.Api;

// The API with Auth:Mode = Cognito. The tests play the user pool: they sign
// tokens with their own RSA key (RS256, as Cognito does) and hand the API that
// key in place of the pool's published one, so nothing calls AWS.
public sealed class CognitoAuthTests : IDisposable
{
    private const string Region = "us-east-2";
    private const string PoolId = "us-east-2_TestPool";
    private const string ClientId = "test-client-id";
    private const string Issuer = $"https://cognito-idp.{Region}.amazonaws.com/{PoolId}";
    private const string Maple = "/api/practices/maple";

    private static readonly RsaSecurityKey PoolKey = NewKey("pool-key");

    private readonly ApiFactory _factory = new(
        new Dictionary<string, string>
        {
            ["Auth:Mode"] = "Cognito",
            ["Cognito:Region"] = Region,
            ["Cognito:UserPoolId"] = PoolId,
            ["Cognito:ClientId"] = ClientId,
        },
        services => services.PostConfigure<JwtBearerOptions>(CognitoAuth.SchemeName, options =>
        {
            var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
            configuration.SigningKeys.Add(PoolKey);
            // No call to Cognito for its keys: this configuration stands in.
            options.Configuration = configuration;
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        }));

    public void Dispose() => _factory.Dispose();

    private static RsaSecurityKey NewKey(string id) => new(RSA.Create(2048)) { KeyId = id };

    private static string Token(
        string[]? groups = null,
        string tokenUse = "access",
        string clientId = ClientId,
        string issuer = Issuer,
        DateTime? expires = null,
        SecurityKey? key = null)
    {
        var now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["sub"] = "5c1b-test-sub",
            ["username"] = "rosa",
            ["token_use"] = tokenUse,
            ["client_id"] = clientId,
        };
        if (groups is not null) claims["cognito:groups"] = groups;
        var end = expires ?? now.AddHours(1);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Claims = claims,
            IssuedAt = end.AddHours(-1),
            NotBefore = end.AddHours(-1),
            Expires = end,
            SigningCredentials = new SigningCredentials(key ?? PoolKey, SecurityAlgorithms.RsaSha256),
        });
    }

    private HttpClient With(string? token)
    {
        var client = _factory.As(null);
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static readonly string[] FrontDeskAtMaple = ["front-desk", "practice-maple"];

    // ── A good token ──

    [Fact]
    public async Task A_front_desk_token_signs_in_with_the_role_and_practice_from_its_groups()
    {
        var response = await With(Token(FrontDeskAtMaple)).GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var me = await response.Json();
        Assert.Equal("5c1b-test-sub", me.GetProperty("id").GetString());
        Assert.Equal("rosa", me.GetProperty("name").GetString());
        Assert.Equal("front-desk", me.GetProperty("role").GetString());
        Assert.Equal("maple", me.GetProperty("practiceId").GetString());
    }

    [Fact]
    public async Task A_signed_in_front_desk_user_can_load_and_change_the_schedule()
    {
        var client = With(Token(FrontDeskAtMaple));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{Maple}/schedule?date=2026-11-17")).StatusCode);

        var checkIn = await client.Patch($"{Maple}/appointments/a-03", new { status = "arrived", version = 1 });
        Assert.Equal(HttpStatusCode.OK, checkIn.StatusCode);
    }

    // ── The role and practice rules still apply to token users ──

    [Fact]
    public async Task A_provider_token_still_cannot_take_payments()
    {
        var response = await With(Token(["provider", "practice-maple"]))
            .PostAsJsonAsync($"{Maple}/appointments/a-01/payments", new { cents = 1000, method = "card" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Front_desk_staff_cannot_open_another_practice()
    {
        var response = await With(Token(FrontDeskAtMaple)).GetAsync("/api/practices/riverbend/schedule?date=2026-11-17");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ── Signed in, but the groups don't say who they are: 403 ──

    public static TheoryData<string[]> UnclearGroups => new()
    {
        Array.Empty<string>(),                                  // in no group
        new[] { "practice-maple" },                             // no role
        new[] { "front-desk" },                                 // no practice
        new[] { "front-desk", "office-manager", "practice-maple" }, // two roles
        new[] { "front-desk", "practice-maple", "practice-riverbend" }, // two practices
        new[] { "admins", "practice-" },                        // nothing we know
    };

    [Theory]
    [MemberData(nameof(UnclearGroups))]
    public async Task Groups_that_do_not_name_one_role_and_one_practice_are_refused(string[] groups)
    {
        var response = await With(Token(groups)).GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_token_with_no_groups_claim_at_all_is_refused()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await With(Token(groups: null)).GetAsync("/api/me")).StatusCode);
    }

    // ── Not a valid sign-in: 401 ──

    [Fact]
    public async Task No_token_is_a_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await With(null).GetAsync("/api/me")).StatusCode);

    [Fact]
    public async Task The_demo_header_does_nothing_in_cognito_mode()
    {
        var response = await _factory.As("u-theo").GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    public static TheoryData<string, string> BadTokens => new()
    {
        { "id token", Token(FrontDeskAtMaple, tokenUse: "id") },
        { "another app's token", Token(FrontDeskAtMaple, clientId: "someone-elses-client") },
        { "another pool's token", Token(FrontDeskAtMaple, issuer: "https://cognito-idp.us-east-2.amazonaws.com/us-east-2_Other") },
        { "expired", Token(FrontDeskAtMaple, expires: DateTime.UtcNow.AddMinutes(-5)) },
        { "signed with another key", Token(FrontDeskAtMaple, key: NewKey("pool-key")) },
        { "not a token", "not.a.token" },
    };

    [Theory]
    [MemberData(nameof(BadTokens))]
    public async Task A_bad_token_is_a_401(string what, string token)
    {
        var response = await With(token).GetAsync("/api/me");
        Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{what}: {(int)response.StatusCode}");
    }

    [Fact]
    public async Task Health_needs_no_sign_in() =>
        Assert.Equal(HttpStatusCode.OK, (await With(null).GetAsync("/health")).StatusCode);
}
