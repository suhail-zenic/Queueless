using QueueLess.Domain.Bookings;
using QueueLess.Domain.Catalog;

namespace QueueLess.Application.Common;

public sealed record SessionUser(
    Guid Id, string FullName, string Email, string Role, Guid? StaffMemberId,
    Guid TenantId, string BusinessName, string BusinessSlug);

public sealed record AuthResult(
    string AccessToken, DateTime AccessTokenExpiresAt,
    string RefreshToken, DateTime RefreshTokenExpiresAt,
    SessionUser User);

public sealed record ServiceDto(
    Guid Id, string Name, string? Description, int DurationMinutes, int BufferMinutes, decimal Price,
    string Color, bool IsActive, bool RequiresPrepayment, IReadOnlyList<Guid> StaffIds);

public sealed record HoursDto(int Day, string Start, string End);

public sealed record StaffDto(
    Guid Id, string Name, string? Title, string? Email, string Color, bool IsActive, bool HasLogin,
    IReadOnlyList<Guid> ServiceIds, IReadOnlyList<HoursDto> Hours);

public sealed record BookingDto(
    Guid Id, string Reference, BookingStatus Status, PaymentStatus PaymentStatus,
    DateTime StartsAt, DateTime EndsAt,
    Guid ServiceId, string ServiceName, string ServiceColor,
    Guid StaffMemberId, string StaffName,
    string CustomerName, string CustomerEmail, string? CustomerPhone, string? Notes,
    decimal Price, string Currency, DateTime CreatedAt, string? CancellationReason);

internal static class Mapping
{
    public static ServiceDto ToDto(this Service s) => new(
        s.Id, s.Name, s.Description, s.DurationMinutes, s.BufferMinutes, s.Price, s.Color, s.IsActive,
        s.RequiresPrepayment, s.Staff.Select(x => x.Id).ToList());

    public static StaffDto ToDto(this StaffMember s) => new(
        s.Id, s.Name, s.Title, s.Email, s.Color, s.IsActive, s.UserId is not null,
        s.Services.Select(x => x.Id).ToList(),
        s.WorkingHours.OrderBy(h => h.Day).ThenBy(h => h.Start)
            .Select(h => new HoursDto((int)h.Day, h.Start.ToString("HH:mm"), h.End.ToString("HH:mm"))).ToList());

    /// <summary>EF-translatable projection; requires no Include.</summary>
    public static IQueryable<BookingDto> ToDtos(this IQueryable<Booking> query) => query.Select(b => new BookingDto(
        b.Id, b.Reference, b.Status, b.PaymentStatus, b.StartsAt, b.EndsAt,
        b.ServiceId, b.Service!.Name, b.Service.Color,
        b.StaffMemberId, b.StaffMember!.Name,
        b.CustomerName, b.CustomerEmail, b.CustomerPhone, b.Notes,
        b.Price, b.Currency, b.CreatedAt, b.CancellationReason));
}
