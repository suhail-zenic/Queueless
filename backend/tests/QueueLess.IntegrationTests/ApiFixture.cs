using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace QueueLess.IntegrationTests;

/// <summary>
/// One real Postgres (in Docker) and one API host shared by every test. Using real Postgres
/// matters here: tenant filters, the GiST no-overlap constraint and SKIP LOCKED can't be faked.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string DemoSlug = "glow-studio";
    public const string OwnerEmail = "demo@queueless.app";
    public const string StaffEmail = "leo@queueless.app";
    public const string Password = "Demo1234!";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private WebApplicationFactory<Program>? _factory;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:Postgres", _db.GetConnectionString());
            b.UseSetting("Jwt:SigningKey", "integration-tests-signing-key-0123456789abcdef");
            b.UseSetting("Demo:Seed", "true");
            b.UseSetting("RateLimiting:PermitsPerMinute", "10000");
        });
        _ = _factory.Server; // start the host: migrates and seeds the database
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        await _db.DisposeAsync();
    }

    /// <summary>A fresh client with its own cookie jar (one browser).</summary>
    public HttpClient Client() => _factory!.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = true,
    });

    /// <summary>A client that ignores cookies, for tests that set the Cookie header themselves.</summary>
    public HttpClient RawClient() => _factory!.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    public async Task<HttpClient> SignedInClient(string email, string password = Password)
    {
        var client = Client();
        var session = await client.PostJson("/api/auth/login", new { email, password });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        return client;
    }

    public async Task<(HttpClient Client, JsonElement User)> RegisterBusiness(string name)
    {
        var client = Client();
        var session = await client.PostJson("/api/auth/register", new
        {
            businessName = name,
            ownerName = "Test Owner",
            email = $"{Guid.NewGuid():N}@example.com",
            password = "Sup3r-secret!",
            timeZoneId = "Europe/London",
            currency = "GBP",
        });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        return (client, session.GetProperty("user"));
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}

public static class HttpTestExtensions
{
    public static async Task<JsonElement> GetJson(this HttpClient client, string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.GetAsync(url);
        return await Read(response, expected);
    }

    public static async Task<JsonElement> PostJson(this HttpClient client, string url, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.PostAsJsonAsync(url, body);
        return await Read(response, expected);
    }

    public static async Task<JsonElement> Read(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected} but got {(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }
}
