using System.Net.Http.Json;
using System.Text.Json;
using FrontDesk.Api.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FrontDesk.Api.Tests.Api;

// Runs the real app in memory against its own throwaway SQLite file, seeded
// with the demo data, so every test starts from the same schedule.
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"frontdesk-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:FrontDesk", $"Data Source={_dbPath};Pooling=False");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("Demo:Now", "2026-11-17T09:40:00");
        builder.UseSetting("Demo:AllowReset", "true");
    }

    // A client signed in as one of the demo staff (u-rosa front desk,
    // u-okafor provider, u-theo office manager), or nobody.
    public HttpClient As(string? userId)
    {
        var client = CreateClient();
        if (userId is not null) client.DefaultRequestHeaders.Add(DemoAuthHandler.Header, userId);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { File.Delete(_dbPath); } catch (IOException) { /* temp file; the OS cleans up */ }
    }
}

public static class Http
{
    public static async Task<JsonElement> Json(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    public static Task<HttpResponseMessage> Patch(this HttpClient client, string url, object body) =>
        client.PatchAsJsonAsync(url, body);
}
