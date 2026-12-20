using FluentValidation;
using Microsoft.EntityFrameworkCore;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Common;
using QueueLess.Domain.Bookings;
using QueueLess.Domain.Tenants;

namespace QueueLess.Application.Features.Public;

// ================================================================ Business profile for the booking page

public sealed record PublicServiceDto(Guid Id, string Name, string? Description, int DurationMinutes, decimal Price, bool RequiresPrepayment, IReadOnlyList<Guid> StaffIds);
public sealed record PublicStaffDto(Guid Id, string Name, string? Title, string Color);
public sealed record PublicBusinessDto(
    string Name, string Slug, string? Description, string? Phone, string? Address, string TimeZoneId,
    string Currency, string BrandColor, int MaxAdvanceDays, int CancellationNoticeHours,
    IReadOnlyList<PublicServiceDto> Services, IReadOnlyList<PublicStaffDto> Staff);

public sealed record GetPublicBusinessQuery(string Slug) : IRequest<Result<PublicBusinessDto>>;

internal sealed class GetPublicBusinessHandler(IAppDbContext db, ITenantContext tenantContext)
    : IRequestHandler<GetPublicBusinessQuery, Result<PublicBusinessDto>>
{
    public async Task<Result<PublicBusinessDto>> Handle(GetPublicBusinessQuery request, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Slug == request.Slug, ct);
        if (tenant is null) return Error.NotFound("Business");
        tenantContext.Use(tenant.Id);

        var services = await db.Services.AsNoTracking().Include(s => s.Staff)
            .Where(s => s.IsActive).OrderBy(s => s.Price).ToListAsync(ct);
        var staff = await db.StaffMembers.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).ToListAsync(ct);

        return new PublicBusinessDto(
            tenant.Name, tenant.Slug, tenant.Description, tenant.Phone, tenant.Address, tenant.TimeZoneId,
            tenant.Currency, tenant.BrandColor, tenant.Policy.MaxAdvanceDays, tenant.Policy.CancellationNoticeHours,
            services.Select(s => new PublicServiceDto(s.Id, s.Name, s.Description, s.DurationMinutes, s.Price, s.RequiresPrepayment,
                s.Staff.Where(x => x.IsActive).Select(x => x.Id).ToList())).ToList(),
            staff.Select(s => new PublicStaffDto(s.Id, s.Name, s.Title, s.Color)).ToList());
    }
}

// ================================================================ Availability

public sealed record SlotDto(DateTime StartsAt, string LocalTime, int AvailableStaff);
public sealed record AvailabilityDto(DateOnly Date, string TimeZoneId, IReadOnlyList<SlotDto> Slots);

public sealed record GetAvailabilityQuery(string Slug, Guid ServiceId, Guid? StaffId, DateOnly Date) : IRequest<Result<AvailabilityDto>>;

internal sealed class GetAvailabilityHandler(IAppDbContext db, ITenantContext tenantContext, AvailabilityService availability)
    : IRequestHandler<GetAvailabilityQuery, Result<AvailabilityDto>>
{
    public async Task<Result<AvailabilityDto>> Handle(GetAvailabilityQuery request, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Slug == request.Slug, ct);
        if (tenant is null) return Error.NotFound("Business");
        tenantContext.Use(tenant.Id);

        var service = await db.Services.AsNoTracking().Include(s => s.Staff)
            .FirstOrDefaultAsync(s => s.Id == request.ServiceId && s.IsActive, ct);
        if (service is null) return Error.NotFound("Service");

        var slots = await availability.GetSlotsAsync(tenant, service, request.StaffId, request.Date, ct);
        return new AvailabilityDto(request.Date, tenant.TimeZoneId,
            slots.Select(s => new SlotDto(s.StartUtc, s.LocalStart.ToString("HH:mm"), s.StaffIds.Count)).ToList());
    }
}

// ================================================================ Create a booking

