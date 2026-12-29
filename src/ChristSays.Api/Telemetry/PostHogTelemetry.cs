using System.Text.Json;
using System.Text.RegularExpressions;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using PostHog;
using PostHog.Api;
using PostHog.Config;

namespace ChristSays.Api.Telemetry;

/// <summary>
/// Sends errors and logs to PostHog. One PostHog project is shared by several apps, so everything carries
/// app = "christsays". With no PostHog__ApiKey this adds nothing: no client, no exporter, no network calls.
///
/// Errors: every log entry at Error or above that carries an exception becomes a PostHog exception, with the
/// HTTP method and route pattern when it happened in a request, and the signed-in user's id (nothing else about them).
/// Logs: Information and above go to PostHog Logs over OTLP, except the email sender's, which can hold addresses
/// and sign-in codes. Email addresses are masked in anything sent as an exception.
/// </summary>
public static class PostHogTelemetry
{
    public const string App = "christsays";
    public const string ServiceName = "christsays-api";

    public static WebApplicationBuilder AddPostHogTelemetry(this WebApplicationBuilder builder)
    {
        var key = builder.Configuration["PostHog:ApiKey"]?.Trim();
        if (string.IsNullOrEmpty(key)) return builder;
        var host = (builder.Configuration["PostHog:Host"]?.Trim() is { Length: > 0 } h ? h : "https://us.i.posthog.com").TrimEnd('/');

        // Errors, through the PostHog .NET SDK.
        builder.Services.AddPostHog();
        builder.Services.Configure<PostHogOptions>(o =>
        {
            o.ProjectToken = key;
            o.HostUrl = new Uri(host);
            o.SuperProperties = new Dictionary<string, object> { ["app"] = App, ["service"] = ServiceName };
            o.CaptureUnhandledExceptions = true;
            o.BeforeSend = MaskEmails;
        });
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<ILoggerProvider, PostHogExceptionLoggerProvider>();

        // Logs, through OpenTelemetry to PostHog Logs.
        builder.Logging.AddOpenTelemetry(o =>
        {
            o.IncludeFormattedMessage = true;
            o.IncludeScopes = false;
            o.SetResourceBuilder(ResourceBuilder.CreateEmpty()
                .AddService(ServiceName)
                .AddAttributes(new[] { new KeyValuePair<string, object>("app", App) }));
            o.AddOtlpExporter(e =>
            {
                e.Endpoint = new Uri($"{host}/i/v1/logs");
                e.Protocol = OtlpExportProtocol.HttpProtobuf;
                e.Headers = $"Authorization=Bearer {key}";
            });
        });
        builder.Logging.AddFilter<OpenTelemetryLoggerProvider>("ChristSays.Core.Email", LogLevel.None);
        builder.Logging.AddFilter<OpenTelemetryLoggerProvider>("PostHog", LogLevel.Warning);
        return builder;
    }

    private static readonly Regex Email = new(@"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Replaces anything that looks like an email address in an outgoing event with "[email]".</summary>
    internal static CapturedEvent MaskEmails(CapturedEvent e)
    {
        if (e.Properties is null) return e;
        foreach (var key in e.Properties.Keys.ToList())
        {
            var value = e.Properties[key];
            switch (value)
            {
                case null:
                    continue;
                case string s:
                    if (Email.IsMatch(s)) e.Properties[key] = Email.Replace(s, "[email]");
                    continue;
                case bool or int or long or double or float or decimal or Guid or DateTime or DateTimeOffset:
                    continue;
            }
            string json;
            try { json = JsonSerializer.Serialize(value); }
            catch { continue; }
            if (!Email.IsMatch(json)) continue;
            // An address has no quotes or backslashes, so the JSON stays valid after the swap.
            using var doc = JsonDocument.Parse(Email.Replace(json, "[email]"));
            e.Properties[key] = doc.RootElement.Clone();
        }
        return e;
    }
}

/// <summary>Turns error log entries that carry an exception into PostHog exceptions.</summary>
internal sealed class PostHogExceptionLoggerProvider(IServiceProvider services) : ILoggerProvider
{
    // The PostHog client itself logs through ILogger, so it's resolved on first use (not in the constructor,
    // which would be a dependency loop) and its own entries are skipped.
    [ThreadStatic] private static bool capturing;
    private const string ServerDistinctId = "christsays-api";

    public ILogger CreateLogger(string categoryName) => new ExceptionLogger(categoryName, this);

    public void Dispose() { }

    private void Capture(string category, Exception exception)
    {
        if (capturing) return;
        capturing = true;
        try
        {
            var client = services.GetService<IPostHogClient>();
            if (client is null) return;

            var props = new Dictionary<string, object> { ["log_category"] = category };
            var distinctId = ServerDistinctId;
            var http = services.GetService<IHttpContextAccessor>()?.HttpContext;
            if (http is not null)
            {
                props["$request_method"] = http.Request.Method;
                // The route pattern (e.g. /api/v1/prayers/{id}) or the path; never the query, where Ask's search text goes.
                props["route"] = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value ?? "";
                if (Guid.TryParse(http.User.FindFirst("sub")?.Value, out var userId)) distinctId = userId.ToString();
            }
            // Server errors without a signed-in user shouldn't make a person in PostHog.
            if (distinctId == ServerDistinctId) props["$process_person_profile"] = false;

            client.CaptureException(exception, distinctId, props);
        }
        catch
        {
            // Error reporting must never cause an error of its own.
        }
        finally
        {
            capturing = false;
        }
    }

    private sealed class ExceptionLogger(string category, PostHogExceptionLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is null || logLevel < LogLevel.Error || category.StartsWith("PostHog", StringComparison.Ordinal)) return;
            owner.Capture(category, exception);
        }
    }
}
