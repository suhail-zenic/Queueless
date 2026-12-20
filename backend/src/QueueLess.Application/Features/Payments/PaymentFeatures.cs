using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Common;
using QueueLess.Application.Features.Public;
using QueueLess.Domain.Bookings;

namespace QueueLess.Application.Features.Payments;

/// <summary>Called by the payment provider's webhook once checkout has completed.</summary>
public sealed record ConfirmPaymentCommand(string SessionId) : IRequest<Result>;

internal sealed class ConfirmPaymentHandler(
    IAppDbContext db, IBookingLinkSigner signer, IAppUrls urls, TimeProvider clock, ILogger<ConfirmPaymentHandler> logger)
    : IRequestHandler<ConfirmPaymentCommand, Result>
{
    public async Task<Result> Handle(ConfirmPaymentCommand request, CancellationToken ct)
    {
        var booking = await db.Bookings.IgnoreQueryFilters()
            .Include(b => b.Service).Include(b => b.StaffMember)
            .FirstOrDefaultAsync(b => b.PaymentSessionId == request.SessionId, ct);
        if (booking is null) return Error.NotFound("Booking");
        if (booking.PaymentStatus == PaymentStatus.Paid) return Result.Success(); // duplicate webhook delivery

        if (booking.Status != BookingStatus.PendingPayment)
        {
            // Money arrived after the hold expired: flag it for a refund rather than double-booking the slot.
            logger.LogWarning("Payment received for {Reference} in status {Status}; refund needed", booking.Reference, booking.Status);
            return Error.Conflict("booking.not_pending", "The booking hold expired before payment completed.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var tenant = await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == booking.TenantId, ct);
        booking.MarkPaid();
        db.OutboxMessages.AddRange(BookingEmails.Confirmed(booking, tenant, booking.Service!.Name, booking.StaffMember!.Name,
            urls.ManageBooking(booking.Reference, signer.Sign(booking.Id)), now));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The built-in test checkout's "Pay" button. Only available when no real provider is configured.</summary>
public sealed record SimulatePaymentCommand(string Reference, string Token) : IRequest<Result>;

internal sealed class SimulatePaymentHandler(IAppDbContext db, IBookingLinkSigner signer, IPaymentGateway payments, ISender sender)
    : IRequestHandler<SimulatePaymentCommand, Result>
{
    public async Task<Result> Handle(SimulatePaymentCommand request, CancellationToken ct)
    {
        if (!payments.IsSimulated) return Error.Forbidden("Simulated payments are disabled.");

        var found = await ManagedBookings.FindAsync(db, signer, request.Reference, request.Token, ct);
        if (found?.Booking.PaymentSessionId is not { } sessionId) return Error.NotFound("Booking");

        return await sender.Send(new ConfirmPaymentCommand(sessionId), ct);
    }
}
