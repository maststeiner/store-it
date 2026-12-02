using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using StoreIt.Api;
using StoreIt.Application;
using StoreIt.Infrastructure;

// SPEC-009 D3: `dotnet StoreIt.Api.dll third-party-notices …` runs at publish time and
// writes the shipped NuGet packages with their licenses; it never starts the web host.
if (ThirdPartyNoticesCommand.TryHandle(args, out var noticesExitCode))
{
    return noticesExitCode;
}

var builder = WebApplication.CreateBuilder(args);

// 12-factor: config strictly from the environment — no committed fallback.
// The connection string is resolved lazily in AddInfrastructure (required at
// runtime, not during build-time OpenAPI generation). Checking it here turns that
// laziness into an immediate, visible failure instead of one on the first request
// (SPEC-004 AC-02) — before anything is started that could keep the process alive.
if (
    !StartupConfigurationCheck.TryValidate(
        builder.Configuration,
        builder.Environment,
        out var configurationError
    )
)
{
    await Console.Error.WriteLineAsync(configurationError);
    return 1;
}

builder.Services.AddApplication();

// The data-protection key ring lives in the database; the build-time OpenAPI generator
// starts the host without one, and the key-ring preload would log a failure there.
builder.Services.AddInfrastructure(
    persistDataProtectionKeys: !StartupConfigurationCheck.IsBuildTimeDocumentGeneration
);

// SPEC-003: BFF cookie session + per-provider OIDC challenge schemes.
builder.Services.AddStoreItAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();

// SPEC-009: version + third-party notices, read once at startup.
builder.Services.AddSingleton<IAboutInformation, AboutInformation>();

// SPEC-003 (Task 8a): double-submit CSRF protection for cookie-authenticated mutations.
// The SPA reads the JS-readable XSRF-TOKEN cookie (set by GET /auth/csrf) and echoes it
// back as the X-XSRF-TOKEN request header; the antiforgery middleware validates the pair.
builder.Services.AddAntiforgery(options => options.HeaderName = "X-XSRF-TOKEN");

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter())
);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.AddHealthChecks();
builder.Services.AddOpenApi("v1", options =>
{
    // Pinned to 3.1, matching the committed contract (see OpenApiGenerateDocumentsOptions in
    // the csproj): ASP.NET Core 11 would otherwise serve /openapi/v1.json as OpenAPI 3.2.
    options.OpenApiVersion = Microsoft.OpenApi.OpenApiSpecVersion.OpenApi3_1;
    options.AddSchemaTransformer<NumericSchemaTransformer>();
    options.AddSchemaTransformer<EnumSchemaTransformer>();
    options.AddOperationTransformer<RouteIdFormatTransformer>();
    // SPEC-003: publish the BFF session security scheme + CSRF header contract.
    options.AddDocumentTransformer<SecuritySchemeTransformer>();
});

var app = builder.Build();

// SPEC-008 AC-02: an empty allowlist is a valid state (no operator view yet), but worth one
// line in the log so a forgotten Admin__Emails is found before the first 403 is.
if (app.Services.GetRequiredService<IOptions<AdminOptions>>().Value.GetEmails().Count == 0)
{
    AdminStartupLog.AdminEmailsNotSet(app.Logger);
}

app.UseExceptionHandler();

// Authentication runs before authorization. Secure-by-default (SPEC-003): a
// RequireAuthenticatedUser fallback policy guards every endpoint; the public ones
// below opt out explicitly with .AllowAnonymous().
app.UseAuthentication();
app.UseAuthorization();

// SPEC-003 (Task 8a): CSRF middleware after auth so it can access the user context.
// Mutation endpoints validate the double-submit token pair via an endpoint filter
// (see StorageEndpoints); the middleware itself is placed here for correctness but
// ValidateRequestAsync is called per-endpoint rather than globally, so GET/HEAD/HEAD
// requests and anonymous endpoints (auth, health) are unaffected.
app.UseAntiforgery();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapOpenApi().AllowAnonymous();
app.MapAuthEndpoints(); // the /auth group is already .AllowAnonymous()
app.MapStorageEndpointsV1();
app.MapAccountEndpointsV1(); // SPEC-006
app.MapSharingEndpointsV1(); // SPEC-007
app.MapAdminEndpointsV1(); // SPEC-008
app.MapAboutEndpointsV1(); // SPEC-009

// ⚠️  DEVELOPMENT ONLY — never reachable in Staging or Production.
// Provides a POST /auth/dev-login shortcut for Playwright E2E tests so they can
// establish a real cookie session without an OIDC provider. The endpoint runs the
// same ProvisionUserUseCase + sub_local claim contract as the production OIDC flow.
if (app.Environment.IsDevelopment())
{
    app.MapDevAuthEndpoints();
}

await app.RunAsync();

// Explicit success code: the entry point returns int since a configuration error above
// exits with 1, and every path has to say what it means.
return 0;
