using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using rewise.Api;
using rewise.Articles;
using rewise.Data;
using rewise.Generation;
using rewise.Sessions;
using rewise.Settings;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// .NET 8 has no built-in AddOpenApi (that arrives in .NET 9); Swashbuckle is the .NET 8 template's way.
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    // The "Authorize" button: paste the accessToken from /api/auth/login to call endpoints that need a login.
    options.AddSecurityDefinition("bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        Description = "accessToken from POST /api/auth/login (without the \"Bearer \" prefix).",
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("bearer", document)] = [],
    });
});

// TLS terminates at the Container Apps ingress, so the app only ever sees plain
// HTTP. Without this, redirects and the auth cookies for FR-002 misbehave.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // The ingress front end is not a known network; the app is only reachable through it.
    // KnownNetworks is the .NET 8 name; .NET 10 renames it to KnownIPNetworks (ASPDEPR005).
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// Fail at startup, not at the first query: without a database the app has nothing to serve.
var connectionString = builder.Configuration.GetConnectionString("Rewise");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Connection string 'ConnectionStrings:Rewise' is not set. Locally, run: " +
        "dotnet user-secrets set \"ConnectionStrings:Rewise\" \"Host=localhost;Port=5432;Database=rewise;Username=...;Password=...\"");
}

// One per request; the /api group filter sets it, RewiseDbContext scopes owned data by it (FR-003).
// Outside a request (the startup check below, `dotnet ef`) Id stays null, so owned queries return nothing.
builder.Services.AddScoped<CurrentAccount>();
builder.Services.AddScoped<ICurrentAccount>(services => services.GetRequiredService<CurrentAccount>());

builder.Services.AddDbContext<RewiseDbContext>(options =>
    options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());

// Endpoints read the clock through TimeProvider, never DateTime.UtcNow, so tests can reason about time windows.
builder.Services.TryAddSingleton(TimeProvider.System);

// Article limits come from configuration (defaults in appsettings.json); a bad value stops startup.
builder.Services.AddOptions<ArticleOptions>()
    .BindConfiguration(ArticleOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

// Cross-library session size = entry threshold (FR-009); a bad value stops startup.
builder.Services.AddOptions<CrossLibrarySessionOptions>()
    .BindConfiguration(CrossLibrarySessionOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
// FR-011 selection rule: a pure function over candidates the endpoint loads, no database access and no request state,
// so one instance serves every request.
builder.Services.AddSingleton<ISessionQuestionSelector, WeightedSessionQuestionSelector>();

// FR-007: the model is called only by the generation worker, never from a request.
// The app holds no model key: every account saves its own (Settings), and the processor reads the article owner's.
builder.Services.AddOptions<GenerationOptions>()
    .BindConfiguration(GenerationOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
// The model name is needed in every generator mode, Sample included: the settings endpoint checks an account's key
// against it (IApiKeyVerifier). The OpenAI generator adds its own validation below.
builder.Services.AddOptions<OpenAiOptions>()
    .BindConfiguration(OpenAiOptions.SectionName)
    .Validate(openAi => !string.IsNullOrWhiteSpace(openAi.Model), "'OpenAI:Model' is not set (appsettings.json, e.g. \"gpt-4o-mini\").")
    .ValidateOnStart();
var generator = builder.Configuration.GetValue(
    $"{GenerationOptions.SectionName}:{nameof(GenerationOptions.Generator)}", GenerationOptions.OpenAiGenerator);
if (string.Equals(generator, GenerationOptions.SampleGenerator, StringComparison.OrdinalIgnoreCase))
{
    // Fixed sample questions without a model call, so no account needs a key; never outside Development.
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            $"'Generation:Generator' is '{GenerationOptions.SampleGenerator}', which is allowed only in Development.");
    }
    builder.Services.AddSingleton<IQuestionGenerator, SampleQuestionGenerator>();
}
else
{
    builder.Services.AddOptions<OpenAiOptions>()
        .ValidateDataAnnotations()
        // A model call that outlives the lease would let the article be picked up again while it is still running.
        .Validate<IOptions<GenerationOptions>>(
            (openAi, generation) => openAi.TimeoutSeconds < generation.Value.LeaseMinutes * 60,
            "'OpenAI:TimeoutSeconds' must be shorter than 'Generation:LeaseMinutes'.")
        .ValidateOnStart();
    builder.Services.AddSingleton<IQuestionGenerator, OpenAiQuestionGenerator>();
}
builder.Services.AddSingleton<GenerationProcessor>();
// One worker instance (local phase); F-01 replaces it with a Container Apps Job calling the same GenerationProcessor.
if (builder.Configuration.GetValue($"{GenerationOptions.SectionName}:{nameof(GenerationOptions.WorkerEnabled)}", true))
{
    builder.Services.AddHostedService<GenerationWorker>();
}

// The key ring lives in Postgres (data_protection_keys), so it survives restarts and redeploys: bearer tokens stay
// valid and the accounts' encrypted model keys stay readable. Every instance and host on the database shares it.
// The table comes from a migration like any other; the app never creates it.
builder.Services.AddDataProtection()
    .SetApplicationName("rewise")
    .PersistKeysToDbContext<RewiseDbContext>();
// The account's model key, encrypted at rest; read and written only through this service, under the account barrier.
builder.Services.AddScoped<AccountApiKeys>();
// Checks a key with OpenAI before it is saved; holds no key of its own, so one instance serves every request.
builder.Services.AddSingleton<IApiKeyVerifier, OpenAiApiKeyVerifier>();

// Only PUT /api/settings/api-key carries a policy: a few key checks per account per window (SettingsEndpoints).
// In-memory, so per instance; partitioned by the account id from the bearer token, which UseAuthentication sets.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(SettingsEndpoints.ApiKeyWritePolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            // Authorization runs first, so an anonymous request never gets here; the empty key is only a fallback.
            context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = SettingsEndpoints.ApiKeyWritesPerWindow,
                Window = SettingsEndpoints.ApiKeyWriteWindow,
                QueueLimit = 0,
            }));
    options.OnRejected = (context, _) => new ValueTask(TypedResults.Problem(
            title: "Too many attempts",
            detail: "Too many attempts to save an API key. Try again in an hour.",
            statusCode: StatusCodes.Status429TooManyRequests)
        .ExecuteAsync(context.HttpContext));
});

