using QueueLess.Domain.Common;

namespace QueueLess.Domain.Notifications;

public enum NotificationType { BookingConfirmed, BookingReminder, BookingCancelled, PaymentRequested }

public enum OutboxStatus { Pending, Sent, Skipped, Failed }

/// <summary>
/// An email waiting to be sent (transactional outbox). It is saved in the same transaction as the
/// booking change that caused it, then delivered by a background worker with retries, so a
/// confirmed booking never silently loses its email and an email is never sent for a rolled-back change.
/// </summary>
public sealed class OutboxMessage : Entity, ITenantOwned
{
    public const int MaxAttempts = 5;

    public Guid TenantId { get; set; }
    public Guid? BookingId { get; init; }
    public NotificationType Type { get; init; }
    public required string Recipient { get; init; }
    public required string Subject { get; init; }
    public required string Body { get; init; }

    /// <summary>Not sent before this time; reminders are scheduled for 24 hours ahead.</summary>
    public DateTime AvailableAt { get; private set; }

    public DateTime CreatedAt { get; init; }
    public OutboxStatus Status { get; private set; } = OutboxStatus.Pending;
    public int Attempts { get; private set; }
    public DateTime? ProcessedAt { get; private set; }
    public string? LastError { get; private set; }

    public static OutboxMessage Create(Guid tenantId, Guid? bookingId, NotificationType type, string recipient, string subject, string body, DateTime now, DateTime? availableAt = null) => new()
    {
        TenantId = tenantId,
        BookingId = bookingId,
        Type = type,
        Recipient = recipient,
        Subject = subject,
        Body = body,
        CreatedAt = now,
        AvailableAt = availableAt ?? now,
    };

    public void MarkSent(DateTime now)
    {
        Status = OutboxStatus.Sent;
        ProcessedAt = now;
        Attempts++;
    }

    public void MarkSkipped(DateTime now, string reason)
    {
        Status = OutboxStatus.Skipped;
        ProcessedAt = now;
        LastError = reason;
    }

    /// <summary>Records a failure and retries with exponential backoff (30 s, 1 min, 2 min, …).</summary>
    public void MarkFailed(DateTime now, string error)
    {
        Attempts++;
        LastError = error;
        if (Attempts >= MaxAttempts)
        {
            Status = OutboxStatus.Failed;
            ProcessedAt = now;
        }
        else
        {
            AvailableAt = now.AddSeconds(30 * Math.Pow(2, Attempts - 1));
        }
    }
}
