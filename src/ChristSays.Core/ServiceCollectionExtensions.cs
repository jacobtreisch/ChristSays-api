using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ChristSays.Core.Account;
using ChristSays.Core.Ask;
using ChristSays.Core.Auth;
using ChristSays.Core.Bible;
using ChristSays.Core.Daily;
using ChristSays.Core.Data;
using ChristSays.Core.Email;
using ChristSays.Core.Jobs;
using ChristSays.Core.Prayers;
using ChristSays.Core.Saved;
using ChristSays.Core.Wall;

namespace ChristSays.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers everything the API uses. Settings come from configuration (environment variables in production).</summary>
    public static IServiceCollection AddChristSaysCore(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<DatabaseOptions>(config.GetSection("Database"));
        services.Configure<JwtOptions>(config.GetSection("Jwt"));
        services.Configure<GoogleAuthOptions>(config.GetSection("Google"));
        services.Configure<AppleAuthOptions>(config.GetSection("Apple"));
        services.Configure<EmailOptions>(config.GetSection("Email"));
        services.Configure<AppOptions>(config.GetSection("App"));
        services.Configure<BibleOptions>(config.GetSection("Bible"));
        services.Configure<AppVersionOptions>(config.GetSection("AppVersion"));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<Db>();
        services.AddHttpClient("oidc", http => http.Timeout = TimeSpan.FromSeconds(10));
        services.AddHttpClient("bible", http =>
        {
            http.Timeout = TimeSpan.FromMinutes(3);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ChristSays/1.0");
        });

        services.AddSingleton<IEmailSender>(sp =>
        {
            var o = sp.GetRequiredService<IOptions<EmailOptions>>();
            return string.IsNullOrWhiteSpace(o.Value.SmtpHost)
                ? new LogEmailSender(sp.GetRequiredService<ILogger<LogEmailSender>>())
                : new SmtpEmailSender(o, sp.GetRequiredService<ILogger<SmtpEmailSender>>());
        });

        services.AddSingleton<IExternalTokenValidator, ExternalTokenValidator>();
        services.AddScoped<TokenService>();
        services.AddScoped<AuthService>();
        services.AddScoped<AccountService>();
        services.AddScoped<BibleRepository>();
        services.AddScoped<BibleImporter>();
        services.AddScoped<DailyService>();
        services.AddScoped<AskService>();
        services.AddScoped<PrayerService>();
        services.AddScoped<SavedService>();
        services.AddScoped<WallService>();
        return services;
    }

    public static IServiceCollection AddChristSaysJobs(this IServiceCollection services)
    {
        services.AddHostedService<BibleImportJob>();
        return services;
    }
}
