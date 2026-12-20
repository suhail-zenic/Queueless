using System.Net;
using System.Net.Http.Json;

namespace QueueLess.IntegrationTests;

[Collection(ApiCollection.Name)]
public class SecurityTests(ApiFixture api)
{
    [Fact]
    public async Task Back_office_requires_a_signed_in_user()
    {
        var response = await api.Client().GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        await api.Client().PostJson("/api/auth/login", new { email = ApiFixture.OwnerEmail, password = "nope-nope" }, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Businesses_never_see_each_others_data()
    {
        var demo = await api.SignedInClient(ApiFixture.OwnerEmail);
        var demoServices = await demo.GetJson("/api/services");
        var demoServiceId = demoServices[0].GetProperty("id").GetString();
        Assert.True((await demo.GetJson("/api/bookings")).GetProperty("total").GetInt32() > 0);

        var (other, user) = await api.RegisterBusiness("Corner Barbers");
        Assert.Equal("corner-barbers", user.GetProperty("businessSlug").GetString());

        var otherServices = await other.GetJson("/api/services");
        Assert.Equal(["Consultation"], otherServices.EnumerateArray().Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(0, (await other.GetJson("/api/bookings")).GetProperty("total").GetInt32());
        Assert.Empty((await other.GetJson("/api/notifications")).EnumerateArray());

        // Guessing another tenant's id behaves exactly like a missing record.
        var hijack = await other.PutAsJsonAsync($"/api/services/{demoServiceId}", new
        {
            name = "Hijacked", durationMinutes = 30, bufferMinutes = 0, price = 1, color = "#000000",
            isActive = true, requiresPrepayment = false, staffIds = Array.Empty<Guid>(),
        });
        Assert.Equal(HttpStatusCode.NotFound, hijack.StatusCode);
        Assert.DoesNotContain("Hijacked", (await demo.GetJson("/api/services")).ToString());
    }

    [Fact]
    public async Task Staff_see_only_their_own_bookings_and_cannot_change_setup()
    {
        var leo = await api.SignedInClient(ApiFixture.StaffEmail);
        var me = await leo.GetJson("/api/auth/me");
        Assert.Equal("Staff", me.GetProperty("role").GetString());
        var leoStaffId = me.GetProperty("staffMemberId").GetString();

        var bookings = await leo.GetJson("/api/bookings?pageSize=200");
        Assert.True(bookings.GetProperty("total").GetInt32() > 0);
        Assert.All(bookings.GetProperty("items").EnumerateArray(), b => Assert.Equal(leoStaffId, b.GetProperty("staffMemberId").GetString()));

        var create = await leo.PostAsJsonAsync("/api/services", new
        {
            name = "Sneaky", durationMinutes = 30, bufferMinutes = 0, price = 1, color = "#000000",
            isActive = true, requiresPrepayment = false, staffIds = Array.Empty<Guid>(),
        });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Refresh_cookie_is_http_only_and_scoped_to_the_auth_routes()
    {
        var login = await api.RawClient().PostAsJsonAsync("/api/auth/login", new { email = ApiFixture.OwnerEmail, password = ApiFixture.Password });
        var header = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ql_refresh="));

        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", header, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refresh_tokens_rotate_and_reuse_revokes_the_whole_session()
    {
        var client = api.RawClient();
        var stolen = RefreshCookie(await client.PostAsJsonAsync("/api/auth/login", new { email = ApiFixture.OwnerEmail, password = ApiFixture.Password }));

        var refreshed = await Refresh(client, stolen);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var rotated = RefreshCookie(refreshed);
        Assert.NotEqual(stolen, rotated);

        // An attacker replays the old refresh token...
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, stolen)).StatusCode);

        // ...which also revokes the legitimate session that descended from it.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, rotated)).StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var client = api.RawClient();
        var cookie = RefreshCookie(await client.PostAsJsonAsync("/api/auth/login", new { email = ApiFixture.OwnerEmail, password = ApiFixture.Password }));

        var logout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logout.Headers.Add("Cookie", $"ql_refresh={cookie}");
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(logout)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, cookie)).StatusCode);
    }

    private static Task<HttpResponseMessage> Refresh(HttpClient client, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", $"ql_refresh={cookie}");
        return client.SendAsync(request);
    }

    private static string RefreshCookie(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var header = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ql_refresh="));
        return header["ql_refresh=".Length..header.IndexOf(';')];
    }
}
