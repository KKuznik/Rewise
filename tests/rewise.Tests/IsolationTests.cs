using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.EntityFrameworkCore;
using rewise.Api;
using rewise.Data;
using Xunit;

namespace rewise.Tests;

// Test-only owned entity: proves the FR-003 barrier before any real owned data exists.
public sealed class Probe : IAccountOwned
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }
}

// Adds Probe on top of the real model. Its own database (EnsureCreated), so it never touches the migrations model.
public sealed class ProbeDbContext(DbContextOptions<ProbeDbContext> options, ICurrentAccount currentAccount)
    : RewiseDbContext(options, currentAccount)
{
    public DbSet<Probe> Probes => Set<Probe>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // Registered before base, whose barrier loop runs last and must see it.
        builder.Entity<Probe>();
        base.OnModelCreating(builder);
    }
}

// An owned type under a root that is not owned: the barrier must reject the model, not skip the type.
public class UnownedProbeRoot
{
    public Guid Id { get; set; }
}

public sealed class OwnedProbeChild : UnownedProbeRoot, IAccountOwned
{
    public Guid AccountId { get; set; }
}

public sealed class MixedHierarchyDbContext(DbContextOptions<MixedHierarchyDbContext> options)
    : RewiseDbContext(options, new CurrentAccount())
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<UnownedProbeRoot>();
        builder.Entity<OwnedProbeChild>();
        base.OnModelCreating(builder);
    }
}

