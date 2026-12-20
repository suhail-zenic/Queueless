using System.Globalization;
using QueueLess.Domain.Bookings;
using QueueLess.Domain.Notifications;
using QueueLess.Domain.Tenants;

namespace QueueLess.Application.Common;

/// <summary>Builds the customer emails for booking events, queued in the outbox.</summary>
public static class BookingEmails
{
    public static IEnumerable<OutboxMessage> Confirmed(Booking b, Tenant tenant, string serviceName, string staffName, string manageUrl, DateTime now)
    {
        var when = FormatLocal(b.StartsAt, tenant);
        yield return OutboxMessage.Create(tenant.Id, b.Id, NotificationType.BookingConfirmed, b.CustomerEmail,
            $"Confirmed: {serviceName} at {tenant.Name}, {when}",
            $"""
            Hi {b.CustomerName},

            You're booked in. See you soon!

              {serviceName} with {staffName}
              {when} ({tenant.TimeZoneId})
              {tenant.Name}{(tenant.Address is null ? "" : ", " + tenant.Address)}
              Reference: {b.Reference}

            Need to change plans? Manage or cancel your booking here:
            {manageUrl}
            """, now);

        // Remind 24 hours before, unless the appointment is already close.
        var remindAt = b.StartsAt.AddHours(-24);
        if (remindAt > now.AddHours(1))
        {
            yield return OutboxMessage.Create(tenant.Id, b.Id, NotificationType.BookingReminder, b.CustomerEmail,
                $"Reminder: {serviceName} tomorrow at {FormatLocal(b.StartsAt, tenant, "HH:mm")}",
                $"""
                Hi {b.CustomerName},

                A quick reminder of your appointment tomorrow:

                  {serviceName} with {staffName}
                  {when}
                  {tenant.Name}

                Can't make it? Please cancel so someone else can take the slot:
                {manageUrl}
                """, now, availableAt: remindAt);
        }
    }

    public static OutboxMessage Cancelled(Booking b, Tenant tenant, string serviceName, DateTime now) =>
        OutboxMessage.Create(tenant.Id, b.Id, NotificationType.BookingCancelled, b.CustomerEmail,
            $"Cancelled: {serviceName} at {tenant.Name}",
            $"""
            Hi {b.CustomerName},

            Your booking {b.Reference} for {serviceName} on {FormatLocal(b.StartsAt, tenant)} has been cancelled.
            {(b.CancellationReason is null ? "" : $"Reason: {b.CancellationReason}\n")}
            We hope to see you another time.
            {tenant.Name}
            """, now);

    public static string FormatLocal(DateTime utc, Tenant tenant, string format = "dddd d MMMM yyyy, HH:mm") =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, tenant.TimeZone).ToString(format, CultureInfo.InvariantCulture);
}
