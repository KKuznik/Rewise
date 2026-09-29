using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using rewise.Data;

namespace rewise.Api;

// Nullable on purpose: a missing field reaches the handler and becomes a 400, not a JSON binding failure.
public sealed record CredentialsRequest(string? Email, string? Password);

public sealed record RefreshTokenRequest(string? RefreshToken);

// Thin Identity endpoints, modelled on .NET 8's MapIdentityApi but limited to what the product needs.
public static class AuthEndpoints
{
    // One message for every login failure (wrong password, unknown email, lockout). This does not make the API
    // non-enumerating: register answers DuplicateUserName, and an unknown email skips password hashing, so it
    // answers faster. Open registration accepts that; rate limiting before the public deploy is an F-01 requirement.
    private const string LoginFailedDetail = "Invalid email or password.";

    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth");

        // Anonymous per endpoint rather than on the group, so logout cannot inherit anonymity by accident.
        auth.MapPost("/register", RegisterAsync).AllowAnonymous();
        auth.MapPost("/login", LoginAsync).AllowAnonymous();
        auth.MapPost("/refresh", RefreshAsync).AllowAnonymous();
        auth.MapPost("/logout", LogoutAsync).RequireAuthorization();

        return api;
    }

    private static async Task<Results<Ok, ValidationProblem>> RegisterAsync(
        CredentialsRequest request, UserManager<Account> userManager)
    {
        var email = request.Email;
        if (string.IsNullOrWhiteSpace(email) || !new EmailAddressAttribute().IsValid(email))
        {
            return CreateValidationProblem(IdentityResult.Failed(userManager.ErrorDescriber.InvalidEmail(email)));
        }

        // The email doubles as the UserName. An empty password still goes through the validators (PasswordTooShort).
        var account = new Account { UserName = email, Email = email };
        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(account, request.Password ?? string.Empty);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two registrations of one email both pass UserManager's check; the unique index stops the second.
            return CreateValidationProblem(IdentityResult.Failed(userManager.ErrorDescriber.DuplicateUserName(email)));
        }

        return result.Succeeded ? TypedResults.Ok() : CreateValidationProblem(result);
    }

    private static async Task<Results<EmptyHttpResult, ProblemHttpResult>> LoginAsync(
        CredentialsRequest request, SignInManager<Account> signInManager)
    {
        if (string.IsNullOrEmpty(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return LoginFailed();
        }

        // The bearer handler writes the AccessTokenResponse during sign-in.
        signInManager.AuthenticationScheme = IdentityConstants.BearerScheme;
        var result = await signInManager.PasswordSignInAsync(
            request.Email, request.Password, isPersistent: false, lockoutOnFailure: true);

        return result.Succeeded ? TypedResults.Empty : LoginFailed();
    }

    private static async Task<Results<SignInHttpResult, ChallengeHttpResult>> RefreshAsync(
        RefreshTokenRequest request,
        SignInManager<Account> signInManager,
        IOptionsMonitor<BearerTokenOptions> bearerOptions,
        TimeProvider time)
    {
        if (string.IsNullOrEmpty(request.RefreshToken))
        {
            return TypedResults.Challenge();
        }

        var protector = bearerOptions.Get(IdentityConstants.BearerScheme).RefreshTokenProtector;
        var ticket = protector.Unprotect(request.RefreshToken);

        // The security stamp check is what makes logout revoke refresh tokens.
        if (ticket?.Properties.ExpiresUtc is not { } expiresUtc ||
            time.GetUtcNow() >= expiresUtc ||
            await signInManager.ValidateSecurityStampAsync(ticket.Principal) is not { } account)
        {
            return TypedResults.Challenge();
        }

        var principal = await signInManager.CreateUserPrincipalAsync(account);
        return TypedResults.SignIn(principal, authenticationScheme: IdentityConstants.BearerScheme);
    }

    private static async Task<Results<NoContent, UnauthorizedHttpResult>> LogoutAsync(
        HttpContext context, UserManager<Account> userManager)
    {
        if (await userManager.GetUserAsync(context.User) is not { } account)
        {
            return TypedResults.Unauthorized();
        }

        // Bearer tokens cannot be deleted server-side; rotating the stamp invalidates every refresh token.
        // An issued access token stays valid until it expires (1 h).
        await userManager.UpdateSecurityStampAsync(account);
        return TypedResults.NoContent();
    }

    private static ProblemHttpResult LoginFailed() =>
        TypedResults.Problem(detail: LoginFailedDetail, statusCode: StatusCodes.Status401Unauthorized);

    // Same shape as MapIdentityApi: the Identity error code is the key, its descriptions the values.
    private static ValidationProblem CreateValidationProblem(IdentityResult result)
    {
        var errors = result.Errors
            .GroupBy(error => error.Code)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray());

        return TypedResults.ValidationProblem(errors);
    }
}
