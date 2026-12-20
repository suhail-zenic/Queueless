using Microsoft.EntityFrameworkCore;
using QueueLess.Domain.Bookings;
using QueueLess.Domain.Catalog;
using QueueLess.Domain.Notifications;
using QueueLess.Domain.Tenants;
using QueueLess.Domain.Users;

namespace QueueLess.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Tenant> Tenants { get; }
    DbSet<User> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<Service> Services { get; }
    DbSet<StaffMember> StaffMembers { get; }
    DbSet<WorkingHours> WorkingHours { get; }
    DbSet<Booking> Bookings { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The business the current request acts for. Signed-in users get it from their token; public
/// booking requests get it from the URL slug. Every tenant-owned query is filtered by it.
/// </summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
    void Use(Guid tenantId);
}

public interface ICurrentUser
{
    Guid? UserId { get; }
    UserRole? Role { get; }

    /// <summary>For staff logins: the staff profile, which limits what they can see.</summary>
    Guid? StaffMemberId { get; }
}

public interface ITokenService
{
    (string Token, DateTime ExpiresAt) CreateAccessToken(User user, Guid? staffMemberId);
    TimeSpan RefreshTokenLifetime { get; }
}

public interface IPasswordService
{
    string Hash(User user, string password);

    /// <returns>Whether the password matches, and whether the stored hash should be upgraded.</returns>
    (bool Valid, bool NeedsRehash) Verify(User user, string password);
}

/// <summary>Stateless HMAC-signed tokens for the customer's "manage booking" links.</summary>
public interface IBookingLinkSigner
{
    string Sign(Guid bookingId);
    bool Verify(Guid bookingId, string token);
}

public interface IAppUrls
{
    string ManageBooking(string reference, string token);
    string PaymentReturn(string reference, string token, bool cancelled);
}

public sealed record CheckoutRequest(
    Booking Booking, string BusinessName, string ServiceName, string CustomerEmail,
    string SuccessUrl, string CancelUrl, DateTime ExpiresAt);

public sealed record CheckoutSession(string SessionId, string Url);

public interface IPaymentGateway
{
    /// <summary>True when no payment provider is configured and a built-in test checkout is used instead.</summary>
    bool IsSimulated { get; }

    Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken);
}
