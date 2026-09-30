using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using rewise.Data;
using rewise.Generation;
using Testcontainers.PostgreSql;
using Xunit;

namespace rewise.Tests;

// The real app over HTTP against a throwaway Postgres, one per test class (IClassFixture).
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Long enough for the Identity policy (min 12).
    public const string Password = "correct horse battery";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18") // must match docker-compose.yml
        .Build();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        // The fixture migrates, never the app (CLAUDE.md: no Database.Migrate() at startup).
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Program.cs reads the connection string before builder.Build(); ConfigureAppConfiguration
        // would arrive too late with minimal hosting, UseSetting does not.
        builder.UseSetting("ConnectionStrings:Rewise", _postgres.GetConnectionString());

        // No test talks to OpenAI: fake settings pass ValidateOnStart, and the generator is the scriptable fake.
        // The worker is off, so API tests stay deterministic; processor tests call GenerationProcessor directly.
        builder.UseSetting("OpenAI:ApiKey", "test-key-not-used");
        builder.UseSetting("OpenAI:Model", "test-model");
        builder.UseSetting("Generation:WorkerEnabled", "false");
        // Processor tests run the automatic retry straight away; the delay itself has its own test.
        builder.UseSetting("Generation:RetryDelaySeconds", "0");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IQuestionGenerator>();
            services.AddSingleton<FakeQuestionGenerator>();
            services.AddSingleton<IQuestionGenerator>(sp => sp.GetRequiredService<FakeQuestionGenerator>());
        });
    }

    // Same provider and naming convention as Program.cs; no current account, as outside a request.
    public RewiseDbContext CreateContext() => CreateContext(accountId: null);

    // The migrated schema as seen by one account, as inside an /api request (or by nobody, when null).
    public RewiseDbContext CreateContext(Guid? accountId) =>
        new(new DbContextOptionsBuilder<RewiseDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .UseSnakeCaseNamingConvention()
            .Options,
            new CurrentAccount { Id = accountId });

    // The same container under another database name, for contexts that must not share the migrated schema.
    public string GetConnectionString(string database) =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database }.ConnectionString;

    // Random, so tests sharing the container never collide on an email.
    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";

    public async Task<HttpResponseMessage> RegisterAsync(string email, string password)
    {
        using var client = CreateClient();
        return await client.PostAsJsonAsync("/api/auth/register", new { email, password });
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        using var client = CreateClient();
        return await client.PostAsJsonAsync("/api/auth/login", new { email, password });
    }

    // Registers and logs in a fresh account; the tokens are returned for refresh/logout tests.
    public async Task<AccessTokenResponse> RegisterAndLoginAsync()
    {
        var email = NewEmail();

        using var register = await RegisterAsync(email, Password);
        register.EnsureSuccessStatusCode();

        using var login = await LoginAsync(email, Password);
        login.EnsureSuccessStatusCode();

        return await login.Content.ReadFromJsonAsync<AccessTokenResponse>()
            ?? throw new InvalidOperationException("Login returned no token response.");
    }

    public HttpClient CreateClient(string accessToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public async Task<HttpClient> CreateAuthenticatedClientAsync()
    {
        var tokens = await RegisterAndLoginAsync();
        return CreateClient(tokens.AccessToken);
    }
}
