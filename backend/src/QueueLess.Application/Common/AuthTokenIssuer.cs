using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using QueueLess.Application.Abstractions;
using QueueLess.Domain.Users;

namespace QueueLess.Application.Common;

/// <summary>Issues an access token plus a rotating refresh token for a user.</summary>
public sealed class AuthTokenIssuer(IAppDbContext db, ITokenService tokens, TimeProvider clock)
{
    public async Task<AuthResult> IssueAsync(User user, Guid? familyId, CancellationToken ct, RefreshToken? replacing = null)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tenant = await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == user.TenantId, ct);
        var staffId = await db.StaffMembers.IgnoreQueryFilters()
            .Where(s => s.TenantId == user.TenantId && s.UserId == user.Id)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);

        var (accessToken, accessExpires) = tokens.CreateAccessToken(user, staffId);

        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var hash = HashRefreshToken(raw);
        var refresh = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = hash,
            FamilyId = familyId ?? Guid.NewGuid(),
            CreatedAt = now,
            ExpiresAt = now + tokens.RefreshTokenLifetime,
        };
        replacing?.Revoke(now, hash);
        db.RefreshTokens.Add(refresh);
        await db.SaveChangesAsync(ct);

        return new AuthResult(accessToken, accessExpires, raw, refresh.ExpiresAt,
            new SessionUser(user.Id, user.FullName, user.Email, user.Role.ToString(), staffId, tenant.Id, tenant.Name, tenant.Slug));
    }

    public static string HashRefreshToken(string raw) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));
}