public sealed record CreateBookingCommand(
    string Slug, Guid ServiceId, Guid? StaffId, DateTimeOffset StartsAt,
    string CustomerName, string CustomerEmail, string? CustomerPhone, string? Notes) : IRequest<Result<BookingCreatedDto>>;

public sealed record BookingCreatedDto(string Reference, string ManageToken, BookingStatus Status, DateTime StartsAt, string? CheckoutUrl);

public sealed class CreateBookingValidator : AbstractValidator<CreateBookingCommand>
{
    public CreateBookingValidator()
    {
        RuleFor(x => x.CustomerName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.CustomerEmail).NotEmpty().EmailAddress().MaximumLength(200);
        RuleFor(x => x.CustomerPhone).MaximumLength(30);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

internal sealed class CreateBookingHandler(
    IAppDbContext db, ITenantContext tenantContext, AvailabilityService availability, IPaymentGateway payments,
    IBookingLinkSigner signer, IAppUrls urls, TimeProvider clock)
    : IRequestHandler<CreateBookingCommand, Result<BookingCreatedDto>>
{
    private static readonly TimeSpan PaymentWindow = TimeSpan.FromMinutes(30);

    public async Task<Result<BookingCreatedDto>> Handle(CreateBookingCommand r, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Slug == r.Slug, ct);
        if (tenant is null) return Error.NotFound("Business");
        tenantContext.Use(tenant.Id);

        var service = await db.Services.AsNoTracking().Include(s => s.Staff)
            .FirstOrDefaultAsync(s => s.Id == r.ServiceId && s.IsActive, ct);
        if (service is null) return Error.NotFound("Service");

        // Recompute availability on the server: never trust the client's idea of a free slot.
        var start = r.StartsAt.UtcDateTime;
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(start, tenant.TimeZone));
        var slots = await availability.GetSlotsAsync(tenant, service, r.StaffId, localDate, ct);
        var slot = slots.FirstOrDefault(s => s.StartUtc == start);
        if (slot is null) return Error.Conflict("slot.unavailable", "Sorry, that time is no longer available. Please pick another.");

        var staffId = r.StaffId ?? await LeastBusyAsync(slot.StaffIds, start, ct);
        var requirePayment = service.RequiresPrepayment && service.Price > 0;

        var booking = Booking.Create(service, staffId, start, tenant.Currency,
            r.CustomerName, r.CustomerEmail, r.CustomerPhone, r.Notes, requirePayment, now);
        db.Bookings.Add(booking);

        var token = signer.Sign(booking.Id);
        var staffName = service.Staff.First(s => s.Id == staffId).Name;
        if (!requirePayment)
            db.OutboxMessages.AddRange(BookingEmails.Confirmed(booking, tenant, service.Name, staffName, urls.ManageBooking(booking.Reference, token), now));

        // The database exclusion constraint is the final guard: if a parallel request won the
        // slot, this throws a ConflictException and the API answers 409.
        await db.SaveChangesAsync(ct);

        string? checkoutUrl = null;
        if (requirePayment)
        {
            try
            {
                var session = await payments.CreateCheckoutAsync(new CheckoutRequest(
                    booking, tenant.Name, service.Name, booking.CustomerEmail,
                    urls.PaymentReturn(booking.Reference, token, cancelled: false),
                    urls.PaymentReturn(booking.Reference, token, cancelled: true),
                    now + PaymentWindow), ct);
                booking.AttachPaymentSession(session.SessionId, now + PaymentWindow);
                checkoutUrl = session.Url;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                booking.Cancel(now, "Payment could not be started.");
                await db.SaveChangesAsync(CancellationToken.None);
                throw;
            }
            await db.SaveChangesAsync(ct);
        }

        return new BookingCreatedDto(booking.Reference, token, booking.Status, booking.StartsAt, checkoutUrl);
    }

