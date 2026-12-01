using System.Net;

namespace FrontDesk.Api.Tests.Api;

// "Reset demo data" wipes every practice back to the seed, so it's off in
// production. These start the app with its own settings files
// (appsettings.json, appsettings.{environment}.json) deciding.
public class DemoResetTests
{
    private static async Task<HttpResponseMessage> Reset(ApiFactory factory) =>
        await factory.As("u-theo").PostAsync("/api/demo/reset", null);

    [Fact]
    public async Task Reset_is_off_in_production()
    {
        using var factory = new ApiFactory(environment: "Production", allowReset: null);
        var response = await Reset(factory);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("turned off on this server", (await response.Json()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Nothing_is_wiped_when_reset_is_off()
    {
        using var factory = new ApiFactory(environment: "Production", allowReset: null);
        var desk = factory.As("u-rosa");
        await desk.Patch("/api/practices/maple/appointments/a-03", new { status = "arrived", version = 1 });

        await Reset(factory);

        var day = await (await desk.GetAsync("/api/practices/maple/schedule?date=2026-11-17")).Json();
        var visit = day.GetProperty("appointments").EnumerateArray().Single(a => a.GetProperty("id").GetString() == "a-03");
        Assert.Equal("arrived", visit.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Reset_is_on_in_development()
    {
        using var factory = new ApiFactory(environment: "Development", allowReset: null);
        Assert.Equal(HttpStatusCode.NoContent, (await Reset(factory)).StatusCode);
    }

    [Fact]
    public async Task A_deployment_can_still_turn_it_on()
    {
        // What deploy.ps1 -AllowReset does: Demo__AllowReset=true.
        using var factory = new ApiFactory(environment: "Production", allowReset: true);
        Assert.Equal(HttpStatusCode.NoContent, (await Reset(factory)).StatusCode);
    }

    [Fact]
    public async Task Reset_still_needs_a_signed_in_user()
    {
        using var factory = new ApiFactory(environment: "Development", allowReset: null);
        var response = await factory.As(null).PostAsync("/api/demo/reset", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
