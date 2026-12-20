using QueueLess.Api.Http;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Common;
using QueueLess.Application.Features.Auth;

namespace QueueLess.Api.Endpoints;

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";
    private const string RefreshCookie = "ql_refresh";

    public sealed record SessionResponse(string AccessToken, DateTime AccessTokenExpiresAt, SessionUser User);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        auth.MapPost("/register", async (RegisterBusinessCommand command, ISender sender, HttpContext http, CancellationToken ct) =>
                Session(await sender.Send(command, ct), http))
            .RequireRateLimiting(RateLimitPolicy)
            .WithSummary("Create a business and its owner account");

        auth.MapPost("/login", async (LoginCommand command, ISender sender, HttpContext http, CancellationToken ct) =>
                Session(await sender.Send(command, ct), http))
            .RequireRateLimiting(RateLimitPolicy)
            .WithSummary("Sign in. The refresh token is set as an HttpOnly cookie.");

        auth.MapPost("/refresh", async (ISender sender, HttpContext http, CancellationToken ct) =>
            {
                // No cookie simply means "not signed in", which is normal for visitors, not an error.
                if (http.Request.Cookies[RefreshCookie] is not { Length: > 0 } token)
                    return TypedResults.NoContent();
                var result = await sender.Send(new RefreshSessionCommand(token), ct);
                if (!result.IsSuccess) http.Response.Cookies.Delete(RefreshCookie, CookieOptions(http, DateTime.UnixEpoch));
                return Session(result, http);
            })
            .WithSummary("Exchange the refresh cookie for a new access token (rotates the refresh token)");

        auth.MapPost("/logout", async (ISender sender, HttpContext http, CancellationToken ct) =>
            {
                if (http.Request.Cookies[RefreshCookie] is { Length: > 0 } token)
                    await sender.Send(new LogoutCommand(token), ct);
                http.Response.Cookies.Delete(RefreshCookie, CookieOptions(http, DateTime.UnixEpoch));
                return TypedResults.NoContent();
            })
            .WithSummary("Revoke the current session");

        auth.MapGet("/me", async (ISender sender, CancellationToken ct) => (await sender.Send(new GetCurrentUserQuery(), ct)).ToHttp())
            .RequireAuthorization()
            .WithSummary("The signed-in user and their business");
    }

    /// <summary>The access token goes in the body (kept in memory by the SPA); the refresh token never leaves the cookie.</summary>
    private static IResult Session(Result<AuthResult> result, HttpContext http)
    {
        if (!result.IsSuccess) return result.Error!.ToProblem();
        var auth = result.Value;
        http.Response.Cookies.Append(RefreshCookie, auth.RefreshToken, CookieOptions(http, auth.RefreshTokenExpiresAt));
        return TypedResults.Ok(new SessionResponse(auth.AccessToken, auth.AccessTokenExpiresAt, auth.User));
    }

    private static CookieOptions CookieOptions(HttpContext http, DateTime expires) => new()
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps || !http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment(),
        SameSite = SameSiteMode.Strict,
        Path = "/api/auth",
        Expires = expires,
    };
}
