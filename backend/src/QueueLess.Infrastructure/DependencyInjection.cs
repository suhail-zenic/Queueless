using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using QueueLess.Application.Abstractions;
using QueueLess.Infrastructure.Background;
using QueueLess.Infrastructure.Identity;
using QueueLess.Infrastructure.Payments;
using QueueLess.Infrastructure.Persistence;

namespace QueueLess.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

        var connectionString = NormalizeConnectionString(config.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured."));
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        services.AddOptions<JwtOptions>().Bind(config.GetSection("Jwt"))
            .Validate(o => o.SigningKey.Length >= 32, "Jwt:SigningKey must be at least 32 characters.")
            .ValidateOnStart();
        services.Configure<AppOptions>(config.GetSection("App"));
        // On Render the public address is only known at runtime; it's injected as RENDER_EXTERNAL_URL.
        if (string.IsNullOrEmpty(config["App:PublicUrl"]) && config["RENDER_EXTERNAL_URL"] is { Length: > 0 } renderUrl)
            services.PostConfigure<AppOptions>(o => o.PublicUrl = renderUrl);
        services.Configure<StripeOptions>(config.GetSection("Stripe"));
        services.Configure<SmtpOptions>(config.GetSection("Smtp"));

        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddSingleton<IBookingLinkSigner, BookingLinkSigner>();
        services.AddSingleton<IAppUrls, AppUrls>();
        services.AddSingleton<StripeWebhookVerifier>();

        if (!string.IsNullOrWhiteSpace(config["Stripe:SecretKey"])) services.AddSingleton<IPaymentGateway, StripePaymentGateway>();
        else services.AddSingleton<IPaymentGateway, SimulatedPaymentGateway>();

        if (!string.IsNullOrWhiteSpace(config["Smtp:Host"])) services.AddSingleton<IEmailSender, SmtpEmailSender>();
        else services.AddSingleton<IEmailSender, LoggingEmailSender>();

        services.AddHostedService<OutboxProcessor>();
        services.AddHostedService<BookingExpiryWorker>();
        return services;
    }

    /// <summary>Applies migrations, then seeds the demo business if it isn't there.</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, bool seedDemo, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Database");

        await db.Database.MigrateAsync(ct);
        if (seedDemo)
        {
            await DemoSeeder.SeedAsync(db, scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime, ct);
            logger.LogInformation("Demo business ready at /book/{Slug}", DemoSeeder.Slug);
        }
    }

    /// <summary>Accepts postgres:// URLs (the format Render and Neon provide) as well as key=value strings.</summary>
    internal static string NormalizeConnectionString(string value)
    {
        if (!value.StartsWith("postgres://", StringComparison.Ordinal) && !value.StartsWith("postgresql://", StringComparison.Ordinal))
            return value;

        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
            // Prefer: TLS whenever the server offers it (Neon, Render external URLs), plain on private networks.
            SslMode = uri.Query.Contains("sslmode=require", StringComparison.OrdinalIgnoreCase) ? SslMode.Require : SslMode.Prefer,
        };
        return builder.ConnectionString;
    }
}
