using QueueLess.Api.Http;
using QueueLess.Application.Abstractions;
using QueueLess.Application.Features.Payments;
using QueueLess.Application.Features.Public;
using QueueLess.Infrastructure.Payments;
using QueueLess.Infrastructure.Persistence;
using Stripe;

namespace QueueLess.Api.Endpoints;

/// <summary>Anonymous endpoints used by customers: the booking page and the "manage booking" link.</summary>
public static class PublicEndpoints
{
    public const string BookingRateLimit = "public-booking";

    public sealed record CreateBookingRequest(
        Guid ServiceId, Guid? StaffId, DateTimeOffset StartsAt,
        string CustomerName, string CustomerEmail, string? CustomerPhone, string? Notes);

    public sealed record TokenRequest(string Token, string? Reason);

    public static void MapPublicEndpoints(this IEndpointRouteBuilder app)
    {
        var pub = app.MapGroup("/api/public").WithTags("Public booking");

        pub.MapGet("/businesses/{slug}", async (string slug, ISender s, CancellationToken ct) =>
            (await s.Send(new GetPublicBusinessQuery(slug), ct)).ToHttp());

        pub.MapGet("/businesses/{slug}/availability", async (string slug, Guid serviceId, Guid? staffId, DateOnly date, ISender s, CancellationToken ct) =>
            (await s.Send(new GetAvailabilityQuery(slug, serviceId, staffId, date), ct)).ToHttp());

        pub.MapPost("/businesses/{slug}/bookings", async (string slug, CreateBookingRequest r, ISender s, CancellationToken ct) =>
                (await s.Send(new CreateBookingCommand(slug, r.ServiceId, r.StaffId, r.StartsAt,
                    r.CustomerName, r.CustomerEmail, r.CustomerPhone, r.Notes), ct)).ToHttp())
            .RequireRateLimiting(BookingRateLimit);

        pub.MapGet("/bookings/{reference}", async (string reference, string token, ISender s, CancellationToken ct) =>
            (await s.Send(new GetManagedBookingQuery(reference, token), ct)).ToHttp());

        pub.MapPost("/bookings/{reference}/cancel", async (string reference, TokenRequest r, ISender s, CancellationToken ct) =>
            (await s.Send(new CancelManagedBookingCommand(reference, r.Token, r.Reason), ct)).ToHttp());

        pub.MapPost("/bookings/{reference}/simulate-payment", async (string reference, TokenRequest r, ISender s, CancellationToken ct) =>
                (await s.Send(new SimulatePaymentCommand(reference, r.Token), ct)).ToHttp())
            .WithSummary("Complete the built-in test checkout (only when Stripe isn't configured)");

        app.MapPost("/api/webhooks/stripe", async (HttpRequest request, StripeWebhookVerifier verifier, ISender s, ILogger<StripeWebhookVerifier> logger, CancellationToken ct) =>
            {
                var json = await new StreamReader(request.Body).ReadToEndAsync(ct);
                string? sessionId;
                try
                {
                    sessionId = verifier.CompletedSessionId(json, request.Headers["Stripe-Signature"].ToString());
                }
                catch (StripeException ex)
                {
                    logger.LogWarning("Rejected Stripe webhook: {Message}", ex.Message);
                    return Results.BadRequest();
                }
                if (sessionId is not null) await s.Send(new ConfirmPaymentCommand(sessionId), ct);
                return Results.Ok();
            })
            .WithTags("Webhooks").WithSummary("Stripe checkout.session.completed → confirms the booking");

        app.MapGet("/api/meta", (IPaymentGateway payments, IConfiguration config) => new
            {
                PaymentsSimulated = payments.IsSimulated,
                Demo = config.GetValue("Demo:Seed", true)
                    ? new { DemoSeeder.Slug, DemoSeeder.OwnerEmail, DemoSeeder.StaffEmail, DemoSeeder.Password }
                    : null,
            })
            .WithTags("Meta").WithSummary("Feature flags and demo credentials for the landing page");
    }
}
