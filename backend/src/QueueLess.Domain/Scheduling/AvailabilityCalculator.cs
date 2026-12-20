namespace QueueLess.Domain.Scheduling;

public sealed record TimeRange(DateTime StartUtc, DateTime EndUtc)
{
    public bool Overlaps(TimeRange other) => StartUtc < other.EndUtc && other.StartUtc < EndUtc;
}

public sealed record WorkingInterval(DayOfWeek Day, TimeOnly Start, TimeOnly End);

/// <summary>One staff member's week, plus the time already taken on the requested day.</summary>
public sealed record StaffSchedule(Guid StaffId, IReadOnlyList<WorkingInterval> Hours, IReadOnlyList<TimeRange> Busy);

public sealed record AvailabilityQuery(
    DateOnly Date,
    TimeZoneInfo TimeZone,
    int DurationMinutes,
    int BufferMinutes,
    int SlotIntervalMinutes,
    int MinNoticeMinutes,
    int MaxAdvanceDays,
    DateTime NowUtc,
    IReadOnlyList<StaffSchedule> Staff);

/// <summary>A bookable start time and the staff who are free for it.</summary>
public sealed record Slot(DateTime StartUtc, DateTime LocalStart, IReadOnlyList<Guid> StaffIds);

/// <summary>
/// Works out bookable slots with no I/O, so it is fully unit-testable. Opening hours are local
/// wall-clock times in the business's time zone. Each candidate is converted to UTC, which
/// handles daylight-saving changes, including start times that don't exist on DST-gap days.
/// </summary>
public static class AvailabilityCalculator
{
    public static IReadOnlyList<Slot> GetSlots(AvailabilityQuery q)
    {
        if (q.DurationMinutes <= 0 || q.SlotIntervalMinutes <= 0) return [];

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(q.NowUtc, q.TimeZone));
        if (q.Date < today || q.Date > today.AddDays(q.MaxAdvanceDays)) return [];

        var earliest = q.NowUtc.AddMinutes(q.MinNoticeMinutes);
        var duration = TimeSpan.FromMinutes(q.DurationMinutes);
        var blocked = TimeSpan.FromMinutes(q.DurationMinutes + q.BufferMinutes);
        var step = TimeSpan.FromMinutes(q.SlotIntervalMinutes);

        var slots = new SortedDictionary<DateTime, (DateTime Local, List<Guid> Staff)>();

        foreach (var staff in q.Staff)
        {
            foreach (var interval in staff.Hours.Where(h => h.Day == q.Date.DayOfWeek))
            {
                var dayStart = q.Date.ToDateTime(interval.Start);
                var dayEnd = q.Date.ToDateTime(interval.End);

                for (var local = dayStart; local + duration <= dayEnd; local += step)
                {
                    if (q.TimeZone.IsInvalidTime(local)) continue; // skipped by a DST jump

                    var startUtc = TimeZoneInfo.ConvertTimeToUtc(local, q.TimeZone);
                    if (startUtc < earliest) continue;

                    var candidate = new TimeRange(startUtc, startUtc + blocked);
                    if (staff.Busy.Any(b => b.Overlaps(candidate))) continue;

                    if (!slots.TryGetValue(startUtc, out var entry))
                        slots[startUtc] = entry = (local, []);
                    entry.Staff.Add(staff.StaffId);
                }
            }
        }

        return slots.Select(s => new Slot(s.Key, s.Value.Local, s.Value.Staff)).ToList();
    }
}
