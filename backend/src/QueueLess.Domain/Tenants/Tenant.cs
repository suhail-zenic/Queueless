using QueueLess.Domain.Common;

namespace QueueLess.Domain.Tenants;

/// <summary>A business using QueueLess, for example a salon, clinic or barbershop.</summary>
public sealed class Tenant : Entity
{
    public required string Name { get; set; }

    /// <summary>Public booking page address: /book/{slug}.</summary>
    public required string Slug { get; set; }

    public string? Description { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }

    /// <summary>IANA time zone. Opening hours are defined in it, and bookings are stored in UTC.</summary>
    public string TimeZoneId { get; set; } = "UTC";

    public string Currency { get; set; } = "USD";
    public string BrandColor { get; set; } = "#6366f1";
    public BookingPolicy Policy { get; set; } = new();
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    public TimeZoneInfo TimeZone => TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
}

public sealed class BookingPolicy
{
    /// <summary>Start times are offered every N minutes.</summary>
    public int SlotIntervalMinutes { get; set; } = 15;

    /// <summary>The earliest bookable time is this many minutes from now.</summary>
    public int MinNoticeMinutes { get; set; } = 60;

    /// <summary>How far ahead customers can book.</summary>
    public int MaxAdvanceDays { get; set; } = 60;

    /// <summary>Customers can cancel online until this many hours before the start.</summary>
    public int CancellationNoticeHours { get; set; } = 12;
}
