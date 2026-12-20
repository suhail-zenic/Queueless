using FluentValidation;
using Microsoft.EntityFrameworkCore;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Features.Auth;
using QueueLess.Domain.Notifications;

namespace QueueLess.Application.Features.Settings;

public sealed record SettingsDto(
    string Name, string Slug, string? Description, string? Phone, string? Address, string TimeZoneId, string Currency,
    string BrandColor, int SlotIntervalMinutes, int MinNoticeMinutes, int MaxAdvanceDays, int CancellationNoticeHours);

public sealed record GetSettingsQuery : IRequest<SettingsDto>;

internal sealed class GetSettingsHandler(IAppDbContext db, ITenantContext tenant) : IRequestHandler<GetSettingsQuery, SettingsDto>
{
    public async Task<SettingsDto> Handle(GetSettingsQuery request, CancellationToken ct)
    {
        var t = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == tenant.TenantId, ct);
        return new SettingsDto(t.Name, t.Slug, t.Description, t.Phone, t.Address, t.TimeZoneId, t.Currency, t.BrandColor,
            t.Policy.SlotIntervalMinutes, t.Policy.MinNoticeMinutes, t.Policy.MaxAdvanceDays, t.Policy.CancellationNoticeHours);
    }
}

public sealed record UpdateSettingsCommand(SettingsDto Settings) : IRequest<Result<SettingsDto>>;

public sealed class UpdateSettingsValidator : AbstractValidator<UpdateSettingsCommand>
{
    public UpdateSettingsValidator()
    {
        RuleFor(x => x.Settings.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Settings.Slug).NotEmpty().Matches("^[a-z0-9]+(-[a-z0-9]+)*$").Length(3, 50)
            .WithMessage("Use 3–50 lowercase letters, numbers and dashes.");
        RuleFor(x => x.Settings.Description).MaximumLength(500);
        RuleFor(x => x.Settings.Phone).MaximumLength(30);
        RuleFor(x => x.Settings.Address).MaximumLength(200);
        RuleFor(x => x.Settings.TimeZoneId).Must(Validation.IsTimeZone).WithMessage("Unknown time zone.");
        RuleFor(x => x.Settings.Currency).Matches("^[A-Z]{3}$");
        RuleFor(x => x.Settings.BrandColor).Must(Validation.IsHexColor);
        RuleFor(x => x.Settings.SlotIntervalMinutes).Must(v => v is 5 or 10 or 15 or 20 or 30 or 60).WithMessage("Choose 5, 10, 15, 20, 30 or 60.");
        RuleFor(x => x.Settings.MinNoticeMinutes).InclusiveBetween(0, 10_080);
        RuleFor(x => x.Settings.MaxAdvanceDays).InclusiveBetween(1, 365);
        RuleFor(x => x.Settings.CancellationNoticeHours).InclusiveBetween(0, 168);
    }
}

internal sealed class UpdateSettingsHandler(IAppDbContext db, ITenantContext tenant) : IRequestHandler<UpdateSettingsCommand, Result<SettingsDto>>
{
    public async Task<Result<SettingsDto>> Handle(UpdateSettingsCommand request, CancellationToken ct)
    {
        var s = request.Settings;
        var t = await db.Tenants.FirstAsync(x => x.Id == tenant.TenantId, ct);
        if (s.Slug != t.Slug && await db.Tenants.AnyAsync(x => x.Slug == s.Slug, ct))
            return Error.Conflict("settings.slug_taken", "That booking page address is already taken.");

        t.Name = s.Name.Trim();
        t.Slug = s.Slug;
        t.Description = Clean(s.Description);
        t.Phone = Clean(s.Phone);
        t.Address = Clean(s.Address);
        t.TimeZoneId = s.TimeZoneId;
        t.Currency = s.Currency;
        t.BrandColor = s.BrandColor;
        t.Policy.SlotIntervalMinutes = s.SlotIntervalMinutes;
        t.Policy.MinNoticeMinutes = s.MinNoticeMinutes;
        t.Policy.MaxAdvanceDays = s.MaxAdvanceDays;
        t.Policy.CancellationNoticeHours = s.CancellationNoticeHours;
        await db.SaveChangesAsync(ct);
        return s;
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

public sealed record NotificationDto(
    Guid Id, NotificationType Type, string Recipient, string Subject, string Body, OutboxStatus Status,
    int Attempts, DateTime AvailableAt, DateTime? ProcessedAt, string? LastError, DateTime CreatedAt);

public sealed record ListNotificationsQuery(int Limit = 50) : IRequest<IReadOnlyList<NotificationDto>>;

internal sealed class ListNotificationsHandler(IAppDbContext db) : IRequestHandler<ListNotificationsQuery, IReadOnlyList<NotificationDto>>
{
    public async Task<IReadOnlyList<NotificationDto>> Handle(ListNotificationsQuery request, CancellationToken ct) =>
        await db.OutboxMessages.AsNoTracking()
            .OrderByDescending(m => m.CreatedAt)
            .Take(Math.Clamp(request.Limit, 1, 200))
            .Select(m => new NotificationDto(m.Id, m.Type, m.Recipient, m.Subject, m.Body, m.Status, m.Attempts,
                m.AvailableAt, m.ProcessedAt, m.LastError, m.CreatedAt))
            .ToListAsync(ct);
}
