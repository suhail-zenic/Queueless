using QueueLess.Domain.Scheduling;

namespace QueueLess.UnitTests;

public class AvailabilityCalculatorTests
{
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly DateOnly Monday = new(2027, 1, 11); // EST, UTC-5
    private static readonly DateTime SundayNoonUtc = new(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Maya = Guid.NewGuid();
    private static readonly Guid Leo = Guid.NewGuid();

    private static StaffSchedule Staff(Guid id, DayOfWeek day, string start, string end, params TimeRange[] busy) =>
        new(id, [new WorkingInterval(day, TimeOnly.Parse(start), TimeOnly.Parse(end))], busy);

    private static AvailabilityQuery Query(
        DateOnly date, IReadOnlyList<StaffSchedule> staff, DateTime? now = null,
        int duration = 30, int buffer = 0, int interval = 30, int notice = 0, int maxAdvance = 60) =>
        new(date, NewYork, duration, buffer, interval, notice, maxAdvance, now ?? SundayNoonUtc, staff);

    private static DateTime Utc(int month, int day, int hour, int minute = 0) =>
        new(2027, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static string[] LocalTimes(IEnumerable<Slot> slots) =>
        slots.Select(s => s.LocalStart.ToString("HH:mm")).ToArray();

    [Fact]
    public void Generates_slots_across_opening_hours_that_fit_the_duration()
    {
        var slots = AvailabilityCalculator.GetSlots(Query(Monday, [Staff(Maya, DayOfWeek.Monday, "09:00", "12:00")]));

        Assert.Equal(["09:00", "09:30", "10:00", "10:30", "11:00", "11:30"], LocalTimes(slots));
        Assert.Equal(Utc(1, 11, 14), slots[0].StartUtc); // 09:00 EST is 14:00 UTC
    }

    [Fact]
    public void Last_slot_must_finish_by_closing_time()
    {
        var slots = AvailabilityCalculator.GetSlots(Query(Monday, [Staff(Maya, DayOfWeek.Monday, "09:00", "10:00")], duration: 45, interval: 15));

        Assert.Equal(["09:00", "09:15"], LocalTimes(slots));
    }

    [Fact]
    public void Existing_bookings_block_overlapping_slots_including_the_cleanup_buffer()
    {
        var busy = new TimeRange(Utc(1, 11, 15), Utc(1, 11, 15, 45)); // 10:00–10:45 local
        var slots = AvailabilityCalculator.GetSlots(Query(Monday, [Staff(Maya, DayOfWeek.Monday, "09:00", "12:00", busy)], buffer: 15));

        // 09:30 would run until 10:15 once its 15-minute buffer is added, so it clashes.
        Assert.Equal(["09:00", "11:00", "11:30"], LocalTimes(slots));
    }

    [Fact]
    public void Respects_minimum_notice()
    {
        var now = Utc(1, 11, 14, 20); // 09:20 local
        var slots = AvailabilityCalculator.GetSlots(Query(Monday, [Staff(Maya, DayOfWeek.Monday, "09:00", "12:00")], now: now, notice: 60));

        Assert.Equal(["10:30", "11:00", "11:30"], LocalTimes(slots));
    }

    [Fact]
    public void Returns_nothing_for_past_dates_or_beyond_the_booking_horizon()
    {
        var staff = new[] { Staff(Maya, DayOfWeek.Monday, "09:00", "12:00") };

        Assert.Empty(AvailabilityCalculator.GetSlots(Query(new DateOnly(2027, 1, 4), staff)));
        Assert.Empty(AvailabilityCalculator.GetSlots(Query(Monday, staff, maxAdvance: 0)));
    }

    [Fact]
    public void Returns_nothing_on_days_off()
    {
        var slots = AvailabilityCalculator.GetSlots(Query(Monday, [Staff(Maya, DayOfWeek.Tuesday, "09:00", "17:00")]));

        Assert.Empty(slots);
    }

    [Fact]
    public void Merges_staff_into_one_slot_list_and_tracks_who_is_free()
    {
        var mayaBusy = new TimeRange(Utc(1, 11, 14), Utc(1, 11, 14, 30)); // Maya is booked at 09:00
        var slots = AvailabilityCalculator.GetSlots(Query(Monday,
        [
            Staff(Maya, DayOfWeek.Monday, "09:00", "10:00", mayaBusy),
            Staff(Leo, DayOfWeek.Monday, "09:00", "10:00"),
        ]));

        Assert.Equal(["09:00", "09:30"], LocalTimes(slots));
        Assert.Equal([Leo], slots[0].StaffIds);
        Assert.Equal([Maya, Leo], slots[1].StaffIds);
    }

    [Fact]
    public void Skips_wall_clock_times_that_do_not_exist_on_the_spring_forward_day()
    {
        var dstDay = new DateOnly(2027, 3, 14); // US clocks jump from 02:00 to 03:00
        var now = Utc(3, 1, 12);
        var slots = AvailabilityCalculator.GetSlots(Query(dstDay, [Staff(Maya, DayOfWeek.Sunday, "01:00", "04:00")], now: now));

        Assert.Equal(["01:00", "01:30", "03:00", "03:30"], LocalTimes(slots));
        Assert.Equal(Utc(3, 14, 6), slots[0].StartUtc); // 01:00 EST is 06:00 UTC
        Assert.Equal(Utc(3, 14, 7), slots[2].StartUtc);                 // 03:00 EDT is 07:00 UTC
    }

    [Fact]
    public void Uses_the_business_time_zone_offset_after_daylight_saving_starts()
    {
        var summerMonday = new DateOnly(2027, 6, 7);
        var slots = AvailabilityCalculator.GetSlots(Query(summerMonday, [Staff(Maya, DayOfWeek.Monday, "09:00", "09:30")], now: Utc(6, 1, 0), maxAdvance: 30));

        Assert.Equal(Utc(6, 7, 13), Assert.Single(slots).StartUtc); // 09:00 EDT is 13:00 UTC
    }
}
