using FluentValidation;
using Microsoft.EntityFrameworkCore;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Common;
using QueueLess.Application.Features.Auth;
using QueueLess.Domain.Catalog;
using QueueLess.Domain.Users;

namespace QueueLess.Application.Features.Catalog;

// ================================================================ Services

public sealed record ListServicesQuery : IRequest<IReadOnlyList<ServiceDto>>;

internal sealed class ListServicesHandler(IAppDbContext db) : IRequestHandler<ListServicesQuery, IReadOnlyList<ServiceDto>>
{
    public async Task<IReadOnlyList<ServiceDto>> Handle(ListServicesQuery request, CancellationToken ct) =>
        (await db.Services.AsNoTracking().Include(s => s.Staff).OrderBy(s => s.Name).ToListAsync(ct))
            .Select(s => s.ToDto()).ToList();
}

public sealed record SaveServiceCommand(
    Guid? Id, string Name, string? Description, int DurationMinutes, int BufferMinutes, decimal Price,
    string Color, bool IsActive, bool RequiresPrepayment, IReadOnlyList<Guid> StaffIds) : IRequest<Result<ServiceDto>>;

public sealed class SaveServiceValidator : AbstractValidator<SaveServiceCommand>
{
    public SaveServiceValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(500);
        RuleFor(x => x.DurationMinutes).InclusiveBetween(5, 480).Must(m => m % 5 == 0).WithMessage("Duration must be a multiple of 5 minutes.");
        RuleFor(x => x.BufferMinutes).InclusiveBetween(0, 120);
        RuleFor(x => x.Price).InclusiveBetween(0, 100_000);
        RuleFor(x => x.Color).Must(Validation.IsHexColor).WithMessage("Use a hex colour like #6366f1.");
        RuleFor(x => x).Must(x => !x.RequiresPrepayment || x.Price > 0)
            .WithName("requiresPrepayment").WithMessage("Free services can't require prepayment.");
    }
}

internal sealed class SaveServiceHandler(IAppDbContext db) : IRequestHandler<SaveServiceCommand, Result<ServiceDto>>
{
    public async Task<Result<ServiceDto>> Handle(SaveServiceCommand r, CancellationToken ct)
    {
        Service service;
        if (r.Id is { } id)
        {
            var existing = await db.Services.Include(s => s.Staff).FirstOrDefaultAsync(s => s.Id == id, ct);
            if (existing is null) return Error.NotFound("Service");
            service = existing;
        }
        else
        {
            service = new Service { Name = r.Name };
            db.Services.Add(service);
        }

        service.Name = r.Name.Trim();
        service.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        service.DurationMinutes = r.DurationMinutes;
        service.BufferMinutes = r.BufferMinutes;
        service.Price = r.Price;
        service.Color = r.Color;
        service.IsActive = r.IsActive;
        service.RequiresPrepayment = r.RequiresPrepayment;
        service.Staff = await db.StaffMembers.Where(s => r.StaffIds.Contains(s.Id)).ToListAsync(ct);

        await db.SaveChangesAsync(ct);
        return service.ToDto();
    }
}

public sealed record DeleteServiceCommand(Guid Id) : IRequest<Result>;

internal sealed class DeleteServiceHandler(IAppDbContext db) : IRequestHandler<DeleteServiceCommand, Result>
{
    public async Task<Result> Handle(DeleteServiceCommand request, CancellationToken ct)
    {
        var service = await db.Services.FirstOrDefaultAsync(s => s.Id == request.Id, ct);
        if (service is null) return Error.NotFound("Service");

        // Keep history intact: services with bookings are archived rather than deleted.
        if (await db.Bookings.AnyAsync(b => b.ServiceId == service.Id, ct)) service.IsActive = false;
        else db.Services.Remove(service);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ================================================================ Staff

public sealed record ListStaffQuery : IRequest<IReadOnlyList<StaffDto>>;

internal sealed class ListStaffHandler(IAppDbContext db) : IRequestHandler<ListStaffQuery, IReadOnlyList<StaffDto>>
{
    public async Task<IReadOnlyList<StaffDto>> Handle(ListStaffQuery request, CancellationToken ct) =>
        (await db.StaffMembers.AsNoTracking()
            .Include(s => s.Services).Include(s => s.WorkingHours)
            .OrderBy(s => s.Name).ToListAsync(ct))
            .Select(s => s.ToDto()).ToList();
}

public sealed record SaveStaffCommand(
    Guid? Id, string Name, string? Title, string? Email, string Color, bool IsActive,
    IReadOnlyList<Guid> ServiceIds, IReadOnlyList<HoursDto> Hours,
    string? LoginPassword) : IRequest<Result<StaffDto>>;

public sealed class SaveStaffValidator : AbstractValidator<SaveStaffCommand>
{
    public SaveStaffValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Title).MaximumLength(100);
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Color).Must(Validation.IsHexColor).WithMessage("Use a hex colour like #22d3ee.");
        RuleFor(x => x.Email).NotEmpty().When(x => !string.IsNullOrEmpty(x.LoginPassword))
            .WithMessage("An email is required to create a login.");
        RuleFor(x => x.LoginPassword!).PasswordRules().When(x => !string.IsNullOrEmpty(x.LoginPassword));

