using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FrontDesk.Api.Tests.Api;

// The API's OpenAPI description (/openapi/v1.json) and its Swagger page
// (/swagger): public, complete, and with sign-in that matches the server's
// Auth:Mode, so "Try it out" works on the page.
public sealed class ApiDocsTests : IDisposable
{
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private static async Task<JsonElement> Document(ApiFactory factory)
    {
        var response = await factory.As(null).GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Json();
    }

    [Fact]
    public async Task The_description_is_public_and_lists_every_endpoint()
    {
        var paths = (await Document(_factory)).GetProperty("paths");

        string[] expected =
        [
            "/health",
            "/api/me",
            "/api/practices",
            "/api/demo/reset",
            "/api/practices/{practiceId}/schedule",
            "/api/practices/{practiceId}/appointments",
            "/api/practices/{practiceId}/appointments/{appointmentId}",
            "/api/practices/{practiceId}/appointments/{appointmentId}/move",
            "/api/practices/{practiceId}/appointments/{appointmentId}/payments",
            "/api/practices/{practiceId}/payments/{paymentId}/void",
        ];
        foreach (var path in expected) Assert.True(paths.TryGetProperty(path, out _), $"missing {path}");
        Assert.False(paths.TryGetProperty("/", out _), "the redirect to the docs isn't an API endpoint");
    }

    [Fact]
    public async Task Responses_name_what_comes_back_and_how_a_request_can_fail()
    {
        var paths = (await Document(_factory)).GetProperty("paths");

        var schedule = paths.GetProperty("/api/practices/{practiceId}/schedule").GetProperty("get").GetProperty("responses");
        Assert.Contains("ScheduleDay", schedule.GetProperty("200").GetRawText());
        foreach (var status in new[] { "401", "403", "404" }) Assert.True(schedule.TryGetProperty(status, out _), status);

        var update = paths.GetProperty("/api/practices/{practiceId}/appointments/{appointmentId}").GetProperty("patch");
        Assert.True(update.GetProperty("responses").TryGetProperty("409", out _));
        Assert.Contains("version", update.GetProperty("description").GetString());
    }

    [Fact]
    public async Task Statuses_appear_as_the_app_sends_them()
    {
        // The same kebab-case strings the React app uses ("in-chair").
        Assert.Contains("\"in-chair\"", (await Document(_factory)).GetRawText());
    }

    [Fact]
    public async Task In_demo_mode_the_page_signs_in_with_the_demo_header()
    {
        var document = await Document(_factory);
        var scheme = document.GetProperty("components").GetProperty("securitySchemes").GetProperty("SignIn");

        Assert.Equal("apiKey", scheme.GetProperty("type").GetString());
        Assert.Equal("header", scheme.GetProperty("in").GetString());
        Assert.Equal("X-Demo-User", scheme.GetProperty("name").GetString());
        Assert.Contains("u-rosa", document.GetProperty("info").GetProperty("description").GetString());
    }

    [Fact]
    public async Task Only_the_api_routes_ask_for_sign_in()
    {
        var paths = (await Document(_factory)).GetProperty("paths");

        Assert.Contains("SignIn", paths.GetProperty("/api/practices").GetProperty("get").GetProperty("security").GetRawText());
        Assert.False(paths.GetProperty("/health").GetProperty("get").TryGetProperty("security", out _));
    }

    [Fact]
    public async Task In_cognito_mode_the_page_signs_in_with_a_bearer_token()
    {
        using var factory = new ApiFactory(new Dictionary<string, string>
        {
            ["Auth:Mode"] = "Cognito",
            ["Cognito:Region"] = "us-east-2",
            ["Cognito:UserPoolId"] = "us-east-2_Example",
            ["Cognito:ClientId"] = "exampleclientid",
        });
        var document = await Document(factory);
        var scheme = document.GetProperty("components").GetProperty("securitySchemes").GetProperty("SignIn");

        Assert.Equal("http", scheme.GetProperty("type").GetString());
        Assert.Equal("bearer", scheme.GetProperty("scheme").GetString());
        Assert.DoesNotContain("u-rosa", document.GetProperty("info").GetProperty("description").GetString());
    }

    [Fact]
    public async Task The_swagger_page_is_public()
    {
        var response = await _factory.As(null).GetAsync("/swagger/index.html");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("swagger-ui", await response.Content.ReadAsStringAsync());
    }

    // Swagger UI's settings, as the page serves them (in index.html or index.js).
    private static async Task<string> PageSettings(ApiFactory factory)
    {
        var client = factory.As(null);
        var html = await client.GetStringAsync("/swagger/index.html");
        var js = await client.GetAsync("/swagger/index.js");
        return html + (js.IsSuccessStatusCode ? await js.Content.ReadAsStringAsync() : "");
    }

    private static bool KeepsSignIn(string settings) =>
        System.Text.RegularExpressions.Regex.IsMatch(settings, "\"persistAuthorization\"\\s*:\\s*true");

    [Fact]
    public async Task In_demo_mode_the_page_remembers_the_demo_user()
    {
        // Only a demo user id ("u-rosa") is kept, so a reload stays signed in.
        Assert.True(KeepsSignIn(await PageSettings(_factory)));
    }

    [Fact]
    public async Task In_cognito_mode_the_page_doesnt_keep_the_token_in_the_browser()
    {
        // Persisting would leave a real access token in localStorage after the
        // page is closed, where any script on the API's origin could read it.
        using var factory = new ApiFactory(new Dictionary<string, string>
        {
            ["Auth:Mode"] = "Cognito",
            ["Cognito:Region"] = "us-east-2",
            ["Cognito:UserPoolId"] = "us-east-2_Example",
            ["Cognito:ClientId"] = "exampleclientid",
        });
        var settings = await PageSettings(factory);

        Assert.Contains("swagger-ui", settings);
        Assert.False(KeepsSignIn(settings));
    }

    [Fact]
    public async Task The_api_address_opens_the_docs()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/swagger", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_docs_dont_open_the_api_itself()
    {
        // Reading the docs signs no one in: the API still answers 401.
        await _factory.As(null).GetAsync("/swagger/index.html");
        var response = await _factory.As(null).GetAsync("/api/practices");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
