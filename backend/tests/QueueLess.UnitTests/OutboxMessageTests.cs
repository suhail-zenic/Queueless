using QueueLess.Domain.Catalog;
using QueueLess.Domain.Common;
using QueueLess.Domain.Notifications;

namespace QueueLess.UnitTests;

public class OutboxMessageTests
{
    private static readonly DateTime Now = new(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);

    private static OutboxMessage Message(DateTime? availableAt = null) =>
        OutboxMessage.Create(Guid.NewGuid(), null, NotificationType.BookingReminder, "ana@example.com", "Reminder", "See you tomorrow", Now, availableAt);

    [Fact]
    public void Is_available_immediately_unless_scheduled()
    {
        Assert.Equal(Now, Message().AvailableAt);
        Assert.Equal(Now.AddDays(2), Message(Now.AddDays(2)).AvailableAt);
    }

    [Fact]
    public void Failures_back_off_exponentially_then_give_up()
    {
        var message = Message();
        var expectedDelays = new[] { 30, 60, 120, 240 };

        foreach (var seconds in expectedDelays)
        {
            message.MarkFailed(Now, "smtp timeout");
            Assert.Equal(OutboxStatus.Pending, message.Status);
            Assert.Equal(Now.AddSeconds(seconds), message.AvailableAt);
        }

        message.MarkFailed(Now, "smtp timeout");

        Assert.Equal(OutboxStatus.Failed, message.Status);
        Assert.Equal(OutboxMessage.MaxAttempts, message.Attempts);
        Assert.Equal(Now, message.ProcessedAt);
        Assert.Equal("smtp timeout", message.LastError);
    }

    [Fact]
    public void Sent_message_records_the_attempt()
    {
        var message = Message();
        message.MarkFailed(Now, "boom");
        message.MarkSent(Now.AddMinutes(1));

        Assert.Equal(OutboxStatus.Sent, message.Status);
        Assert.Equal(2, message.Attempts);
    }
}

public class WorkingHoursTests
{
    [Fact]
    public void Rejects_shifts_that_end_before_they_start()
    {
        Assert.Throws<DomainException>(() => WorkingHours.Create(DayOfWeek.Monday, new TimeOnly(17, 0), new TimeOnly(9, 0)));
    }

    [Fact]
    public void Accepts_a_valid_shift()
    {
        var hours = WorkingHours.Create(DayOfWeek.Friday, new TimeOnly(9, 0), new TimeOnly(17, 30));

        Assert.Equal(DayOfWeek.Friday, hours.Day);
        Assert.Equal(new TimeOnly(17, 30), hours.End);
    }
}
