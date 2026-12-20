using System.Text.RegularExpressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Common;
using QueueLess.Domain.Catalog;
using QueueLess.Domain.Tenants;
using QueueLess.Domain.Users;

namespace QueueLess.Application.Features.Auth;

// ---------------------------------------------------------------- Register a new business

public sealed record RegisterBusinessCommand(
    string BusinessName, string OwnerName, string Email, string Password, string TimeZoneId, string Currency)
    : IRequest<Result<AuthResult>>;

public sealed class RegisterBusinessValidator : AbstractValidator<RegisterBusinessCommand>
{
    public RegisterBusinessValidator()
    {
        RuleFor(x => x.BusinessName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.OwnerName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(200);
        RuleFor(x => x.Password).PasswordRules();
        RuleFor(x => x.TimeZoneId).Must(Validation.IsTimeZone).WithMessage("Unknown time zone.");
        RuleFor(x => x.Currency).Matches("^[A-Z]{3}$").WithMessage("Use a 3-letter ISO currency code, e.g. USD.");
    }
}

internal sealed partial class RegisterBusinessHandler(
    IAppDbContext db, ITenantContext tenantContext, IPasswordService passwords, AuthTokenIssuer issuer)
    : IRequestHandler<RegisterBusinessCommand, Result<AuthResult>>
{
    public async Task<Result<AuthResult>> Handle(RegisterBusinessCommand request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == email, ct))
            return Error.Conflict("auth.email_taken", "An account with this email already exists.");

        var tenant = new Tenant
        {
            Name = request.BusinessName.Trim(),
            Slug = await UniqueSlugAsync(request.BusinessName, ct),
            TimeZoneId = request.TimeZoneId,
            Currency = request.Currency,
        };
        db.Tenants.Add(tenant);
        tenantContext.Use(tenant.Id);

        var owner = new User { TenantId = tenant.Id, Email = email, FullName = request.OwnerName.Trim(), Role = UserRole.Owner };
        owner.PasswordHash = passwords.Hash(owner, request.Password);
        db.Users.Add(owner);

        // Start with a bookable setup: the owner as a staff member, weekday hours and one service.
        var staff = new StaffMember
        {
            TenantId = tenant.Id,
            Name = owner.FullName,
            Email = email,
            Title = "Owner",
            UserId = owner.Id,
            WorkingHours = [.. Enumerable.Range(1, 5).Select(d => WorkingHours.Create((DayOfWeek)d, new(9, 0), new(17, 0)))],
        };
        db.StaffMembers.Add(staff);
        db.Services.Add(new Service
        {
            TenantId = tenant.Id,
            Name = "Consultation",
            Description = "A 30-minute introductory session.",
            DurationMinutes = 30,
            Price = 0,
            Staff = [staff],
        });

        await db.SaveChangesAsync(ct);
        return await issuer.IssueAsync(owner, null, ct);
    }

    private async Task<string> UniqueSlugAsync(string name, CancellationToken ct)
    {
        var baseSlug = NonSlugChars().Replace(name.Trim().ToLowerInvariant(), "-").Trim('-');
        if (baseSlug.Length < 3) baseSlug = "business";
        if (baseSlug.Length > 40) baseSlug = baseSlug[..40].TrimEnd('-');

        var slug = baseSlug;
        for (var i = 2; await db.Tenants.AnyAsync(t => t.Slug == slug, ct); i++) slug = $"{baseSlug}-{i}";
        return slug;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugChars();
}

// ---------------------------------------------------------------- Login

public sealed record LoginCommand(string Email, string Password) : IRequest<Result<AuthResult>>;

public sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.Email).NotEmpty();
        RuleFor(x => x.Password).NotEmpty();
    }
}

internal sealed class LoginHandler(IAppDbContext db, IPasswordService passwords, AuthTokenIssuer issuer)
    : IRequestHandler<LoginCommand, Result<AuthResult>>
{
    public async Task<Result<AuthResult>> Handle(LoginCommand request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email == email, ct);

        // Same message whether the email or the password is wrong, so accounts can't be enumerated.
        if (user is null) return Error.Unauthorized("Invalid email or password.");
        var (valid, needsRehash) = passwords.Verify(user, request.Password);
        if (!valid) return Error.Unauthorized("Invalid email or password.");

        if (needsRehash) user.PasswordHash = passwords.Hash(user, request.Password);
        return await issuer.IssueAsync(user, null, ct);
    }
}

// ---------------------------------------------------------------- Refresh (rotation + reuse detection)

public sealed record RefreshSessionCommand(string RefreshToken) : IRequest<Result<AuthResult>>;

internal sealed class RefreshSessionHandler(IAppDbContext db, AuthTokenIssuer issuer, TimeProvider clock)
    : IRequestHandler<RefreshSessionCommand, Result<AuthResult>>
{
    public async Task<Result<AuthResult>> Handle(RefreshSessionCommand request, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = AuthTokenIssuer.HashRefreshToken(request.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null) return Error.Unauthorized("Session not found.");

        if (token.RevokedAt is not null)
        {
            // A rotated token was used again, so it may have been stolen: end the whole session family.
            var family = await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAt == null).ToListAsync(ct);
            family.ForEach(t => t.Revoke(now));
            await db.SaveChangesAsync(ct);
            return Error.Unauthorized("Session was revoked. Please sign in again.");
        }
        if (!token.IsActive(now)) return Error.Unauthorized("Session expired. Please sign in again.");

        var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == token.UserId, ct);
        if (user is null) return Error.Unauthorized("Account no longer exists.");

        return await issuer.IssueAsync(user, token.FamilyId, ct, replacing: token);
    }
}

// ---------------------------------------------------------------- Logout

public sealed record LogoutCommand(string RefreshToken) : IRequest<Result>;

internal sealed class LogoutHandler(IAppDbContext db, TimeProvider clock) : IRequestHandler<LogoutCommand, Result>
{
    public async Task<Result> Handle(LogoutCommand request, CancellationToken ct)
    {
        var hash = AuthTokenIssuer.HashRefreshToken(request.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is not null)
        {
            token.Revoke(clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(ct);
        }
        return Result.Success();
    }
}

// ---------------------------------------------------------------- Current user

public sealed record GetCurrentUserQuery : IRequest<Result<SessionUser>>;

internal sealed class GetCurrentUserHandler(IAppDbContext db, ICurrentUser currentUser)
    : IRequestHandler<GetCurrentUserQuery, Result<SessionUser>>
{
    public async Task<Result<SessionUser>> Handle(GetCurrentUserQuery request, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == currentUser.UserId, ct);
        if (user is null) return Error.Unauthorized("Not signed in.");
        var tenant = await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == user.TenantId, ct);
        return new SessionUser(user.Id, user.FullName, user.Email, user.Role.ToString(), currentUser.StaffMemberId,
            tenant.Id, tenant.Name, tenant.Slug);
    }
}

// ---------------------------------------------------------------- Shared validation rules

internal static class Validation
{
    public static IRuleBuilderOptions<T, string> PasswordRules<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MinimumLength(8).MaximumLength(100)
            .Matches("[A-Za-z]").WithMessage("Password must contain a letter.")
            .Matches("[0-9]").WithMessage("Password must contain a number.");

    public static bool IsTimeZone(string? id) => !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _);

    public static bool IsHexColor(string? color) => color is not null && Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$");
}
