using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QueueLess.Domain.Bookings;
using QueueLess.Domain.Catalog;
using QueueLess.Domain.Tenants;
using QueueLess.Domain.Users;

namespace QueueLess.Infrastructure.Persistence;

/// <summary>
/// Seeds "Glow Studio", a demo salon with staff, services, opening hours and about six weeks of
/// bookings (past and upcoming), so the dashboard and calendar look real on a fresh install.
/// Generation uses a fixed random seed and never creates overlapping appointments.
/// </summary>
public static class DemoSeeder
{
    public const string Slug = "glow-studio";
    public const string OwnerEmail = "demo@queueless.app";
    public const string StaffEmail = "leo@queueless.app";
    public const string Password = "Demo1234!";

    private static readonly string[] Customers =
    [
        "Olivia Bennett", "Liam Carter", "Emma Rodriguez", "Noah Patel", "Ava Thompson", "Elijah Kim", "Sophia Nguyen",
        "James Wilson", "Isabella Garcia", "Lucas Martin", "Mia Anderson", "Mason Lee", "Amelia Clark", "Ethan Hall",
        "Harper Lewis", "Logan Young", "Evelyn King", "Aiden Wright", "Abigail Scott", "Jackson Green", "Ella Baker",
        "Sebastian Adams", "Grace Nelson", "Henry Hill", "Chloe Ramirez", "Owen Campbell", "Zoe Mitchell", "Daniel Roberts",
    ];

    public static async Task SeedAsync(AppDbContext db, DateTime nowUtc, CancellationToken ct = default)
    {
        if (await db.Tenants.AnyAsync(t => t.Slug == Slug, ct)) return;

        var tenant = new Tenant
        {
            Name = "Glow Studio",
            Slug = Slug,
            Description = "Modern hair, beard and nail studio in the heart of Brooklyn. Walk out glowing.",
            Phone = "+1 (718) 555-0142",
            Address = "214 Bedford Ave, Brooklyn, NY",
            TimeZoneId = "America/New_York",
            Currency = "USD",
            BrandColor = "#8b5cf6",
            Policy = new BookingPolicy { SlotIntervalMinutes = 15, MinNoticeMinutes = 60, MaxAdvanceDays = 60, CancellationNoticeHours = 12 },
        };
        db.Tenants.Add(tenant);

        var hasher = new PasswordHasher<User>();
        User NewUser(string email, string name, UserRole role)
        {
            var user = new User { TenantId = tenant.Id, Email = email, FullName = name, Role = role };
            user.PasswordHash = hasher.HashPassword(user, Password);
            db.Users.Add(user);
            return user;
        }
        NewUser(OwnerEmail, "Jordan Blake", UserRole.Owner);
        var leoUser = NewUser(StaffEmail, "Leo Martins", UserRole.Staff);

        static List<WorkingHours> Hours(IEnumerable<DayOfWeek> days, params (int From, int To)[] blocks) =>
            [.. days.SelectMany(d => blocks.Select(b => WorkingHours.Create(d, new TimeOnly(b.From, 0), new TimeOnly(b.To, 0))))];

        var maya = Staff(tenant, "Maya Chen", "Senior Stylist", "#ec4899",
            Hours([DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday], (9, 13), (14, 18)));
        var leo = Staff(tenant, "Leo Martins", "Barber", "#3b82f6",
            Hours([DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday], (10, 19)));
        leo.UserId = leoUser.Id;
        leo.Email = StaffEmail;
        var aisha = Staff(tenant, "Aisha Rahman", "Nail Artist", "#14b8a6",
            Hours([DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday], (9, 17)));
        db.StaffMembers.AddRange(maya, leo, aisha);

        var services = new[]
        {
            Svc(tenant, "Women's Haircut", "Consultation, wash, precision cut and blow-dry.", 60, 10, 65, "#ec4899", false, maya),
            Svc(tenant, "Men's Cut", "Classic or modern cut, finished with a hot towel.", 30, 5, 35, "#3b82f6", false, leo, maya),
            Svc(tenant, "Beard Trim & Shape", "Line-up, trim and beard oil.", 20, 5, 20, "#6366f1", false, leo),
            Svc(tenant, "Full Colour", "Root-to-tip colour with gloss treatment. Paid online at booking.", 120, 15, 140, "#f59e0b", true, maya),
            Svc(tenant, "Gel Manicure", "Shape, cuticle care and long-lasting gel polish.", 45, 10, 40, "#14b8a6", false, aisha),
            Svc(tenant, "Spa Pedicure", "Soak, exfoliation, massage and polish.", 60, 10, 55, "#22c55e", false, aisha),
        };
        db.Services.AddRange(services);

        db.Bookings.AddRange(GenerateBookings(tenant, [maya, leo, aisha], nowUtc));
        await db.SaveChangesAsync(ct);
    }

