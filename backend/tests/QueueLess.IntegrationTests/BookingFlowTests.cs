using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace QueueLess.IntegrationTests;

[Collection(ApiCollection.Name)]
public class BookingFlowTests(ApiFixture api)
{
    private const string Business = $"/api/public/businesses/{ApiFixture.DemoSlug}";

    private static string Id(JsonElement list, string name) =>
        list.EnumerateArray().First(x => x.GetProperty("name").GetString()!.StartsWith(name)).GetProperty("id").GetString()!;

    /// <summary>Finds an open slot for one staff member, starting a few days out.</summary>
    private static async Task<string> OpenSlot(HttpClient client, string serviceId, string staffId, int startInDays = 3)
    {
        for (var day = startInDays; day < startInDays + 21; day++)
        {
            var date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(day)).ToString("yyyy-MM-dd");
            var availability = await client.GetJson($"{Business}/availability?serviceId={serviceId}&staffId={staffId}&date={date}");
            var slots = availability.GetProperty("slots");
            if (slots.GetArrayLength() > 0) return slots[slots.GetArrayLength() / 2].GetProperty("startsAt").GetString()!;
        }
        throw new InvalidOperationException("No open slot found.");
    }

    [Fact]
    public async Task Concurrent_requests_for_the_same_slot_produce_exactly_one_booking()
    {
        var client = api.Client();
        var business = await client.GetJson(Business);
        var service = Id(business.GetProperty("services"), "Gel Manicure");
        var staff = Id(business.GetProperty("staff"), "Aisha");
        var startsAt = await OpenSlot(client, service, staff);

        var attempts = Enumerable.Range(0, 10).Select(i => client.PostAsJsonAsync($"{Business}/bookings", new
        {
            serviceId = service, staffId = staff, startsAt,
            customerName = $"Racer {i}", customerEmail = $"racer{i}@example.com",
        }));
        var responses = await Task.WhenAll(attempts);

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
    }

    [Fact]
    public async Task Customer_can_view_and_cancel_with_the_signed_link_only()
    {
        var client = api.Client();
        var business = await client.GetJson(Business);
        var service = Id(business.GetProperty("services"), "Men's Cut");
        var staff = Id(business.GetProperty("staff"), "Leo");
        var startsAt = await OpenSlot(client, service, staff, startInDays: 4);

        var created = await client.PostJson($"{Business}/bookings", new { serviceId = service, staffId = staff, startsAt, customerName = "Sam", customerEmail = "sam@example.com" });
        var reference = created.GetProperty("reference").GetString();
        var token = created.GetProperty("manageToken").GetString();
        Assert.Equal("Confirmed", created.GetProperty("status").GetString());

        await client.GetJson($"/api/public/bookings/{reference}?token=forged-token-value", HttpStatusCode.NotFound);

        var managed = await client.GetJson($"/api/public/bookings/{reference}?token={token}");
        Assert.True(managed.GetProperty("canCancel").GetBoolean());

        await client.PostJson($"/api/public/bookings/{reference}/cancel", new { token, reason = "Change of plans" }, HttpStatusCode.NoContent);
        await client.PostJson($"/api/public/bookings/{reference}/cancel", new { token }, HttpStatusCode.Conflict);

        // The freed slot can be booked again.
        await client.PostJson($"{Business}/bookings", new { serviceId = service, staffId = staff, startsAt, customerName = "Kim", customerEmail = "kim@example.com" });
    }

    [Fact]
    public async Task Prepaid_service_holds_the_slot_until_payment_then_confirms_and_queues_emails()
    {
        var client = api.Client();
        var business = await client.GetJson(Business);
        var service = Id(business.GetProperty("services"), "Full Colour");
        var staff = Id(business.GetProperty("staff"), "Maya");
        var startsAt = await OpenSlot(client, service, staff, startInDays: 5);

        var created = await client.PostJson($"{Business}/bookings", new { serviceId = service, staffId = staff, startsAt, customerName = "Pat", customerEmail = "pat.prepaid@example.com" });
        var reference = created.GetProperty("reference").GetString();
        var token = created.GetProperty("manageToken").GetString();
        Assert.Equal("PendingPayment", created.GetProperty("status").GetString());
        Assert.Contains("payment=pending", created.GetProperty("checkoutUrl").GetString());

        // Held while awaiting payment: nobody else can take it.
        await client.PostJson($"{Business}/bookings", new { serviceId = service, staffId = staff, startsAt, customerName = "Other", customerEmail = "o@example.com" }, HttpStatusCode.Conflict);

        await client.PostJson($"/api/public/bookings/{reference}/simulate-payment", new { token }, HttpStatusCode.NoContent);
        var managed = await client.GetJson($"/api/public/bookings/{reference}?token={token}");
        Assert.Equal("Confirmed", managed.GetProperty("status").GetString());
        Assert.Equal("Paid", managed.GetProperty("paymentStatus").GetString());

        var owner = await api.SignedInClient(ApiFixture.OwnerEmail);
        var notifications = await owner.GetJson("/api/notifications");
        var types = notifications.EnumerateArray()
            .Where(n => n.GetProperty("recipient").GetString() == "pat.prepaid@example.com")
            .Select(n => n.GetProperty("type").GetString())
            .ToList();
        Assert.Contains("BookingConfirmed", types);
        Assert.Contains("BookingReminder", types);
    }

    [Fact]
    public async Task Invalid_booking_requests_return_field_errors()
    {
        var client = api.Client();
        var business = await client.GetJson(Business);
        var service = Id(business.GetProperty("services"), "Men's Cut");

        var problem = await client.PostJson($"{Business}/bookings",
            new { serviceId = service, startsAt = DateTime.UtcNow.AddDays(2), customerName = "", customerEmail = "not-an-email" },
            HttpStatusCode.BadRequest);

        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty("customerName", out _));
        Assert.True(errors.TryGetProperty("customerEmail", out _));
    }

    [Fact]
    public async Task Times_that_are_not_offered_are_rejected()
    {
        var client = api.Client();
        var business = await client.GetJson(Business);
        var service = Id(business.GetProperty("services"), "Men's Cut");
        var threeAm = DateTime.UtcNow.Date.AddDays(3).AddHours(8).AddMinutes(7); // 03:07 in New York, closed and off-grid

        var response = await client.PostAsJsonAsync($"{Business}/bookings", new { serviceId = service, startsAt = threeAm, customerName = "Night Owl", customerEmail = "owl@example.com" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
