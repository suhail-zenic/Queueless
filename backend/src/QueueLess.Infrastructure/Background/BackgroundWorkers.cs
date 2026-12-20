using System.Net;
using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QueueLess.Domain.Bookings;
using QueueLess.Domain.Notifications;
using QueueLess.Infrastructure.Persistence;

namespace QueueLess.Infrastructure.Background;

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken);
}

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "QueueLess <no-reply@queueless.app>";
}

internal sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken)
    {
        var o = options.Value;
        using var message = new MailMessage(MailAddress.TryCreate(o.From, out var from) ? from : new MailAddress("no-reply@queueless.app"), new MailAddress(to))
        {
            Subject = subject,
            Body = body,
        };
        using var client = new SmtpClient(o.Host, o.Port) { EnableSsl = o.EnableSsl };
        if (!string.IsNullOrEmpty(o.Username)) client.Credentials = new NetworkCredential(o.Username, o.Password);
        await client.SendMailAsync(message, cancellationToken);
    }
}

/// <summary>Development and demo sender: logs the email instead of delivering it.</summary>
internal sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken)
    {
        logger.LogInformation("Email (not delivered, no SMTP configured) to {To}: {Subject}", to, subject);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Delivers outbox emails. Each batch is claimed with <c>FOR UPDATE SKIP LOCKED</c>, so several
/// API instances can run this worker without ever sending the same email twice.
/// </summary>
internal sealed class OutboxProcessor(IServiceScopeFactory scopes, TimeProvider clock, ILogger<OutboxProcessor> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private const int BatchSize = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        do
        {
            try
            {
                while (await ProcessBatchAsync(stoppingToken) == BatchSize) { /* drain the backlog */ }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Outbox batch failed");
            }
        } while (await WaitAsync(timer, stoppingToken));
    }

    internal async Task<int> ProcessBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var now = clock.GetUtcNow().UtcDateTime;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var batch = await db.OutboxMessages
            .FromSqlInterpolated($"""
                SELECT * FROM "OutboxMessages"
                WHERE "Status" = 'Pending' AND "AvailableAt" <= {now}
                ORDER BY "AvailableAt"
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .IgnoreQueryFilters()
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            if (message.Type == NotificationType.BookingReminder && message.BookingId is { } bookingId)
            {
                var status = await db.Bookings.IgnoreQueryFilters().Where(b => b.Id == bookingId).Select(b => (BookingStatus?)b.Status).FirstOrDefaultAsync(ct);
                if (status != BookingStatus.Confirmed)
                {
                    message.MarkSkipped(now, $"Booking is {status?.ToString() ?? "gone"}; reminder not needed.");
                    continue;
                }
            }

            try
            {
                await sender.SendAsync(message.Recipient, message.Subject, message.Body, ct);
                message.MarkSent(now);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Sending outbox message {Id} failed (attempt {Attempt})", message.Id, message.Attempts + 1);
                message.MarkFailed(now, ex.Message);
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return batch.Count;
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}

/// <summary>Releases slots held by bookings whose online payment was never completed.</summary>
internal sealed class BookingExpiryWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<BookingExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        try
        {
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var now = clock.GetUtcNow().UtcDateTime;

                    var stale = await db.Bookings.IgnoreQueryFilters()
                        .Where(b => b.Status == BookingStatus.PendingPayment && b.PaymentExpiresAt <= now)
                        .ToListAsync(stoppingToken);
                    if (stale.Count == 0) continue;

                    stale.ForEach(b => b.TryExpire(now));
                    await db.SaveChangesAsync(stoppingToken);
                    logger.LogInformation("Expired {Count} unpaid bookings", stale.Count);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Booking expiry run failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
