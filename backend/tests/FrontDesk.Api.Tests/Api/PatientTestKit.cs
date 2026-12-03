using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FrontDesk.Api.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FrontDesk.Api.Tests.Api;

// Shared pieces for the patient API tests (docs/specs/patient-auth-server.md).
//
// The patient side's timers (sessions, reset links, rate limits) run on the
// real clock, which the app takes as the keyed TimeProvider "security", so a
// test can move it forward while Demo:Now (the schedule's "now") stays put.
// The client's IP comes from an X-Test-Ip header, set as the connection's
// remote address before the app's own middleware runs.
public static class Patients
{
    public const string ClockKey = "security";
    public const string DemoPassword = "demo1234";
    public const string Owen = "owen.hart@example.com"; // p-owen, Maple, a-04 at 11:15
    public const string Grace = "grace.liu@example.com"; // p-grace, Maple, a-03 at 10:30
    public const string Kofi = "kofi.mensah@example.com"; // p-kofi, Riverbend, a-19 at 10:00

    public static ApiFactory Factory(
        ManualClock? clock = null,
        IReadOnlyDictionary<string, string>? settings = null,
        Action<IServiceCollection>? services = null) =>
        new(settings, s =>
        {
            s.AddKeyedSingleton<TimeProvider>(ClockKey, clock ?? new ManualClock());
            s.AddTransient<IStartupFilter, TestIpFilter>();
            services?.Invoke(s);
        });

    public static readonly Dictionary<string, string> Cognito = new()
    {
        ["Auth:Mode"] = "Cognito",
        ["Cognito:Region"] = "us-east-2",
        ["Cognito:UserPoolId"] = "us-east-2_TestPool",
        ["Cognito:ClientId"] = "test-client-id",
    };

    public static HttpClient Client(this ApiFactory factory, string? token = null, string? ip = null)
    {
        var client = factory.CreateClient();
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (ip is not null) client.DefaultRequestHeaders.Add(TestIpFilter.Header, ip);
        return client;
    }

    public static Task<HttpResponseMessage> SignInResponse(
        this ApiFactory factory, string email, string password = DemoPassword, string? ip = null) =>
        factory.Client(ip: ip).PostAsJsonAsync("/api/patient/sign-in", new { email, password });

    public static async Task<string> SignIn(this ApiFactory factory, string email, string password = DemoPassword)
    {
        var response = await factory.SignInResponse(email, password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Json()).GetProperty("token").GetString()!;
    }

    public static object NewPatient(string email, string practiceId = "maple", string password = "new-password-1") => new
    {
        practiceId,
        firstName = "Avery",
        lastName = "Quinn",
        email,
        phone = "555-0199",
        dateOfBirth = "1991-04-23",
        password,
    };

    public static Task<HttpResponseMessage> SignUpResponse(this ApiFactory factory, object body, string? ip = null) =>
        factory.Client(ip: ip).PostAsJsonAsync("/api/patient/sign-up", body);

    public static async Task<string> SignUp(this ApiFactory factory, string email, string practiceId = "maple")
    {
        var response = await factory.SignUpResponse(NewPatient(email, practiceId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Json()).GetProperty("token").GetString()!;
    }

    public static async Task<string?> Detail(this HttpResponseMessage response) =>
        (await response.Json()).TryGetProperty("detail", out var detail) ? detail.GetString() : null;

    public static async Task<JsonElement[]> Inbox(this ApiFactory factory)
    {
        var response = await factory.Client().GetAsync("/api/patient/demo-inbox");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Json()).EnumerateArray().ToArray();
    }

    // The reset token from the newest email's link (/patient/reset-password?token=…).
    public static async Task<string> NewestResetToken(this ApiFactory factory)
    {
        var link = (await factory.Inbox())[0].GetProperty("link").GetString()!;
        return link[(link.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..];
    }

    // Reads one column of a table straight from the database, as strings,
    // to check what is (and isn't) stored. Plain SQL, so it reads the same
    // on SQLite and PostgreSQL.
    public static List<string> Column(this ApiFactory factory, string table, string column)
    {
        using var scope = factory.Services.CreateScope();
        var connection = scope.ServiceProvider.GetRequiredService<FrontDeskDb>().Database.GetDbConnection();
        connection.Open();
        using DbCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT \"{column}\" FROM \"{table}\"";
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read()) values.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        return values;
    }
}

// A clock the test moves by hand. Starts at a real-looking instant.
public sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

public sealed class TestIpFilter : IStartupFilter
{
    public const string Header = "X-Test-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            if (context.Request.Headers.TryGetValue(Header, out var ip))
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
            }
            return nextMiddleware(context);
        });
        next(app);
    };
}