    private static List<Booking> GenerateBookings(Tenant tenant, StaffMember[] staff, DateTime nowUtc)
    {
        var random = new Random(42);
        var zone = tenant.TimeZone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
        var bookings = new List<Booking>();

        for (var date = today.AddDays(-35); date <= today.AddDays(10); date = date.AddDays(1))
        {
            var isFuture = date > today;
            var fill = isFuture ? 0.45 - (date.DayNumber - today.DayNumber) * 0.03 : 0.62; // fewer bookings further out

            foreach (var member in staff)
            {
                foreach (var block in member.WorkingHours.Where(h => h.Day == date.DayOfWeek))
                {
                    var cursor = date.ToDateTime(block.Start);
                    var end = date.ToDateTime(block.End);
                    while (cursor < end)
                    {
                        var service = member.Services[random.Next(member.Services.Count)];
                        var fits = cursor.AddMinutes(service.DurationMinutes + service.BufferMinutes) <= end;
                        if (fits && random.NextDouble() < fill)
                        {
                            var startUtc = TimeZoneInfo.ConvertTimeToUtc(cursor, zone);
                            var customer = Customers[random.Next(Customers.Length)];
                            var status = startUtc < nowUtc
                                ? Pick(random, (BookingStatus.Completed, 88), (BookingStatus.Cancelled, 8), (BookingStatus.NoShow, 4))
                                : Pick(random, (BookingStatus.Confirmed, 93), (BookingStatus.Cancelled, 7));

                            var booking = Booking.Import(service, member.Id, startUtc, tenant.Currency, customer,
                                customer.ToLowerInvariant().Replace(' ', '.') + "@example.com",
                                $"+1 (917) 555-{random.Next(1000, 9999)}", status,
                                createdAt: startUtc.AddDays(-random.Next(1, 14)));
                            booking.TenantId = tenant.Id;
                            bookings.Add(booking);
                            cursor = cursor.AddMinutes(service.DurationMinutes + service.BufferMinutes);
                        }
                        else
                        {
                            cursor = cursor.AddMinutes(30);
                        }
                    }
                }
            }
        }
        return bookings;
    }

    private static BookingStatus Pick(Random random, params (BookingStatus Status, int Weight)[] options)
    {
        var roll = random.Next(options.Sum(o => o.Weight));
        foreach (var (status, weight) in options)
        {
            if (roll < weight) return status;
            roll -= weight;
        }
        return options[0].Status;
    }

    private static StaffMember Staff(Tenant tenant, string name, string title, string color, List<WorkingHours> hours) =>
        new() { TenantId = tenant.Id, Name = name, Title = title, Color = color, WorkingHours = hours };

    private static Service Svc(Tenant tenant, string name, string description, int minutes, int buffer, decimal price,
        string color, bool prepay, params StaffMember[] staff)
    {
        var service = new Service
        {
            TenantId = tenant.Id, Name = name, Description = description, DurationMinutes = minutes, BufferMinutes = buffer,
            Price = price, Color = color, RequiresPrepayment = prepay, Staff = [.. staff],
        };
        foreach (var member in staff) member.Services.Add(service);
        return service;
    }
}
