using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace rewise.Tests;

// Pins the agreed auth behavior: register, login, lockout, refresh and logout over HTTP.
public sealed class AuthTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Register_then_login_returns_tokens()
    {
        var email = ApiFactory.NewEmail();

        using var register = await api.RegisterAsync(email, ApiFactory.Password);
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        using var login = await api.LoginAsync(email, ApiFactory.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var tokens = await login.Content.ReadFromJsonAsync<AccessTokenResponse>();
        Assert.NotNull(tokens);
        Assert.False(string.IsNullOrEmpty(tokens.AccessToken));
        Assert.False(string.IsNullOrEmpty(tokens.RefreshToken));

        // Guards the test host itself: the app must write to the container, not to a local database.
        await using var db = api.CreateContext();
        Assert.True(await db.Users.AnyAsync(a => a.Email == email));
    }

    [Fact]
    public async Task Duplicate_email_returns_400_DuplicateUserName()
    {
        var email = ApiFactory.NewEmail();
        using var first = await api.RegisterAsync(email, ApiFactory.Password);
        first.EnsureSuccessStatusCode();

        using var second = await api.RegisterAsync(email, ApiFactory.Password);

        var errors = await ReadValidationErrorsAsync(second);
        Assert.Contains("DuplicateUserName", errors.Keys);
    }

    [Fact]
    public async Task Concurrent_registrations_of_one_email_create_one_account_and_return_400_for_the_rest()
    {
        var email = ApiFactory.NewEmail();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => api.RegisterAsync(email, ApiFactory.Password)));
        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
                r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task Email_with_characters_outside_the_default_username_set_can_register()
    {
        using var response = await api.RegisterAsync($"o'brien+{Guid.NewGuid():N}@example.test", ApiFactory.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Password_of_11_chars_is_rejected_and_12_chars_accepted()
    {
        using var tooShort = await api.RegisterAsync(ApiFactory.NewEmail(), new string('a', 11));
        var errors = await ReadValidationErrorsAsync(tooShort);
        Assert.Contains("PasswordTooShort", errors.Keys);

        using var longEnough = await api.RegisterAsync(ApiFactory.NewEmail(), new string('a', 12));
        Assert.Equal(HttpStatusCode.OK, longEnough.StatusCode);
    }

    [Fact]
    public async Task Invalid_email_returns_400_InvalidEmail()
    {
        using var response = await api.RegisterAsync("not-an-email", ApiFactory.Password);

        var errors = await ReadValidationErrorsAsync(response);
        Assert.Contains("InvalidEmail", errors.Keys);
    }

    [Fact]
    public async Task Wrong_password_returns_401()
    {
        var email = ApiFactory.NewEmail();
        using var register = await api.RegisterAsync(email, ApiFactory.Password);
        register.EnsureSuccessStatusCode();

        using var login = await api.LoginAsync(email, "wrong password, long enough");

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_out()
    {
        var email = ApiFactory.NewEmail();
        using var register = await api.RegisterAsync(email, ApiFactory.Password);
        register.EnsureSuccessStatusCode();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var wrong = await api.LoginAsync(email, "wrong password, long enough");
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var correct = await api.LoginAsync(email, ApiFactory.Password);

        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
    }

    [Fact]
    public async Task Api_route_without_a_token_returns_401()
    {
        // Logout is the only /api route that requires a token in this phase.
        using var client = api.CreateClient();

        using var response = await client.PostAsync("/api/auth/logout", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Health_without_a_token_returns_200()
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_returns_new_tokens()
    {
        var tokens = await api.RegisterAndLoginAsync();
        using var client = api.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = tokens.RefreshToken });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var refreshed = await response.Content.ReadFromJsonAsync<AccessTokenResponse>();
        Assert.NotNull(refreshed);
        Assert.False(string.IsNullOrEmpty(refreshed.AccessToken));
        Assert.False(string.IsNullOrEmpty(refreshed.RefreshToken));
    }

    [Fact]
    public async Task Refresh_after_logout_returns_401()
    {
        var tokens = await api.RegisterAndLoginAsync();

        using (var authenticated = api.CreateClient(tokens.AccessToken))
        using (var logout = await authenticated.PostAsync("/api/auth/logout", content: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        using var client = api.CreateClient();
        using var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = tokens.RefreshToken });

        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    private static async Task<IDictionary<string, string[]>> ReadValidationErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        return problem.Errors;
    }
}
