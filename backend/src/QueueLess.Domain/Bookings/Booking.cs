using System.Security.Cryptography;
using QueueLess.Domain.Catalog;
using QueueLess.Domain.Common;

namespace QueueLess.Domain.Bookings;

public enum BookingStatus { PendingPayment, Confirmed, Completed, Cancelled, NoShow, Expired }

public enum PaymentStatus { NotRequired, Pending, Paid }

/// <summary>
/// An appointment. Its status changes only through the methods below, so the rules live in one place:
/// <code>
/// PendingPayment ──paid──▶ Confirmed ──▶ Completed | NoShow
///       │                      │
///       └──timeout──▶ Expired   └──▶ Cancelled
/// </code>
/// </summary>
public sealed class Booking : Entity, ITenantOwned
{
    private const string ReferenceAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O or 1/I

    public Guid TenantId { get; set; }
    public string Reference { get; private set; } = "";
    public Guid ServiceId { get; private set; }
    public Guid StaffMemberId { get; private set; }

    public DateTime StartsAt { get; private set; }
    public DateTime EndsAt { get; private set; }

    /// <summary>The end plus clean-up buffer. The no-overlap database constraint uses this.</summary>
    public DateTime BlockedUntil { get; private set; }

    public string CustomerName { get; private set; } = "";
    public string CustomerEmail { get; private set; } = "";
    public string? CustomerPhone { get; private set; }
    public string? Notes { get; private set; }

    public decimal Price { get; private set; }
    public string Currency { get; private set; } = "USD";
    public PaymentStatus PaymentStatus { get; private set; }
    public string? PaymentSessionId { get; private set; }
    public DateTime? PaymentExpiresAt { get; private set; }

    public BookingStatus Status { get; private set; }

    public DateTime CreatedAt { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public string? CancellationReason { get; private set; }

    public Service? Service { get; private set; }
    public StaffMember? StaffMember { get; private set; }

    public bool BlocksCalendar => Status is BookingStatus.PendingPayment or BookingStatus.Confirmed;

    private Booking() { }

    public static Booking Create(
        Service service, Guid staffMemberId, DateTime startsAtUtc, string currency,
        string customerName, string customerEmail, string? customerPhone, string? notes,
        bool requirePayment, DateTime now)
    {
        if (startsAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Booking times must be UTC.", nameof(startsAtUtc));
        if (startsAtUtc <= now)
            throw new DomainException("booking.in_past", "Bookings must be in the future.");

        return new Booking
        {
            ServiceId = service.Id,
            StaffMemberId = staffMemberId,
            StartsAt = startsAtUtc,
            EndsAt = startsAtUtc.AddMinutes(service.DurationMinutes),
            BlockedUntil = startsAtUtc.AddMinutes(service.DurationMinutes + service.BufferMinutes),
            CustomerName = customerName.Trim(),
            CustomerEmail = customerEmail.Trim().ToLowerInvariant(),
            CustomerPhone = string.IsNullOrWhiteSpace(customerPhone) ? null : customerPhone.Trim(),
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            Price = service.Price,
            Currency = currency,
            Reference = NewReference(),
            CreatedAt = now,
            Status = requirePayment ? BookingStatus.PendingPayment : BookingStatus.Confirmed,
            PaymentStatus = requirePayment ? PaymentStatus.Pending : PaymentStatus.NotRequired,
        };
    }

    /// <summary>
    /// Brings in an existing appointment, for example one migrated from another system (or demo data).
    /// Unlike <see cref="Create"/>, past dates and final statuses are allowed.
    /// </summary>
    public static Booking Import(
        Service service, Guid staffMemberId, DateTime startsAtUtc, string currency,
        string customerName, string customerEmail, string? customerPhone, BookingStatus status, DateTime createdAt)
    {
        var booking = Create(service, staffMemberId, startsAtUtc, currency, customerName, customerEmail,
            customerPhone, null, requirePayment: false, now: startsAtUtc.AddTicks(-1));
        booking.Status = status;
        booking.CreatedAt = createdAt;
        if (status == BookingStatus.Cancelled) booking.CancelledAt = createdAt;
        if (service.RequiresPrepayment && status != BookingStatus.Cancelled) booking.PaymentStatus = PaymentStatus.Paid;
        return booking;
    }

    public void AttachPaymentSession(string sessionId, DateTime expiresAt)
    {
        Ensure(Status == BookingStatus.PendingPayment, "booking.not_pending", "Only bookings awaiting payment can start a checkout.");
        PaymentSessionId = sessionId;
        PaymentExpiresAt = expiresAt;
    }

    public void MarkPaid()
    {
        if (PaymentStatus == PaymentStatus.Paid) return; // payment webhooks can be delivered more than once
        Ensure(Status == BookingStatus.PendingPayment, "booking.not_pending", "This booking is no longer awaiting payment.");
        PaymentStatus = PaymentStatus.Paid;
        Status = BookingStatus.Confirmed;
    }

    public void Cancel(DateTime now, string? reason, int? requiredNoticeHours = null)
    {
        Ensure(BlocksCalendar, "booking.not_cancellable", $"A {Status} booking cannot be cancelled.");
        if (requiredNoticeHours is { } hours && StartsAt - now < TimeSpan.FromHours(hours))
            throw new DomainException("booking.too_late", $"Online cancellation closes {hours} hours before the appointment. Please contact the business.");

        Status = BookingStatus.Cancelled;
        CancelledAt = now;
        CancellationReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }

    public void Complete(DateTime now)
    {
        Ensure(Status == BookingStatus.Confirmed, "booking.not_confirmed", "Only confirmed bookings can be completed.");
        Ensure(now >= StartsAt, "booking.not_started", "A booking can't be completed before it starts.");
        Status = BookingStatus.Completed;
    }

    public void MarkNoShow(DateTime now)
    {
        Ensure(Status == BookingStatus.Confirmed, "booking.not_confirmed", "Only confirmed bookings can be marked as a no-show.");
        Ensure(now >= StartsAt, "booking.not_started", "A booking can't be a no-show before it starts.");
        Status = BookingStatus.NoShow;
    }

    /// <summary>Frees the slot if the customer never finished paying.</summary>
    public bool TryExpire(DateTime now)
    {
        if (Status != BookingStatus.PendingPayment || PaymentExpiresAt is null || PaymentExpiresAt > now) return false;
        Status = BookingStatus.Expired;
        return true;
    }

    private static string NewReference() =>
        "QL-" + string.Create(6, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = ReferenceAlphabet[RandomNumberGenerator.GetInt32(ReferenceAlphabet.Length)];
        });

    private static void Ensure(bool condition, string code, string message)
    {
        if (!condition) throw new DomainException(code, message);
    }
}
