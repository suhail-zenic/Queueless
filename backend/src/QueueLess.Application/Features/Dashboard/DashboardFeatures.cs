using Microsoft.EntityFrameworkCore;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Common;
using QueueLess.Application.Features.Bookings;
using QueueLess.Domain.Bookings;

namespace QueueLess.Application.Features.Dashboard;

public sealed record DailyPoint(DateOnly Date, int Booked, int Cancelled, decimal Revenue);
public sealed record ServiceStat(string Name, string Color, int Bookings, decimal Revenue);
public sealed record StaffUtilisation(Guid StaffId, string Name, string Color, int BookedMinutes, int AvailableMinutes, double Percent);

public sealed record DashboardDto(
    string Currency, string TimeZoneId,
    int TodayBookings, int UpcomingWeek, decimal RevenueThisMonth, decimal RevenueLastMonth,
    double CancellationRate, double NoShowRate,
    IReadOnlyList<DailyPoint> Daily, IReadOnlyList<ServiceStat> TopServices,
    IReadOnlyList<StaffUtilisation> Utilisation, IReadOnlyList<BookingDto> TodayAgenda);

public sealed record GetDashboardQuery : IRequest<DashboardDto>;

/// <summary>
/// Dashboard metrics. Days and months are in the business's local time. Rows are fetched for a
/// bounded window and aggregated in memory, which keeps the date logic simple and time-zone correct.
/// </summary>
internal sealed class GetDashboardHandler(IAppDbContext db, ICurrentUser user, ITenantContext tenantContext, TimeProvider clock)
    : IRequestHandler<GetDashboardQuery, DashboardDto>
{
    public async Task<DashboardDto> Handle(GetDashboardQuery request, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == tenantContext.TenantId, ct);
        var zone = tenant.TimeZone;
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
        DateTime Utc(DateOnly d) => TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(TimeOnly.MinValue), zone);
        DateOnly Local(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var windowStart = Utc(new[] { monthStart.AddMonths(-1), today.AddDays(-30) }.Min());
        var windowEnd = Utc(today.AddDays(8));

        var rows = await db.Bookings.AsNoTracking().VisibleTo(user)
            .Where(b => b.StartsAt >= windowStart && b.StartsAt < windowEnd)
            .Select(b => new
            {
                b.StaffMemberId, b.StartsAt, b.EndsAt, b.Status, b.Price,
                ServiceName = b.Service!.Name, ServiceColor = b.Service.Color,
            })
            .ToListAsync(ct);

        bool Live(BookingStatus s) => s is BookingStatus.Confirmed or BookingStatus.Completed or BookingStatus.PendingPayment;
        bool Earned(BookingStatus s) => s is BookingStatus.Confirmed or BookingStatus.Completed;

        var past30 = rows.Where(r => r.StartsAt >= Utc(today.AddDays(-30)) && r.StartsAt < nowUtc && r.Status != BookingStatus.Expired).ToList();
        double Rate(BookingStatus s) => past30.Count == 0 ? 0 : Math.Round(100.0 * past30.Count(r => r.Status == s) / past30.Count, 1);

        var daily = Enumerable.Range(-13, 21).Select(i => today.AddDays(i)).Select(d =>
        {
            var day = rows.Where(r => Local(r.StartsAt) == d).ToList();
            return new DailyPoint(d, day.Count(r => Live(r.Status)), day.Count(r => r.Status == BookingStatus.Cancelled),
                day.Where(r => Earned(r.Status)).Sum(r => r.Price));
        }).ToList();

        var topServices = rows.Where(r => r.StartsAt >= Utc(today.AddDays(-30)) && Earned(r.Status))
            .GroupBy(r => (r.ServiceName, r.ServiceColor))
            .Select(g => new ServiceStat(g.Key.ServiceName, g.Key.ServiceColor, g.Count(), g.Sum(r => r.Price)))
            .OrderByDescending(s => s.Bookings).Take(5).ToList();

        // Utilisation for the current week (Monday to Sunday): booked minutes over scheduled minutes.
        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var staff = await db.StaffMembers.AsNoTracking().Include(s => s.WorkingHours).Where(s => s.IsActive).ToListAsync(ct);
        if (user.StaffMemberId is { } own && user.Role == Domain.Users.UserRole.Staff) staff = staff.Where(s => s.Id == own).ToList();
        var utilisation = staff.Select(s =>
        {
            var available = s.WorkingHours.Sum(h => (int)(h.End - h.Start).TotalMinutes);
            var booked = rows.Where(r => r.StaffMemberId == s.Id && Live(r.Status) && Local(r.StartsAt) >= weekStart && Local(r.StartsAt) < weekStart.AddDays(7))
                .Sum(r => (int)(r.EndsAt - r.StartsAt).TotalMinutes);
            return new StaffUtilisation(s.Id, s.Name, s.Color, booked, available, available == 0 ? 0 : Math.Round(100.0 * booked / available, 1));
        }).OrderByDescending(u => u.Percent).ToList();

        var (todayStart, todayEnd) = (Utc(today), Utc(today.AddDays(1)));
        var agenda = await db.Bookings.AsNoTracking().VisibleTo(user)
            .Where(b => b.StartsAt >= todayStart && b.StartsAt < todayEnd && b.Status != BookingStatus.Expired)
            .OrderBy(b => b.StartsAt).ToDtos().ToListAsync(ct);

        return new DashboardDto(
            tenant.Currency, tenant.TimeZoneId,
            TodayBookings: agenda.Count(b => b.Status != BookingStatus.Cancelled),
            UpcomingWeek: rows.Count(r => r.StartsAt >= nowUtc && r.StartsAt < Utc(today.AddDays(8)) && Live(r.Status)),
            RevenueThisMonth: rows.Where(r => Local(r.StartsAt) >= monthStart && Earned(r.Status)).Sum(r => r.Price),
            RevenueLastMonth: rows.Where(r => Local(r.StartsAt) >= monthStart.AddMonths(-1) && Local(r.StartsAt) < monthStart && Earned(r.Status)).Sum(r => r.Price),
            CancellationRate: Rate(BookingStatus.Cancelled),
            NoShowRate: Rate(BookingStatus.NoShow),
            daily, topServices, utilisation, agenda);
    }
}
