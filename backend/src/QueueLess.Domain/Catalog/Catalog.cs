using QueueLess.Domain.Common;

namespace QueueLess.Domain.Catalog;

/// <summary>Something customers can book: "Men's haircut, 30 min, $35".</summary>
public sealed class Service : Entity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public int DurationMinutes { get; set; }

    /// <summary>Clean-up time blocked after each appointment. Customers don't see it.</summary>
    public int BufferMinutes { get; set; }

    public decimal Price { get; set; }
    public string Color { get; set; } = "#6366f1";
    public bool IsActive { get; set; } = true;

    /// <summary>When true, customers must pay online before the booking is confirmed.</summary>
    public bool RequiresPrepayment { get; set; }

    public List<StaffMember> Staff { get; set; } = [];
}

public sealed class StaffMember : Entity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public string? Title { get; set; }
    public string? Email { get; set; }
    public string Color { get; set; } = "#22d3ee";
    public bool IsActive { get; set; } = true;

    /// <summary>The login linked to this staff member, if they have one.</summary>
    public Guid? UserId { get; set; }

    public List<Service> Services { get; set; } = [];
    public List<WorkingHours> WorkingHours { get; set; } = [];
}

/// <summary>One working interval on a weekday, in the business's local time. Several intervals model breaks.</summary>
public sealed class WorkingHours : Entity
{
    public Guid StaffMemberId { get; set; }
    public DayOfWeek Day { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }

    public static WorkingHours Create(DayOfWeek day, TimeOnly start, TimeOnly end)
    {
        if (end <= start) throw new DomainException("hours.invalid", "Working hours must end after they start.");
        return new WorkingHours { Day = day, Start = start, End = end };
    }
}