// The bearer scheme is the only scheme: the Angular boundary is HTTP plus a bearer token (CLAUDE.md).
// Default lifetimes: access token 1 h, refresh token 14 days.
builder.Services
    .AddAuthentication(IdentityConstants.BearerScheme)
    .AddBearerToken(IdentityConstants.BearerScheme);
builder.Services.AddAuthorization();

// Identity core only: no UI, no cookies, no roles. The email doubles as the UserName.
builder.Services
    .AddIdentityCore<Account>(options =>
    {
        options.User.RequireUniqueEmail = true;
        // UserName is the email, already validated as one; the default character list rejects valid addresses (', !, #).
        options.User.AllowedUserNameCharacters = string.Empty;
        options.SignIn.RequireConfirmedAccount = false;
        options.SignIn.RequireConfirmedEmail = false;

        // Length over composition rules.
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredUniqueChars = 1;

        // Registration is open, so brute force on a known email is the realistic attack.
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<RewiseDbContext>()
    .AddSignInManager();

var app = builder.Build();

// Development only: report whether Postgres is reachable, never block startup and never migrate.
// Schema changes go through `dotnet ef database update` as a separate step (CLAUDE.md).
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<RewiseDbContext>();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    try
    {
        if (await db.Database.CanConnectAsync(timeout.Token))
        {
            app.Logger.LogInformation("Postgres: connected");
        }
        else
        {
            app.Logger.LogWarning("Postgres: NOT connected (CanConnectAsync returned false)");
        }
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning("Postgres: NOT connected ({Reason})", ex.Message);
    }
}

app.UseForwardedHeaders();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();
// After authentication (the policy partitions by the account claim) and authorization (an anonymous request is a 401
// before it can use up anyone's attempts).
app.UseRateLimiter();

// The only top-level endpoint: unauthenticated, and what the platform probes hit.
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Everything under /api requires a token; only the auth endpoints opt out.
// The filter supplies the caller's account id to every authorized endpoint in the group.
var api = app.MapGroup("/api").RequireAuthorization().AddEndpointFilter<CurrentAccountFilter>();
api.MapAuthEndpoints();
api.MapMeEndpoints();
api.MapArticleEndpoints();
api.MapTestSessionEndpoints();
api.MapSettingsEndpoints();

app.Run();

// Visible to WebApplicationFactory<Program> in the integration tests.
public partial class Program;
