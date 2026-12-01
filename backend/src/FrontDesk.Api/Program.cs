using System.Text.Json;
using System.Text.Json.Serialization;
using FrontDesk.Api;
using FrontDesk.Api.Auth;
using FrontDesk.Api.Data;
using FrontDesk.Api.Endpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ── Database: SQLite on a laptop, PostgreSQL (Amazon RDS) in AWS ──
var connection = config.GetConnectionString("FrontDesk")
    ?? throw new InvalidOperationException("Set ConnectionStrings:FrontDesk.");
var provider = config["Database:Provider"] ?? "Sqlite";
builder.Services.AddDbContext<FrontDeskDb>(options =>
{
    if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase)) options.UseNpgsql(connection);
    else options.UseSqlite(connection);
});

// ── JSON shaped like the React app's types ──
builder.Services.ConfigureHttpJsonOptions(options =>
{
    // "in-chair", "front-desk", "patient-cancelled": the TypeScript unions.
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower));
    options.SerializerOptions.Converters.Add(new ClockTimeConverter()); // "08:00"
});

// ── Clock: the demo runs at a fixed time (Demo:Now) so it matches the app ──
builder.Services.AddSingleton<TimeProvider>(
    config["Demo:Now"] is { Length: > 0 } now ? new FixedTimeProvider(DateTime.Parse(now)) : TimeProvider.System);

// ── Sign-in: the demo header for now; Cognito JWTs later (see README) ──
builder.Services.AddAuthentication(DemoAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, DemoAuthHandler>(DemoAuthHandler.SchemeName, null);
builder.Services.AddAuthorization();

// ── The React dev server and the deployed site call this API ──
var origins = config.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddProblemDetails(options =>
{
    // In the tests only, a 500 carries the exception, so a failure in CI says
    // what went wrong. Never anywhere else: it could expose internals.
    if (!builder.Environment.IsEnvironment("Testing")) return;
    options.CustomizeProblemDetails = context =>
    {
        var error = context.HttpContext.Features.Get<IExceptionHandlerFeature>()?.Error;
        if (error is not null) context.ProblemDetails.Extensions["exception"] = error.ToString();
    };
});

var app = builder.Build();

// Create the tables and load the fake seed data. Fine for a demo; a real
// deployment would run EF Core migrations instead (see README).
if (config.GetValue("Database:CreateAndSeed", true))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();
    db.Database.EnsureCreated();
    Seed.Apply(db);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

// App Runner and load balancers call this to check the app is up.
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapScheduleEndpoints();

app.Run();

// Lets the tests start the app in memory (WebApplicationFactory<Program>).
public partial class Program;