        RuleForEach(x => x.Hours).ChildRules(h =>
        {
            h.RuleFor(x => x.Day).InclusiveBetween(0, 6);
            h.RuleFor(x => x.Start).Must(t => TimeOnly.TryParse(t, out _)).WithMessage("Use HH:mm.");
            h.RuleFor(x => x.End).Must(t => TimeOnly.TryParse(t, out _)).WithMessage("Use HH:mm.");
            h.RuleFor(x => x).Must(x => !TimeOnly.TryParse(x.Start, out var s) || !TimeOnly.TryParse(x.End, out var e) || e > s)
                .WithName("hours").WithMessage("Each interval must end after it starts.");
        });
        RuleFor(x => x.Hours).Must(NoOverlaps).WithMessage("Working hours on the same day can't overlap.");
    }

    private static bool NoOverlaps(IReadOnlyList<HoursDto> hours) =>
        hours.Where(h => TimeOnly.TryParse(h.Start, out _) && TimeOnly.TryParse(h.End, out _))
            .GroupBy(h => h.Day)
            .All(day =>
            {
                var sorted = day.Select(h => (S: TimeOnly.Parse(h.Start), E: TimeOnly.Parse(h.End))).OrderBy(h => h.S).ToList();
                return sorted.Zip(sorted.Skip(1)).All(p => p.First.E <= p.Second.S);
            });
}

internal sealed class SaveStaffHandler(IAppDbContext db, IPasswordService passwords, ITenantContext tenant)
    : IRequestHandler<SaveStaffCommand, Result<StaffDto>>
{
    public async Task<Result<StaffDto>> Handle(SaveStaffCommand r, CancellationToken ct)
    {
        StaffMember staff;
        if (r.Id is { } id)
        {
            var existing = await db.StaffMembers.Include(s => s.Services).Include(s => s.WorkingHours)
                .FirstOrDefaultAsync(s => s.Id == id, ct);
            if (existing is null) return Error.NotFound("Staff member");
            staff = existing;
            db.WorkingHours.RemoveRange(staff.WorkingHours);
        }
        else
        {
            staff = new StaffMember { Name = r.Name };
            db.StaffMembers.Add(staff);
        }

        staff.Name = r.Name.Trim();
        staff.Title = string.IsNullOrWhiteSpace(r.Title) ? null : r.Title.Trim();
        staff.Email = string.IsNullOrWhiteSpace(r.Email) ? null : r.Email.Trim().ToLowerInvariant();
        staff.Color = r.Color;
        staff.IsActive = r.IsActive;
        staff.Services = await db.Services.Where(s => r.ServiceIds.Contains(s.Id)).ToListAsync(ct);
        staff.WorkingHours = r.Hours
            .Select(h => WorkingHours.Create((DayOfWeek)h.Day, TimeOnly.Parse(h.Start), TimeOnly.Parse(h.End)))
            .ToList();

        if (!string.IsNullOrEmpty(r.LoginPassword) && staff.UserId is null)
        {
            if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == staff.Email, ct))
                return Error.Conflict("auth.email_taken", "Another account already uses this email.");

            var user = new User { TenantId = tenant.TenantId!.Value, Email = staff.Email!, FullName = staff.Name, Role = UserRole.Staff };
            user.PasswordHash = passwords.Hash(user, r.LoginPassword);
            db.Users.Add(user);
            staff.UserId = user.Id;
        }

        await db.SaveChangesAsync(ct);
        return staff.ToDto();
    }
}
