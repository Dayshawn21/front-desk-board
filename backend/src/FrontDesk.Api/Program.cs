using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using FrontDesk.Api;
using FrontDesk.Api.Auth;
using FrontDesk.Api.Data;
using FrontDesk.Api.Endpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ── Database: SQLite on a laptop, PostgreSQL (Amazon RDS) in AWS ──
var connection = config.GetConnectionString("FrontDesk")
    ?? throw new InvalidOperationException("Set ConnectionStrings:FrontDesk.");
var provider = config["Database:Provider"] ?? "Sqlite";
// Each provider has its own context type, which owns its migrations; the
// endpoints ask for FrontDeskDb and get whichever one this is.
if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddDbContext<FrontDeskDb, PostgresFrontDeskDb>(options => options.UseNpgsql(connection));
}
else if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddDbContext<FrontDeskDb, SqliteFrontDeskDb>(options => options.UseSqlite(connection));
}
else
{
    throw new InvalidOperationException($"Database:Provider must be Sqlite or Postgres, not '{provider}'.");
}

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

// ── Sign-in: Auth:Mode picks one, never both ──
//   Demo:    the X-Demo-User header, no password (local dev, tests, the demo)
//   Cognito: Amazon Cognito access tokens; the demo header is then ignored
var authMode = config["Auth:Mode"] ?? "Demo";
if (authMode.Equals("Cognito", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddAuthentication(CognitoAuth.SchemeName).AddCognito(config);
}
else if (authMode.Equals("Demo", StringComparison.OrdinalIgnoreCase))
{
    // Demo sign-in lets anyone in as anyone, so it runs only where asked for:
    // on in Development (appsettings.Development.json), and a demo deployment
    // sets Demo:AllowSignIn=true. Otherwise refuse to start, so a server meant
    // for real data can't come up in Demo mode by mistake (Auth:Mode unset).
    if (!config.GetValue("Demo:AllowSignIn", false))
    {
        throw new InvalidOperationException(
            "Auth:Mode is Demo, which signs anyone in with no password, and Demo:AllowSignIn isn't on. " +
            "Set Auth:Mode=Cognito for real sign-in, or Demo:AllowSignIn=true for a demo that holds only fake data.");
    }
    builder.Services.AddAuthentication(DemoAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, DemoAuthHandler>(DemoAuthHandler.SchemeName, null);
}
else
{
    throw new InvalidOperationException($"Auth:Mode must be Demo or Cognito, not '{authMode}'.");
}

// ── Patient sign-in: the API's own accounts, whatever Auth:Mode is ──
// (docs/specs/patient-auth-server.md). A separate scheme and policy: the
// patient routes accept only a patient session, and a patient session never
// carries the role and practice the staff routes need.
builder.Services.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, PatientSessionHandler>(PatientSessionHandler.SchemeName, null);
// Sessions, reset links and rate limits run on the real clock, not Demo:Now.
builder.Services.AddKeyedSingleton(SecurityClock.Key, TimeProvider.System);
builder.Services.AddSingleton<PatientIpGate>();
builder.Services.AddScoped<PatientLimits>();

// Every /api route needs a signed-in staff member with a role and a practice.
// Signed in without them (say, a Cognito user in no group): 403.
builder.Services.AddAuthorizationBuilder().SetDefaultPolicy(new AuthorizationPolicyBuilder()
    .RequireAuthenticatedUser()
    .RequireClaim(ClaimTypes.Role)
    .RequireClaim(CurrentUser.PracticeClaim)
    .Build())
    .AddPolicy(PatientSessionHandler.Policy, policy => policy
        .AddAuthenticationSchemes(PatientSessionHandler.SchemeName)
        .RequireAuthenticatedUser()
        .RequireClaim(PatientSessionHandler.PatientClaim));

// ── The API's description and its Swagger page (/swagger) ──
builder.Services.AddApiDocs(cognito: authMode.Equals("Cognito", StringComparison.OrdinalIgnoreCase));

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

// Bring the database up to the latest migration, then load the fake seed
// data into an empty one. EF Core takes a lock while migrating, so two tasks
// starting at once don't both apply the same migration. Turn it off
// (Database:MigrateOnStartup=false) to run migrations as a separate deploy
// step instead (see README).
if (config.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();
    DatabaseSetup.Migrate(db);
    Seed.Apply(db, demoLogins: authMode.Equals("Demo", StringComparison.OrdinalIgnoreCase));
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

// The load balancer calls this to check the app is up.
app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .WithTags("Health").WithSummary("Is the API up? (no sign-in)");
app.MapScheduleEndpoints();
app.MapPatientEndpoints();
app.MapApiDocs(cognito: authMode.Equals("Cognito", StringComparison.OrdinalIgnoreCase));

app.Run();

// Lets the tests start the app in memory (WebApplicationFactory<Program>).
public partial class Program;