    /// <summary>"Any staff" bookings go to whoever has the fewest appointments that day.</summary>
    private async Task<Guid> LeastBusyAsync(IReadOnlyList<Guid> candidates, DateTime start, CancellationToken ct)
    {
        var dayStart = start.Date;
        var counts = await db.Bookings
            .Where(b => candidates.Contains(b.StaffMemberId) && b.StartsAt >= dayStart && b.StartsAt < dayStart.AddDays(1)
                        && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.PendingPayment))
            .GroupBy(b => b.StaffMemberId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return candidates.OrderBy(id => counts.GetValueOrDefault(id)).First();
    }
}

// ================================================================ Manage a booking (customer link)

public sealed record ManagedBookingDto(
    string Reference, BookingStatus Status, PaymentStatus PaymentStatus, DateTime StartsAt, DateTime EndsAt,
    string ServiceName, string StaffName, string BusinessName, string BusinessSlug, string? BusinessAddress,
    string TimeZoneId, decimal Price, string Currency, string CustomerName,
    bool CanCancel, int CancellationNoticeHours, bool PaymentSimulated);

public sealed record GetManagedBookingQuery(string Reference, string Token) : IRequest<Result<ManagedBookingDto>>;

internal sealed class GetManagedBookingHandler(IAppDbContext db, IBookingLinkSigner signer, IPaymentGateway payments, TimeProvider clock)
    : IRequestHandler<GetManagedBookingQuery, Result<ManagedBookingDto>>
{
    public async Task<Result<ManagedBookingDto>> Handle(GetManagedBookingQuery r, CancellationToken ct)
    {
        var found = await ManagedBookings.FindAsync(db, signer, r.Reference, r.Token, ct);
        if (found is null) return Error.NotFound("Booking");
        var (b, tenant) = found.Value;
        var now = clock.GetUtcNow().UtcDateTime;

        return new ManagedBookingDto(
            b.Reference, b.Status, b.PaymentStatus, b.StartsAt, b.EndsAt,
            b.Service!.Name, b.StaffMember!.Name, tenant.Name, tenant.Slug, tenant.Address, tenant.TimeZoneId,
            b.Price, b.Currency, b.CustomerName,
            CanCancel: b.BlocksCalendar && b.StartsAt - now >= TimeSpan.FromHours(tenant.Policy.CancellationNoticeHours),
            tenant.Policy.CancellationNoticeHours, payments.IsSimulated);
    }
}

public sealed record CancelManagedBookingCommand(string Reference, string Token, string? Reason) : IRequest<Result>;

internal sealed class CancelManagedBookingHandler(IAppDbContext db, IBookingLinkSigner signer, TimeProvider clock)
    : IRequestHandler<CancelManagedBookingCommand, Result>
{
    public async Task<Result> Handle(CancelManagedBookingCommand r, CancellationToken ct)
    {
        var found = await ManagedBookings.FindAsync(db, signer, r.Reference, r.Token, ct, track: true);
        if (found is null) return Error.NotFound("Booking");
        var (booking, tenant) = found.Value;
        var now = clock.GetUtcNow().UtcDateTime;

        booking.Cancel(now, r.Reason ?? "Cancelled by customer", tenant.Policy.CancellationNoticeHours);
        db.OutboxMessages.Add(BookingEmails.Cancelled(booking, tenant, booking.Service!.Name, now));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class ManagedBookings
{
    /// <summary>Looks a booking up by reference across tenants and checks the signed token. Wrong tokens look like "not found".</summary>
    public static async Task<(Booking Booking, Tenant Tenant)?> FindAsync(
        IAppDbContext db, IBookingLinkSigner signer, string reference, string token, CancellationToken ct, bool track = false)
    {
        var query = db.Bookings.IgnoreQueryFilters().Include(b => b.Service).Include(b => b.StaffMember).AsQueryable();
        if (!track) query = query.AsNoTracking();

        var booking = await query.FirstOrDefaultAsync(b => b.Reference == reference.ToUpper(), ct);
        if (booking is null || !signer.Verify(booking.Id, token)) return null;

        var tenant = await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == booking.TenantId, ct);
        return (booking, tenant);
    }
}
