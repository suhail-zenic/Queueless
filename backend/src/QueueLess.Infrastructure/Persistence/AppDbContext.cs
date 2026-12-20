using Microsoft.EntityFrameworkCore;
using Npgsql;
using QueueLess.Application.Abstractions;
using QueueLess.Domain.Bookings;
using QueueLess.Domain.Catalog;
using QueueLess.Domain.Common;
using QueueLess.Domain.Notifications;
using QueueLess.Domain.Tenants;
using QueueLess.Domain.Users;

namespace QueueLess.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant) : DbContext(options), IAppDbContext
{
    public const string NoOverlapConstraint = "EX_Bookings_NoOverlap";

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();
    public DbSet<WorkingHours> WorkingHours => Set<WorkingHours>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <summary>Read by the global query filters. EF re-evaluates it for every query on this context instance.</summary>
    private Guid? CurrentTenantId => tenant.TenantId;

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasPostgresExtension("btree_gist");

        b.Entity<Tenant>(e =>
        {
            e.Property(t => t.Name).HasMaxLength(100);
            e.Property(t => t.Slug).HasMaxLength(50);
            e.HasIndex(t => t.Slug).IsUnique();
            e.Property(t => t.TimeZoneId).HasMaxLength(64);
            e.Property(t => t.Currency).HasMaxLength(3);
            e.Property(t => t.BrandColor).HasMaxLength(7);
            e.OwnsOne(t => t.Policy);
            e.Ignore(t => t.TimeZone);
        });

        b.Entity<User>(e =>
        {
            e.Property(u => u.Email).HasMaxLength(200);
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.FullName).HasMaxLength(100);
            e.Property(u => u.Role).HasConversion<string>().HasMaxLength(16);
            e.HasOne<Tenant>().WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RefreshToken>(e =>
        {
            e.Property(t => t.TokenHash).HasMaxLength(64);
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasIndex(t => t.FamilyId);
            e.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Service>(e =>
        {
            e.Property(s => s.Name).HasMaxLength(100);
            e.Property(s => s.Description).HasMaxLength(500);
            e.Property(s => s.Price).HasPrecision(10, 2);
            e.Property(s => s.Color).HasMaxLength(7);
            e.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.Staff).WithMany(s => s.Services).UsingEntity(j => j.ToTable("ServiceStaff"));
        });

        b.Entity<StaffMember>(e =>
        {
            e.Property(s => s.Name).HasMaxLength(100);
            e.Property(s => s.Title).HasMaxLength(100);
            e.Property(s => s.Email).HasMaxLength(200);
            e.Property(s => s.Color).HasMaxLength(7);
            e.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.WorkingHours).WithOne().HasForeignKey(h => h.StaffMemberId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Booking>(e =>
        {
            e.Property(x => x.Reference).HasMaxLength(12);
            e.HasIndex(x => x.Reference).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.StartsAt });
            e.HasIndex(x => new { x.StaffMemberId, x.StartsAt });
            e.HasIndex(x => x.PaymentSessionId);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PaymentStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Price).HasPrecision(10, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.CustomerName).HasMaxLength(100);
            e.Property(x => x.CustomerEmail).HasMaxLength(200);
            e.Property(x => x.CustomerPhone).HasMaxLength(30);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.PaymentSessionId).HasMaxLength(200);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.StaffMember).WithMany().HasForeignKey(x => x.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.BlocksCalendar);
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.Property(m => m.Type).HasConversion<string>().HasMaxLength(32);
            e.Property(m => m.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(m => m.Recipient).HasMaxLength(200);
            e.Property(m => m.Subject).HasMaxLength(300);
            e.HasIndex(m => new { m.Status, m.AvailableAt });
            e.HasIndex(m => new { m.TenantId, m.CreatedAt });
        });

        // Tenant isolation: tenant-owned data is invisible unless it belongs to the current tenant.
        // With no tenant set, these queries return nothing, so a forgotten filter can't leak data.
        b.Entity<User>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<Service>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<StaffMember>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<Booking>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<OutboxMessage>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State == EntityState.Added && entry.Entity.TenantId == Guid.Empty)
            {
                entry.Entity.TenantId = CurrentTenantId
                    ?? throw new InvalidOperationException($"Cannot save a {entry.Entity.GetType().Name} without a tenant.");
            }
            else if (entry.State is EntityState.Modified or EntityState.Deleted
                     && CurrentTenantId is { } current && entry.Entity.TenantId != current)
            {
                throw new InvalidOperationException("Cross-tenant write blocked.");
            }
        }

        var placesBooking = ChangeTracker.Entries<Booking>().Any(e => e.State is EntityState.Added or EntityState.Modified);

        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (placesBooking && IsBookingRace(ex))
        {
            throw new ConflictException("slot.taken", "Sorry, someone just booked that time. Please choose another slot.");
        }
    }

    // Concurrent inserts into the same GiST exclusion range either fail the constraint (23P01)
    // or, when they wait on each other, get picked as a deadlock victim (40P01). Either way only
    // one booking wins; EF may wrap the latter as a "transient failure" InvalidOperationException.
    private static bool IsBookingRace(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation or PostgresErrorCodes.DeadlockDetected })
                return true;
        }
        return false;
    }
}
