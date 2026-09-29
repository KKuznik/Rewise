using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using rewise.Data;

namespace rewise.Api;

public sealed record MeResponse(string Email);

// Who is logged in: the first call the library screen makes.
public static class MeEndpoints
{
    public static RouteGroupBuilder MapMeEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/me", GetMeAsync);
        return api;
    }

    private static async Task<Results<Ok<MeResponse>, UnauthorizedHttpResult>> GetMeAsync(
        ICurrentAccount currentAccount, RewiseDbContext db, CancellationToken cancellationToken)
    {
        if (currentAccount.Id is not { } accountId)
        {
            return TypedResults.Unauthorized();
        }

        // Account is the owner, not IAccountOwned, so it has no query filter: a plain lookup by the caller's own id.
        var email = await db.Users
            .Where(account => account.Id == accountId)
            .Select(account => account.Email)
            .SingleOrDefaultAsync(cancellationToken);

        // A valid token for a deleted account, or an account without an email, has no one to show.
        return email is null ? TypedResults.Unauthorized() : TypedResults.Ok(new MeResponse(email));
    }
}
