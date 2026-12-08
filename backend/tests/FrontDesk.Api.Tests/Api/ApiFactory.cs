using System.Net.Http.Json;
using System.Text.Json;
using FrontDesk.Api.Auth;
using FrontDesk.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FrontDesk.Api.Tests.Api;

// Runs the real app in memory against its own throwaway database, seeded with
// the demo data, so every test starts from the same schedule.
//
// SQLite by default (a temp file). With FRONTDESK_TEST_POSTGRES set to a
// PostgreSQL connection string, every API test runs on PostgreSQL instead,
// each in a fresh database that's dropped afterwards; CI does both. Starting
// the app creates and seeds that database, so each test is also a startup
// smoke test of the PostgreSQL mapping.
// environment: the ASP.NET Core environment, so appsettings.{environment}.json
// applies. allowReset: true (most tests reset between runs), or null to
// leave Demo:AllowReset to the app's own settings files. allowSignIn: true
// (every test signs in with the demo header), or null to leave
// Demo:AllowSignIn to the settings files too.
public sealed class ApiFactory(
    IReadOnlyDictionary<string, string>? settings = null,
    Action<IServiceCollection>? services = null,
    string environment = "Testing",
    bool? allowReset = true,
    bool? allowSignIn = true) : WebApplicationFactory<Program>
{
    public const string PostgresVariable = "FRONTDESK_TEST_POSTGRES";

    private static readonly string? Postgres = Environment.GetEnvironmentVariable(PostgresVariable);

    private readonly string _sqlitePath = Path.Combine(Path.GetTempPath(), $"frontdesk-test-{Guid.NewGuid():N}.db");
    private readonly string _postgresDatabase = $"frontdesk_test_{Guid.NewGuid():N}";

    public static bool UsesPostgres => !string.IsNullOrWhiteSpace(Postgres);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        if (UsesPostgres)
        {
            var connection = new NpgsqlConnectionStringBuilder(Postgres) { Database = _postgresDatabase, Pooling = false };
            builder.UseSetting("ConnectionStrings:FrontDesk", connection.ConnectionString);
            builder.UseSetting("Database:Provider", "Postgres");
        }
        else
        {
            builder.UseSetting("ConnectionStrings:FrontDesk", $"Data Source={_sqlitePath};Pooling=False");
            builder.UseSetting("Database:Provider", "Sqlite");
        }
        builder.UseSetting("Demo:Now", "2026-11-17T09:40:00");
        if (allowReset is { } allow) builder.UseSetting("Demo:AllowReset", allow ? "true" : "false");
        if (allowSignIn is { } signIn) builder.UseSetting("Demo:AllowSignIn", signIn ? "true" : "false");
        // Extra settings and service overrides for one test class (sign-in mode).
        foreach (var (key, value) in settings ?? new Dictionary<string, string>()) builder.UseSetting(key, value);
        if (services is not null) builder.ConfigureTestServices(services);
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
        if (disposing && UsesPostgres)
        {
            try
            {
                using var scope = Services.CreateScope();
                scope.ServiceProvider.GetRequiredService<FrontDeskDb>().Database.EnsureDeleted();
            }
            catch (Exception)
            {
                // A throwaway database on a CI service container; leave it.
            }
        }
        base.Dispose(disposing);
        try { File.Delete(_sqlitePath); } catch (IOException) { /* temp file; the OS cleans up */ }
    }
}

public static class Http
{
    public static async Task<JsonElement> Json(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    public static Task<HttpResponseMessage> Patch(this HttpClient client, string url, object body) =>
        client.PatchAsJsonAsync(url, body);

    // For the race tests: a 500 means an exception got away, which is never
    // an acceptable answer. Fail with what the server said (in the Testing
    // environment its problem details carry the exception).
    public static async Task AssertNoServerErrors(IEnumerable<HttpResponseMessage> responses)
    {
        foreach (var response in responses.Where(r => (int)r.StatusCode >= 500))
        {
            Assert.Fail($"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
    }
}
