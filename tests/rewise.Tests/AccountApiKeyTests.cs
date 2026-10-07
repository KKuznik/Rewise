using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using rewise.Data;
using rewise.Settings;
using Xunit;

namespace rewise.Tests;

// The account's model key at rest: encrypted by Data Protection, under the FR-003 barrier, readable by any host
// on the same database because the key ring lives there too.
public sealed class AccountApiKeyTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    // Distinctive, so a leak of any part of it is easy to spot.
    private static string NewPlaintext() => $"sk-LEAK-MARKER-{Guid.NewGuid():N}";

    [Fact]
    public async Task The_database_holds_only_ciphertext_and_the_last_four_characters()
    {
        var account = await api.CreateAccountRowAsync();
        var plaintext = NewPlaintext();

        Assert.Equal(AccountApiKeySaveResult.Saved, await SaveAsync(api, account, plaintext));

        await using var db = api.CreateContext(account);
        var row = await db.AccountApiKeys.SingleAsync();
        Assert.Equal(plaintext[^4..], row.Last4);
        // No fragment longer than Last4 appears in the ciphertext.
        for (var start = 0; start + 5 <= plaintext.Length; start++)
        {
            Assert.DoesNotContain(plaintext.Substring(start, 5), row.ProtectedKey, StringComparison.Ordinal);
        }
        Assert.Equal(plaintext, await GetPlaintextAsync(api, account));
    }

    [Fact]
    public async Task Another_account_neither_sees_nor_overwrites_nor_removes_the_key()
    {
        var owner = await api.CreateAccountRowAsync();
        var other = await api.CreateAccountRowAsync();
        var ownerKey = NewPlaintext();
        await SaveAsync(api, owner, ownerKey);

        var otherStatus = await GetStatusAsync(api, other);
        Assert.False(otherStatus.Configured);
        Assert.Null(otherStatus.Last4);
        Assert.Null(await GetPlaintextAsync(api, other));

        // The other account's save adds its own key and its remove touches only that one.
        var otherKey = NewPlaintext();
        Assert.Equal(AccountApiKeySaveResult.Saved, await SaveAsync(api, other, otherKey));
        Assert.Equal(otherKey, await GetPlaintextAsync(api, other));
        await RemoveAsync(api, other);

        Assert.Equal(ownerKey, await GetPlaintextAsync(api, owner));
        var ownerStatus = await GetStatusAsync(api, owner);
        Assert.True(ownerStatus.Configured);
        Assert.Equal(ownerKey[^4..], ownerStatus.Last4);
        await using var asOther = api.CreateContext(other);
        Assert.False(await asOther.AccountApiKeys.AnyAsync());
    }

    [Fact]
    public async Task A_key_saved_by_one_host_is_decrypted_by_another_host_on_the_same_database()
    {
        var account = await api.CreateAccountRowAsync();
        var plaintext = NewPlaintext();
        await SaveAsync(api, account, plaintext);

        // A separate host with its own service provider and key-ring cache: a restart or another replica.
        await using var restarted = api.WithWebHostBuilder(_ => { });

        Assert.Equal(plaintext, await GetPlaintextAsync(restarted, account));
        // The ring comes from Postgres, not a per-machine directory that would make this pass by accident.
        var repository = restarted.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository;
        Assert.IsType<EntityFrameworkCoreXmlRepository<RewiseDbContext>>(repository);
        await using var db = api.CreateContext();
        Assert.True(await db.DataProtectionKeys.AnyAsync());
    }

    [Fact]
    public async Task A_bearer_token_issued_by_one_host_is_accepted_by_another_host()
    {
        using var caller = await api.CreateCallerAsync();
        var token = caller.Client.DefaultRequestHeaders.Authorization;
        Assert.NotNull(token);

        await using var restarted = api.WithWebHostBuilder(_ => { });
        using var client = restarted.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(token.Scheme, token.Parameter);
        using var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_second_save_replaces_the_key()
    {
        var account = await api.CreateAccountRowAsync();
        await SaveAsync(api, account, NewPlaintext());
        var replacement = NewPlaintext();

        Assert.Equal(AccountApiKeySaveResult.Saved, await SaveAsync(api, account, replacement));

        Assert.Equal(replacement, await GetPlaintextAsync(api, account));
        Assert.Equal(replacement[^4..], (await GetStatusAsync(api, account)).Last4);
        await using var db = api.CreateContext(account);
        Assert.Equal(1, await db.AccountApiKeys.CountAsync());
    }

    [Fact]
    public async Task Removing_the_key_leaves_it_not_configured()
    {
        var account = await api.CreateAccountRowAsync();
        await SaveAsync(api, account, NewPlaintext());

        await RemoveAsync(api, account);
        // Removing a key that is not there is not an error.
        await RemoveAsync(api, account);

        var status = await GetStatusAsync(api, account);
        Assert.False(status.Configured);
        Assert.Null(status.Last4);
        Assert.Null(status.UpdatedAt);
        Assert.Null(await GetPlaintextAsync(api, account));
    }

    // Parallel first saves of one account: the unique index decides, so each save is Saved or Conflict (never an
    // exception) and exactly one key remains. Whether any of them actually collides depends on timing.
    [Fact]
    public async Task Parallel_first_saves_leave_one_key_and_never_throw()
    {
        var account = await api.CreateAccountRowAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var keys = Enumerable.Range(0, 8).Select(_ => NewPlaintext()).ToList();
        var saves = keys.Select(async key =>
        {
            await gate.Task;
            return await SaveAsync(api, account, key);
        }).ToList();

        gate.SetResult();
        var results = await Task.WhenAll(saves);

        Assert.Contains(AccountApiKeySaveResult.Saved, results);
        await using var db = api.CreateContext(account);
        var row = await db.AccountApiKeys.SingleAsync();
        Assert.Contains(await GetPlaintextAsync(api, account), keys);
        Assert.Equal(4, row.Last4.Length);
    }

    // The service as an /api request or the generation worker would use it: a scope with the account set.
    private static async Task<T> AsAccountAsync<T>(
        WebApplicationFactory<Program> host, Guid accountId, Func<AccountApiKeys, Task<T>> action)
    {
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = accountId;
        return await action(scope.ServiceProvider.GetRequiredService<AccountApiKeys>());
    }

    private static Task<AccountApiKeySaveResult> SaveAsync(WebApplicationFactory<Program> host, Guid accountId, string plaintext) =>
        AsAccountAsync(host, accountId, keys => keys.SaveAsync(plaintext, CancellationToken.None));

    private static Task<string?> GetPlaintextAsync(WebApplicationFactory<Program> host, Guid accountId) =>
        AsAccountAsync(host, accountId, keys => keys.GetPlaintextAsync(CancellationToken.None));

    private static Task<AccountApiKeyStatus> GetStatusAsync(WebApplicationFactory<Program> host, Guid accountId) =>
        AsAccountAsync(host, accountId, keys => keys.GetStatusAsync(CancellationToken.None));

    private static Task RemoveAsync(WebApplicationFactory<Program> host, Guid accountId) =>
        AsAccountAsync(host, accountId, async keys =>
        {
            await keys.RemoveAsync(CancellationToken.None);
            return true;
        });
}
