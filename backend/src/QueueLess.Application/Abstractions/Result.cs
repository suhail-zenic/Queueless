namespace QueueLess.Application.Abstractions;

public enum ErrorType { Validation, NotFound, Conflict, Unauthorized, Forbidden }

/// <summary>An expected business failure. The API turns it into an RFC 7807 problem response.</summary>
public sealed record Error(string Code, string Message, ErrorType Type)
{
    public static Error NotFound(string what) =>
        new($"{what.ToLowerInvariant().Replace(' ', '_')}.not_found", $"{what} was not found.", ErrorType.NotFound);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);
    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);
    public static Error Unauthorized(string message) => new("auth.unauthorized", message, ErrorType.Unauthorized);
    public static Error Forbidden(string message) => new("auth.forbidden", message, ErrorType.Forbidden);
}

/// <summary>Success, or an <see cref="Error"/>. Handlers return results for expected outcomes rather than throwing.</summary>
public class Result
{
    protected Result(Error? error) => Error = error;

    public Error? Error { get; }
    public bool IsSuccess => Error is null;

    public static Result Success() => new(null);

    public static implicit operator Result(Error error) => new(error);
}

public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value) : base(null) => _value = value;
    private Result(Error error) : base(error) { }

    public T Value => IsSuccess ? _value! : throw new InvalidOperationException($"Result failed: {Error!.Code}");

    public static implicit operator Result<T>(T value) => new(value);
    public static implicit operator Result<T>(Error error) => new(error);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>Request validation failed (thrown by the validation pipeline, rendered as 400).</summary>
public sealed class RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("One or more validation errors occurred.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>A write lost a race, for example two people booking the same slot at once (rendered as 409).</summary>
public sealed class ConflictException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
