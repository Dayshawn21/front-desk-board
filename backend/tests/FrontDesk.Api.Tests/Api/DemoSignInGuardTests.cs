using System.Net;

namespace FrontDesk.Api.Tests.Api;

// docs/specs/demo-sign-in-guard.md: demo sign-in (no password) only where a
// deployment asks for it with Demo:AllowSignIn. Without it the API refuses to
// start in Demo mode, so a server meant for real data can't come up in Demo
// mode by mistake. These start the app with its own settings files deciding.
public class DemoSignInGuardTests
{
    // Starting the app: WebApplicationFactory builds it on the first client.
    private static Exception? StartFailure(ApiFactory factory)
    {
        try
        {
            factory.CreateClient();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private static string Messages(Exception ex)
    {
        var all = new List<string>();
        for (Exception? e = ex; e is not null; e = e.InnerException) all.Add(e.Message);
        return string.Join(" | ", all);
    }

    private static readonly Dictionary<string, string> CognitoSettings = new()
    {
        ["Auth:Mode"] = "Cognito",
        ["Cognito:Region"] = "us-east-2",
        ["Cognito:UserPoolId"] = "us-east-2_Example",
        ["Cognito:ClientId"] = "exampleclientid",
    };

    [Fact]
    public void Demo_sign_in_in_production_without_AllowSignIn_stops_the_API_starting()
    {
        // "demo" in lower case: Auth:Mode is compared ignoring case.
        using var factory = new ApiFactory(
            new Dictionary<string, string> { ["Auth:Mode"] = "demo" },
            environment: "Production", allowSignIn: null);

        var failure = StartFailure(factory);

        Assert.NotNull(failure);
        Assert.Contains("Demo:AllowSignIn", Messages(failure));
        Assert.Contains("Auth:Mode", Messages(failure));
    }

    [Fact]
    public void An_unset_Auth_Mode_in_production_stops_the_API_starting()
    {
        // Only appsettings.json decides: its Auth:Mode is Demo.
        using var factory = new ApiFactory(environment: "Production", allowSignIn: null);

        var failure = StartFailure(factory);

        Assert.NotNull(failure);
        Assert.Contains("Demo:AllowSignIn", Messages(failure));
    }

    [Fact]
    public async Task Demo_sign_in_works_in_production_when_AllowSignIn_is_on()
    {
        using var factory = new ApiFactory(environment: "Production", allowSignIn: true);

        var response = await factory.As("u-rosa").GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Demo_sign_in_works_in_development_by_default()
    {
        using var factory = new ApiFactory(environment: "Development", allowSignIn: null);

        var response = await factory.As("u-rosa").GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Cognito_starts_without_AllowSignIn()
    {
        using var factory = new ApiFactory(CognitoSettings, environment: "Production", allowSignIn: null);

        Assert.Null(StartFailure(factory));
        var response = await factory.As(null).GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
