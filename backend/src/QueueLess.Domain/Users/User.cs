using QueueLess.Domain.Common;

namespace QueueLess.Domain.Users;

public enum UserRole { Owner, Staff }

public sealed class User : Entity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public required string Email { get; set; }
    public required string FullName { get; set; }
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// A long-lived refresh token. Only its SHA-256 hash is stored. Tokens rotate on every use, and
/// presenting an already-used token revokes its whole family, which catches stolen tokens.
/// </summary>
public sealed class RefreshToken : Entity
{
    public Guid UserId { get; init; }
    public required string TokenHash { get; init; }
    public Guid FamilyId { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? RevokedAt { get; private set; }
    public string? ReplacedByHash { get; private set; }

    public bool IsActive(DateTime now) => RevokedAt is null && ExpiresAt > now;

    public void Revoke(DateTime now, string? replacedByHash = null)
    {
        RevokedAt ??= now;
        ReplacedByHash ??= replacedByHash;
    }
}
