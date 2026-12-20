using Microsoft.Extensions.Options;
using QueueLess.Application.Abstractions;
using Stripe;
using Stripe.Checkout;

namespace QueueLess.Infrastructure.Payments;

public sealed class StripeOptions
{
    public string? SecretKey { get; set; }
    public string? WebhookSecret { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(SecretKey);
}

/// <summary>Hosted Stripe Checkout. Confirmation arrives on the webhook, never from the redirect URL.</summary>
internal sealed class StripePaymentGateway(IOptions<StripeOptions> options) : IPaymentGateway
{
    private readonly StripeClient _client = new(options.Value.SecretKey);

    public bool IsSimulated => false;

    public async Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest r, CancellationToken cancellationToken)
    {
        var session = await new SessionService(_client).CreateAsync(new SessionCreateOptions
        {
            Mode = "payment",
            CustomerEmail = r.CustomerEmail,
            ClientReferenceId = r.Booking.Reference,
            SuccessUrl = r.SuccessUrl,
            CancelUrl = r.CancelUrl,
            ExpiresAt = r.ExpiresAt,
            Metadata = new Dictionary<string, string> { ["booking_id"] = r.Booking.Id.ToString() },
            LineItems =
            [
                new SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = r.Booking.Currency.ToLowerInvariant(),
                        UnitAmountDecimal = r.Booking.Price * 100,
                        ProductData = new SessionLineItemPriceDataProductDataOptions { Name = $"{r.ServiceName} · {r.BusinessName}" },
                    },
                },
            ],
        }, cancellationToken: cancellationToken);

        return new CheckoutSession(session.Id, session.Url);
    }
}

/// <summary>
/// Used when no Stripe key is configured (local development and the public demo). The customer is
/// sent back to their booking page, which shows a test "Pay" button that calls the simulate endpoint.
/// </summary>
internal sealed class SimulatedPaymentGateway : IPaymentGateway
{
    public bool IsSimulated => true;

    public Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest r, CancellationToken cancellationToken) =>
        Task.FromResult(new CheckoutSession($"sim_{Guid.NewGuid():N}", r.SuccessUrl.Replace("payment=success", "payment=pending")));
}

/// <summary>Verifies Stripe webhook signatures.</summary>
public sealed class StripeWebhookVerifier(IOptions<StripeOptions> options)
{
    /// <returns>The checkout session id if this is a completed-checkout event; otherwise null.</returns>
    public string? CompletedSessionId(string json, string signature)
    {
        var stripeEvent = EventUtility.ConstructEvent(json, signature, options.Value.WebhookSecret, throwOnApiVersionMismatch: false);
        return stripeEvent.Type == "checkout.session.completed" && stripeEvent.Data.Object is Session session ? session.Id : null;
    }
}
