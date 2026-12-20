namespace QueueLess.Domain.Common;

public abstract class Entity
{
    /// <summary>Time-ordered UUIDv7: friendly to B-tree indexes, unlike random v4 ids.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();
}

/// <summary>Marks data that belongs to a single business. The persistence layer filters and stamps it automatically.</summary>
public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

/// <summary>A business rule was violated, for example cancelling a booking that has already happened.</summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
