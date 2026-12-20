using Microsoft.EntityFrameworkCore;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Common;
using QueueLess.Domain.Bookings;
using QueueLess.Domain.Users;

namespace QueueLess.Application.Features.Bookings;

public sealed record ListBookingsQuery(
    DateTime? From = null, DateTime? To = null, BookingStatus? Status = null, Guid? StaffId = null,
    string? Search = null, int Page = 1, int PageSize = 25, bool Ascending = false) : IRequest<PagedResult<BookingDto>>;

internal sealed class ListBookingsHandler(IAppDbContext db, ICurrentUser user) : IRequestHandler<ListBookingsQuery, PagedResult<BookingDto>>
{
    public async Task<PagedResult<BookingDto>> Handle(ListBookingsQuery q, CancellationToken ct)
    {
        var query = db.Bookings.AsNoTracking().VisibleTo(user);

        if (q.From is { } from) query = query.Where(b => b.StartsAt >= from);
        if (q.To is { } to) query = query.Where(b => b.StartsAt < to);
        if (q.Status is { } status) query = query.Where(b => b.Status == status);
        if (q.StaffId is { } staffId) query = query.Where(b => b.StaffMemberId == staffId);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            query = query.Where(b => b.CustomerName.ToLower().Contains(term) || b.CustomerEmail.Contains(term)
                                     || b.Reference.ToLower().Contains(term));
        }

        var pageSize = Math.Clamp(q.PageSize, 1, 500);
        var page = Math.Max(1, q.Page);
        var total = await query.CountAsync(ct);
        var items = await (q.Ascending ? query.OrderBy(b => b.StartsAt) : query.OrderByDescending(b => b.StartsAt))
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToDtos().ToListAsync(ct);

        return new PagedResult<BookingDto>(items, total, page, pageSize);
    }
}

public enum BookingAction { Complete, NoShow, Cancel }

public sealed record UpdateBookingStatusCommand(Guid Id, BookingAction Action, string? Reason) : IRequest<Result<BookingDto>>;

internal sealed class UpdateBookingStatusHandler(IAppDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<UpdateBookingStatusCommand, Result<BookingDto>>
{
    public async Task<Result<BookingDto>> Handle(UpdateBookingStatusCommand r, CancellationToken ct)
    {
        var booking = await db.Bookings.VisibleTo(user).Include(b => b.Service).FirstOrDefaultAsync(b => b.Id == r.Id, ct);
        if (booking is null) return Error.NotFound("Booking");

        var now = clock.GetUtcNow().UtcDateTime;
        switch (r.Action)
        {
            case BookingAction.Complete: booking.Complete(now); break;
            case BookingAction.NoShow: booking.MarkNoShow(now); break;
            case BookingAction.Cancel:
                booking.Cancel(now, r.Reason ?? "Cancelled by the business");
                var tenant = await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == booking.TenantId, ct);
                db.OutboxMessages.Add(BookingEmails.Cancelled(booking, tenant, booking.Service!.Name, now));
                break;
        }

        await db.SaveChangesAsync(ct);
        return await db.Bookings.Where(b => b.Id == booking.Id).ToDtos().FirstAsync(ct);
    }
}

internal static class BookingQueryExtensions
{
    /// <summary>Staff logins only see their own appointments; owners see everything in their business.</summary>
    public static IQueryable<Booking> VisibleTo(this IQueryable<Booking> query, ICurrentUser user) =>
        user.Role == UserRole.Staff ? query.Where(b => b.StaffMemberId == user.StaffMemberId) : query;
}
