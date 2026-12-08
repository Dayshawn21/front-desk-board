using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FrontDesk.Api;

// The API's own description (OpenAPI, at /openapi/v1.json) and a Swagger page
// to read and try it (/swagger). Both are public: they describe the API, and
// every call made from the page still has to sign in like any other.
public static class ApiDocs
{
    public const string DocumentPath = "/openapi/v1.json";
    public const string PagePath = "swagger";

    // Demo mode signs in with the X-Demo-User header; Cognito with a bearer
    // token. The page gets an Authorize button for whichever this server uses.
    public static IServiceCollection AddApiDocs(this IServiceCollection services, bool cognito) =>
        services.AddOpenApi(options => options
            .AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = "Front Desk API",
                Version = "v1",
                Description = cognito
                    ? "The front desk board's server. Sign in with an Amazon Cognito access token " +
                      "(Authorize, then paste the token). Fake data only."
                    : "The front desk board's server. Press Authorize and enter a demo user: " +
                      "u-rosa (front desk), u-okafor (provider) or u-theo (office manager). " +
                      "Each role can do different things; the server answers 403 to the rest. " +
                      "Fake data only, and the demo date is Tuesday, Nov 17, 2026 (try date 2026-11-17).",
            };

            var scheme = cognito
                ? new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "An Amazon Cognito access token (not the ID token).",
                }
                : new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Header,
                    Name = "X-Demo-User",
                    Description = "u-rosa (front desk), u-okafor (provider) or u-theo (office manager).",
                };
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[SchemeName] = scheme;
            return Task.CompletedTask;
        })
            // Only the /api routes need sign-in (the padlock on the page);
            // /health doesn't.
            .AddOperationTransformer((operation, context, _) =>
            {
                if (context.Description.RelativePath?.StartsWith("api/", StringComparison.Ordinal) == true)
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(SchemeName, context.Document)] = [],
                    });
                }
                return Task.CompletedTask;
            }));

    private const string SchemeName = "SignIn";

    public static void MapApiDocs(this WebApplication app, bool cognito)
    {
        app.MapOpenApi(DocumentPath);
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint(DocumentPath, "Front Desk API v1");
            options.RoutePrefix = PagePath;
            options.DocumentTitle = "Front Desk API";
            // Demo: keep the demo user (just an id like "u-rosa") across reloads.
            // Cognito: don't. Persisting writes the pasted access token to
            // localStorage, where it outlives the page and any script on this
            // origin can read it; a reload asks for it again instead.
            if (!cognito) options.EnablePersistAuthorization();
            options.EnableTryItOutByDefault();
        });
        // The API has no page of its own, so its address opens the docs.
        app.MapGet("/", () => Results.Redirect($"/{PagePath}")).ExcludeFromDescription();
    }
}
