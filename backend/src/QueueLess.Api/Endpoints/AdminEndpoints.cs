using QueueLess.Api.Http;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Features.Bookings;
using QueueLess.Application.Features.Catalog;
using QueueLess.Application.Features.Dashboard;
using QueueLess.Application.Features.Settings;
using QueueLess.Domain.Bookings;

namespace QueueLess.Api.Endpoints;

/// <summary>The business back office. Every route needs a signed-in user; changes to setup need the Owner role.</summary>
public static class AdminEndpoints
{
    public const string OwnerPolicy = "Owner";

    public sealed record StatusRequest(BookingAction Action, string? Reason);

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/dashboard", (ISender s, CancellationToken ct) => s.Send(new GetDashboardQuery(), ct))
            .WithTags("Dashboard").WithSummary("KPIs, trends, utilisation and today's agenda");

        var bookings = api.MapGroup("/bookings").WithTags("Bookings");
        bookings.MapGet("/", (ISender s, CancellationToken ct, DateTime? from, DateTime? to, BookingStatus? status, Guid? staffId,
                string? search, int page = 1, int pageSize = 25, bool ascending = false) =>
                s.Send(new ListBookingsQuery(ToUtc(from), ToUtc(to), status, staffId, search, page, pageSize, ascending), ct))
            .WithSummary("Search and page bookings (staff see only their own)");
        bookings.MapPost("/{id:guid}/status", async (Guid id, StatusRequest body, ISender s, CancellationToken ct) =>
                (await s.Send(new UpdateBookingStatusCommand(id, body.Action, body.Reason), ct)).ToHttp())
            .WithSummary("Complete, mark as no-show, or cancel a booking");

        var services = api.MapGroup("/services").WithTags("Services");
        services.MapGet("/", (ISender s, CancellationToken ct) => s.Send(new ListServicesQuery(), ct));
        services.MapPost("/", async (SaveServiceCommand body, ISender s, CancellationToken ct) =>
            (await s.Send(body with { Id = null }, ct)).ToHttp()).RequireAuthorization(OwnerPolicy);
        services.MapPut("/{id:guid}", async (Guid id, SaveServiceCommand body, ISender s, CancellationToken ct) =>
            (await s.Send(body with { Id = id }, ct)).ToHttp()).RequireAuthorization(OwnerPolicy);
        services.MapDelete("/{id:guid}", async (Guid id, ISender s, CancellationToken ct) =>
            (await s.Send(new DeleteServiceCommand(id), ct)).ToHttp()).RequireAuthorization(OwnerPolicy);

        var staff = api.MapGroup("/staff").WithTags("Staff");
        staff.MapGet("/", (ISender s, CancellationToken ct) => s.Send(new ListStaffQuery(), ct));
        staff.MapPost("/", async (SaveStaffCommand body, ISender s, CancellationToken ct) =>
            (await s.Send(body with { Id = null }, ct)).ToHttp()).RequireAuthorization(OwnerPolicy);
        staff.MapPut("/{id:guid}", async (Guid id, SaveStaffCommand body, ISender s, CancellationToken ct) =>
            (await s.Send(body with { Id = id }, ct)).ToHttp()).RequireAuthorization(OwnerPolicy);

        var settings = api.MapGroup("/settings").WithTags("Settings");
        settings.MapGet("/", (ISender s, CancellationToken ct) => s.Send(new GetSettingsQuery(), ct));
        settings.MapPut("/", async (SettingsDto body, ISender s, CancellationToken ct) =>
            (await s.Send(new UpdateSettingsCommand(body), ct)).ToHttp()).RequireAuthorization(OwnerPolicy);

        api.MapGet("/notifications", (ISender s, CancellationToken ct) => s.Send(new ListNotificationsQuery(), ct))
            .WithTags("Notifications").WithSummary("Recent emails in the outbox and their delivery status");
    }

    private static DateTime? ToUtc(DateTime? value) => value?.Kind switch
    {
        null => null,
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.Value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value.Value, DateTimeKind.Utc),
    };
}
