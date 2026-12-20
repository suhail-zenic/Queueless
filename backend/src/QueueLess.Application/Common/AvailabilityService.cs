using Microsoft.EntityFrameworkCore;
using QueueLess.Application.Abstractions;
using QueueLess.Domain.Bookings;
using QueueLess.Domain.Catalog;
using QueueLess.Domain.Scheduling;
using QueueLess.Domain.Tenants;

namespace QueueLess.Application.Common;

/// <summary>Loads hours and existing bookings, then hands off to the pure <see cref="AvailabilityCalculator"/>.</summary>
public sealed class AvailabilityService(IAppDbContext db, TimeProvider clock)
{
    /// <param name="service">Must have its <see cref="Service.Staff"/> loaded.</param>
    public async Task<IReadOnlyList<Slot>> GetSlotsAsync(Tenant tenant, Service service, Guid? staffId, DateOnly date, CancellationToken ct)
    {
        var staffIds = service.Staff
            .Where(s => s.IsActive && (staffId is null || s.Id == staffId))
            .Select(s => s.Id)
            .ToList();
        if (staffIds.Count == 0) return [];

        var zone = tenant.TimeZone;
        // Widen the window by a day on each side so time-zone offsets can never cut a booking off.
        var from = TimeZoneInfo.ConvertTimeToUtc(date.AddDays(-1).ToDateTime(TimeOnly.MinValue), zone);
        var to = TimeZoneInfo.ConvertTimeToUtc(date.AddDays(2).ToDateTime(TimeOnly.MinValue), zone);

        var hours = await db.WorkingHours.AsNoTracking()
            .Where(h => staffIds.Contains(h.StaffMemberId))
            .ToListAsync(ct);

        var busy = await db.Bookings.AsNoTracking()
            .Where(b => staffIds.Contains(b.StaffMemberId)
                        && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.PendingPayment)
                        && b.StartsAt < to && b.BlockedUntil > from)
            .Select(b => new { b.StaffMemberId, b.StartsAt, b.BlockedUntil })
            .ToListAsync(ct);

        var schedules = staffIds.Select(id => new StaffSchedule(
            id,
            hours.Where(h => h.StaffMemberId == id).Select(h => new WorkingInterval(h.Day, h.Start, h.End)).ToList(),
            busy.Where(b => b.StaffMemberId == id).Select(b => new TimeRange(b.StartsAt, b.BlockedUntil)).ToList())).ToList();

        return AvailabilityCalculator.GetSlots(new AvailabilityQuery(
            date, zone, service.DurationMinutes, service.BufferMinutes,
            tenant.Policy.SlotIntervalMinutes, tenant.Policy.MinNoticeMinutes, tenant.Policy.MaxAdvanceDays,
            clock.GetUtcNow().UtcDateTime, schedules));
    }
}