// One container: the probe database sits next to the API's migrated one.
public sealed class IsolationTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Each_account_sees_only_its_own_probes()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();

        await AddProbesAsync(a, count: 2);
        await AddProbesAsync(b, count: 1);

        await using var asB = await CreateProbeContextAsync(b);
        var seenByB = await asB.Probes.ToListAsync();
        Assert.Single(seenByB);
        Assert.Equal(b, seenByB[0].AccountId);

        await using var asA = await CreateProbeContextAsync(a);
        var seenByA = await asA.Probes.ToListAsync();
        Assert.Equal(2, seenByA.Count);
        Assert.All(seenByA, probe => Assert.Equal(a, probe.AccountId));
    }

    [Fact]
    public async Task Query_without_an_account_sees_nothing()
    {
        await AddProbesAsync(await CreateAccountAsync(), count: 1);

        await using var anonymous = await CreateProbeContextAsync(null);

        Assert.Empty(await anonymous.Probes.ToListAsync());
    }

    [Fact]
    public async Task Adding_a_probe_without_an_account_throws()
    {
        await using var anonymous = await CreateProbeContextAsync(null);
        anonymous.Probes.Add(new Probe { AccountId = await CreateAccountAsync() });

        await Assert.ThrowsAsync<InvalidOperationException>(() => anonymous.SaveChangesAsync());
    }

    [Fact]
    public async Task Changing_a_probes_account_throws()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        await AddProbesAsync(a, count: 1);

        await using var asA = await CreateProbeContextAsync(a);
        var probe = await asA.Probes.SingleAsync();
        probe.AccountId = b;

        await Assert.ThrowsAsync<InvalidOperationException>(() => asA.SaveChangesAsync());
    }

    [Fact]
    public async Task Updating_another_accounts_probe_throws()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var probeOfA = await AddProbeAsync(a);

        // Attach bypasses the query filter: B names A's row by id without ever reading it.
        await using var asB = await CreateProbeContextAsync(b);
        asB.Probes.Update(new Probe { Id = probeOfA, AccountId = a });

        await Assert.ThrowsAsync<InvalidOperationException>(() => asB.SaveChangesAsync());
    }

    [Fact]
    public async Task Taking_over_another_accounts_probe_throws()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var probeOfA = await AddProbeAsync(a);

        // The true owner as the original value, the caller as the new one: the concurrency token alone
        // would match the row (account_id = a) and move it to B.
        await using (var asB = await CreateProbeContextAsync(b))
        {
            var probe = new Probe { Id = probeOfA, AccountId = a };
            asB.Probes.Attach(probe);
            probe.AccountId = b;

            await Assert.ThrowsAsync<InvalidOperationException>(() => asB.SaveChangesAsync());
        }

        await using var asA = await CreateProbeContextAsync(a);
        Assert.True(await asA.Probes.AnyAsync(probe => probe.Id == probeOfA));
    }

    [Fact]
    public async Task Deleting_another_accounts_probe_throws()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var probeOfA = await AddProbeAsync(a);

        await using var asB = await CreateProbeContextAsync(b);
        asB.Probes.Remove(new Probe { Id = probeOfA, AccountId = a });

        await Assert.ThrowsAsync<InvalidOperationException>(() => asB.SaveChangesAsync());
    }

    [Fact]
    public async Task Deleting_another_accounts_probe_with_a_forged_owner_touches_nothing()
    {
        var a = await CreateAccountAsync();
        var b = await CreateAccountAsync();
        var probeOfA = await AddProbeAsync(a);

        // The forged AccountId passes the change-tracker check; the account_id concurrency token stops it in SQL.
        await using (var asB = await CreateProbeContextAsync(b))
        {
            asB.Probes.Remove(new Probe { Id = probeOfA, AccountId = b });
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => asB.SaveChangesAsync());
        }

        await using var asA = await CreateProbeContextAsync(a);
        Assert.True(await asA.Probes.AnyAsync(probe => probe.Id == probeOfA));
    }

    [Fact]
    public void An_owned_type_under_an_unowned_root_fails_the_model()
    {
        // Building the model needs a provider, not a connection.
        using var db = new MixedHierarchyDbContext(
            new DbContextOptionsBuilder<MixedHierarchyDbContext>()
                .UseNpgsql("Host=localhost;Database=unused")
                .UseSnakeCaseNamingConvention()
                .Options);

        var error = Assert.Throws<InvalidOperationException>(() => db.Model);
        Assert.Contains(nameof(OwnedProbeChild), error.Message);
    }

    [Fact]
    public async Task Me_returns_each_callers_own_email()
    {
        var first = await RegisterAndLoginAsync();
        var second = await RegisterAndLoginAsync();

        Assert.Equal(first.Email, await GetMyEmailAsync(first.AccessToken));
        Assert.Equal(second.Email, await GetMyEmailAsync(second.AccessToken));
    }

    [Fact]
    public async Task Me_without_a_token_returns_401()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<ProbeDbContext> CreateProbeContextAsync(Guid? accountId)
    {
        var db = new ProbeDbContext(
            new DbContextOptionsBuilder<ProbeDbContext>()
                .UseNpgsql(api.GetConnectionString("probes"))
                .UseSnakeCaseNamingConvention()
                .Options,
            new CurrentAccount { Id = accountId });
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    // Probes carry a real FK to the account table, so each test account is a row in the probe database.
    private async Task<Guid> CreateAccountAsync()
    {
        await using var db = await CreateProbeContextAsync(null);
        var email = ApiFactory.NewEmail();
        var account = new Account { Id = Guid.NewGuid(), UserName = email, Email = email };
        db.Users.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private async Task AddProbesAsync(Guid accountId, int count)
    {
        await using var db = await CreateProbeContextAsync(accountId);
        for (var i = 0; i < count; i++)
        {
            db.Probes.Add(new Probe());
        }
        await db.SaveChangesAsync();
    }

    private async Task<Guid> AddProbeAsync(Guid accountId)
    {
        await using var db = await CreateProbeContextAsync(accountId);
        var probe = new Probe();
        db.Probes.Add(probe);
        await db.SaveChangesAsync();
        return probe.Id;
    }

    private async Task<(string Email, string AccessToken)> RegisterAndLoginAsync()
    {
        var email = ApiFactory.NewEmail();

        using var register = await api.RegisterAsync(email, ApiFactory.Password);
        register.EnsureSuccessStatusCode();

        using var login = await api.LoginAsync(email, ApiFactory.Password);
        login.EnsureSuccessStatusCode();
        var tokens = await login.Content.ReadFromJsonAsync<AccessTokenResponse>()
            ?? throw new InvalidOperationException("Login returned no token response.");

        return (email, tokens.AccessToken);
    }

    private async Task<string> GetMyEmailAsync(string accessToken)
    {
        using var client = api.CreateClient(accessToken);
        using var response = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        return me.Email;
    }
}
