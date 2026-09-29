using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using rewise.Data;

namespace rewise.Api;

// The /api group filter that supplies the caller's account id (CLAUDE.md). Authorization has already
// rejected requests without a valid token; this is the defense for a token without a usable account id.
public sealed class CurrentAccountFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;

        // Register, login and refresh run before there is an account; they must not be scoped to one.
        if (httpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return await next(context);
        }

        if (!Guid.TryParse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
        {
            return TypedResults.Unauthorized();
        }

        httpContext.RequestServices.GetRequiredService<CurrentAccount>().Id = accountId;
        return await next(context);
    }
}
