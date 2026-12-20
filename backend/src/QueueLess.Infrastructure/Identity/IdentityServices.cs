using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QueueLess.Application.Abstractions;
using QueueLess.Domain.Users;

namespace QueueLess.Infrastructure.Identity;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "queueless";
    public string Audience { get; set; } = "queueless";

    /// <summary>At least 32 characters. Set it from a secret in production.</summary>
    public string SigningKey { get; set; } = "";

    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 14;

    public SymmetricSecurityKey Key() => new(Encoding.UTF8.GetBytes(SigningKey));
}

public static class Claims
{
    public const string TenantId = "tenant_id";
    public const string StaffId = "staff_id";
    public const string Role = "role";
    public const string Subject = "sub";
}

internal sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock) : ITokenService
{
    private readonly JsonWebTokenHandler _handler = new();

    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(options.Value.RefreshTokenDays);

    public (string Token, DateTime ExpiresAt) CreateAccessToken(User user, Guid? staffMemberId)
    {
        var o = options.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(o.AccessTokenMinutes);

        var claims = new Dictionary<string, object>
        {
            [Claims.Subject] = user.Id.ToString(),
            ["email"] = user.Email,
            ["name"] = user.FullName,
            [Claims.Role] = user.Role.ToString(),
            [Claims.TenantId] = user.TenantId.ToString(),
        };
        if (staffMemberId is { } staffId) claims[Claims.StaffId] = staffId.ToString();

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            Claims = claims,
            SigningCredentials = new SigningCredentials(o.Key(), SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }
}

internal sealed class PasswordService : IPasswordService
{
    private readonly PasswordHasher<User> _hasher = new();

    public string Hash(User user, string password) => _hasher.HashPassword(user, password);

    public (bool Valid, bool NeedsRehash) Verify(User user, string password) =>
        _hasher.VerifyHashedPassword(user, user.PasswordHash, password) switch
        {
            PasswordVerificationResult.Success => (true, false),
            PasswordVerificationResult.SuccessRehashNeeded => (true, true),
            _ => (false, false),
        };
}

internal sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }

    public void Use(Guid tenantId)
    {
        if (TenantId is { } current && current != tenantId)
            throw new InvalidOperationException("The tenant for this request is already set.");
        TenantId = tenantId;
    }
}

internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public Guid? UserId => Guid.TryParse(Principal?.FindFirstValue(Claims.Subject), out var id) ? id : null;
    public UserRole? Role => Enum.TryParse<UserRole>(Principal?.FindFirstValue(Claims.Role), out var role) ? role : null;
    public Guid? StaffMemberId => Guid.TryParse(Principal?.FindFirstValue(Claims.StaffId), out var id) ? id : null;
}

/// <summary>HMAC-SHA256 of the booking id: a stateless capability token for "manage booking" links.</summary>
internal sealed class BookingLinkSigner(IOptions<JwtOptions> options) : IBookingLinkSigner
{
    private readonly byte[] _key = SHA256.HashData(Encoding.UTF8.GetBytes("booking-links:" + options.Value.SigningKey));

    public string Sign(Guid bookingId) => Base64UrlEncoder.Encode(Mac(bookingId));

    public bool Verify(Guid bookingId, string token)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(Mac(bookingId), Base64UrlEncoder.DecodeBytes(token));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private byte[] Mac(Guid bookingId) => HMACSHA256.HashData(_key, bookingId.ToByteArray())[..18];
}

public sealed class AppOptions
{
    /// <summary>Where the web app is served; used to build links in emails and checkout redirects.</summary>
    public string PublicUrl { get; set; } = "http://localhost:5173";
}

internal sealed class AppUrls(IOptions<AppOptions> options) : IAppUrls
{
    private string Base => options.Value.PublicUrl.TrimEnd('/');

    public string ManageBooking(string reference, string token) =>
        $"{Base}/booking/{reference}?token={Uri.EscapeDataString(token)}";

    public string PaymentReturn(string reference, string token, bool cancelled) =>
        $"{ManageBooking(reference, token)}&payment={(cancelled ? "cancelled" : "success")}";
}
