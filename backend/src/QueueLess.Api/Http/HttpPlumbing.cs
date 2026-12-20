using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using QueueLess.Application.Abstractions;
using QueueLess.Domain.Common;
using QueueLess.Infrastructure.Identity;

namespace QueueLess.Api.Http;

public static class ResultHttpExtensions
{
    public static IResult ToHttp<T>(this Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblem();

    public static IResult ToHttp(this Result result) => result.IsSuccess ? TypedResults.NoContent() : result.Error!.ToProblem();

    public static IResult ToProblem(this Error error) => TypedResults.Problem(
        title: error.Message,
        statusCode: error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status500InternalServerError,
        },
        extensions: new Dictionary<string, object?> { ["code"] = error.Code });
}

/// <summary>Turns exceptions into RFC 7807 responses: validation 400, rule violations and races 409, the rest 500.</summary>
internal sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails problem = exception switch
        {
            RequestValidationException v => new HttpValidationProblemDetails(v.Errors.ToDictionary(e => e.Key, e => e.Value))
            {
                Title = "Please fix the highlighted fields.",
                Status = StatusCodes.Status400BadRequest,
            },
            DomainException d => Problem(StatusCodes.Status409Conflict, d.Message, d.Code),
            ConflictException c => Problem(StatusCodes.Status409Conflict, c.Message, c.Code),
            _ => Problem(StatusCodes.Status500InternalServerError, "Something went wrong on our side.", "server.error"),
        };

        if (problem.Status == StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);

        context.Response.StatusCode = problem.Status!.Value;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem, Exception = exception });
    }

    private static ProblemDetails Problem(int status, string title, string code) => new()
    {
        Status = status,
        Title = title,
        Extensions = { ["code"] = code },
    };
}

/// <summary>Signed-in requests act for the tenant in their token.</summary>
internal sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, ITenantContext tenant)
    {
        if (context.User.Identity?.IsAuthenticated == true && Guid.TryParse(context.User.FindFirst(Claims.TenantId)?.Value, out var tenantId))
            tenant.Use(tenantId);
        return next(context);
    }
}
