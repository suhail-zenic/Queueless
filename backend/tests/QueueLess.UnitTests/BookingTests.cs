using QueueLess.Domain.Bookings;
using QueueLess.Domain.Catalog;
using QueueLess.Domain.Common;

namespace QueueLess.UnitTests;

public class BookingTests
{
    private static readonly DateTime Now = new(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Tomorrow = Now.AddDays(1);

    private static readonly Service Haircut = new() { Name = "Haircut", DurationMinutes = 45, BufferMinutes = 15, Price = 65m };

    private static Booking Book(bool requirePayment = false, DateTime? startsAt = null) =>
        Booking.Create(Haircut, Guid.NewGuid(), startsAt ?? Tomorrow, "USD", "  Ana Lopez ", " Ana@Example.COM ", " ", null, requirePayment, Now);

    [Fact]
    public void New_booking_snapshots_price_and_blocks_duration_plus_buffer()
    {
        var booking = Book();

        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal(PaymentStatus.NotRequired, booking.PaymentStatus);
        Assert.Equal(Tomorrow.AddMinutes(45), booking.EndsAt);
        Assert.Equal(Tomorrow.AddMinutes(60), booking.BlockedUntil);
        Assert.Equal(65m, booking.Price);
        Assert.Equal("Ana Lopez", booking.CustomerName);
        Assert.Equal("ana@example.com", booking.CustomerEmail);
        Assert.Null(booking.CustomerPhone);
        Assert.Matches("^QL-[A-HJ-NP-Z2-9]{6}$", booking.Reference);
    }

    [Fact]
    public void Cannot_book_in_the_past_or_with_local_times()
    {
        var ex = Assert.Throws<DomainException>(() => Book(startsAt: Now.AddMinutes(-1)));
        Assert.Equal("booking.in_past", ex.Code);

        Assert.Throws<ArgumentException>(() => Book(startsAt: DateTime.SpecifyKind(Tomorrow, DateTimeKind.Local)));
    }

    [Fact]
    public void Prepaid_booking_waits_for_payment_then_confirms_idempotently()
    {
        var booking = Book(requirePayment: true);
        Assert.Equal(BookingStatus.PendingPayment, booking.Status);
        Assert.True(booking.BlocksCalendar);

        booking.AttachPaymentSession("cs_test_1", Now.AddMinutes(30));
        booking.MarkPaid();
        booking.MarkPaid(); // a duplicate webhook delivery is harmless

        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal(PaymentStatus.Paid, booking.PaymentStatus);
    }

    [Fact]
    public void Unpaid_booking_expires_after_its_checkout_window()
    {
        var booking = Book(requirePayment: true);
        booking.AttachPaymentSession("cs_test_1", Now.AddMinutes(30));

        Assert.False(booking.TryExpire(Now.AddMinutes(29)));
        Assert.True(booking.TryExpire(Now.AddMinutes(30)));
        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.False(booking.BlocksCalendar);

        var ex = Assert.Throws<DomainException>(booking.MarkPaid);
        Assert.Equal("booking.not_pending", ex.Code);
    }

    [Fact]
    public void Confirmed_booking_never_expires()
    {
        var booking = Book();

        Assert.False(booking.TryExpire(Now.AddDays(5)));
    }

    [Fact]
    public void Cancellation_respects_the_notice_policy()
    {
        var booking = Book(); // starts in 24 hours

        var ex = Assert.Throws<DomainException>(() => booking.Cancel(Now.AddHours(13), "sick", requiredNoticeHours: 12));
        Assert.Equal("booking.too_late", ex.Code);

        booking.Cancel(Now.AddHours(11), "  running late  ", requiredNoticeHours: 12);
        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Equal("running late", booking.CancellationReason);
        Assert.Equal(Now.AddHours(11), booking.CancelledAt);
    }

    [Fact]
    public void Staff_can_cancel_without_a_notice_policy()
    {
        var booking = Book();

        booking.Cancel(Tomorrow.AddMinutes(-5), null);

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
    }

    [Fact]
    public void Final_states_cannot_be_changed()
    {
        var booking = Book();
        booking.Complete(Tomorrow.AddMinutes(50));

        Assert.Equal("booking.not_cancellable", Assert.Throws<DomainException>(() => booking.Cancel(Now, null)).Code);
        Assert.Equal("booking.not_confirmed", Assert.Throws<DomainException>(() => booking.MarkNoShow(Tomorrow.AddHours(1))).Code);
    }

    [Fact]
    public void Cannot_complete_or_no_show_before_the_appointment_starts()
    {
        var booking = Book();

        Assert.Equal("booking.not_started", Assert.Throws<DomainException>(() => booking.Complete(Now)).Code);
        Assert.Equal("booking.not_started", Assert.Throws<DomainException>(() => booking.MarkNoShow(Now)).Code);

        booking.MarkNoShow(Tomorrow.AddMinutes(10));
        Assert.Equal(BookingStatus.NoShow, booking.Status);
    }

    [Fact]
    public void Only_pending_bookings_can_start_a_checkout()
    {
        var booking = Book();

        Assert.Throws<DomainException>(() => booking.AttachPaymentSession("cs_1", Now.AddMinutes(30)));
    }

    [Fact]
    public void Imported_bookings_may_be_historical()
    {
        var prepaid = new Service { Name = "Colour", DurationMinutes = 120, Price = 140m, RequiresPrepayment = true };
        var past = Now.AddDays(-7);

        var booking = Booking.Import(prepaid, Guid.NewGuid(), past, "USD", "Ana", "ana@example.com", null, BookingStatus.Completed, past.AddDays(-3));

        Assert.Equal(BookingStatus.Completed, booking.Status);
        Assert.Equal(PaymentStatus.Paid, booking.PaymentStatus);
        Assert.Equal(past.AddDays(-3), booking.CreatedAt);
    }
}
