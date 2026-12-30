using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ChristSays.Api.Endpoints;
using ChristSays.Api.Telemetry;
using ChristSays.Core;
using ChristSays.Core.Auth;
using ChristSays.Core.Common;
using ChristSays.Core.Data;
using Scalar.AspNetCore;

// Used by the Dockerfile HEALTHCHECK (the runtime image has no curl).
if (args.Contains("--healthcheck"))
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try { return (await http.GetAsync("http://localhost:8080/health")).IsSuccessStatusCode ? 0 : 1; }
    catch { return 1; }
}

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Errors and logs to PostHog. Does nothing without PostHog__ApiKey.
builder.AddPostHogTelemetry();

builder.Services.AddChristSaysCore(config);
if (!args.Contains("--migrate-only")) builder.Services.AddChristSaysJobs();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never;
});

var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = string.IsNullOrEmpty(jwt.SigningKey) ? null : TokenService.SigningKey(jwt),
        ValidateIssuerSigningKey = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "sub",
        RoleClaimType = "role",
    };
});
builder.Services.AddAuthorizationBuilder().AddPolicy("admin", p => p.RequireRole("admin"));

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Sign-in endpoints get a tight per-IP limit so passwords and reset codes can't be guessed quickly.
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
    // The daily saying, Ask and the reader are open without an account, so they get a looser per-IP limit.
    o.AddPolicy("public", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Coolify puts a proxy in front of the container.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

if (string.IsNullOrEmpty(jwt.SigningKey) || jwt.SigningKey.Length < 32)
    throw new InvalidOperationException("Set Jwt__SigningKey to a random secret of at least 32 characters.");
if (string.IsNullOrEmpty(config.GetConnectionString("ChristSays")))
    throw new InvalidOperationException("Set ConnectionStrings__ChristSays to the Postgres connection string.");

// Database setup. The Bible text loads in the background afterwards (see BibleImportJob).
var dbOptions = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
if (dbOptions.RunMigrations || args.Contains("--migrate-only"))
    Migrator.Run(config.GetConnectionString("ChristSays")!, app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Migrations"));
if (args.Contains("--migrate-only")) return 0;

app.UseForwardedHeaders();
app.UseExceptionHandler(e => e.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    if (ex is AppException ae)
    {
        ctx.Response.StatusCode = ae.Status;
        await ctx.Response.WriteAsJsonAsync(new { error = ae.Code, message = ae.Message });
        return;
    }
    if (ex is BadHttpRequestException bad)
    {
        ctx.Response.StatusCode = bad.StatusCode;
        await ctx.Response.WriteAsJsonAsync(new { error = "bad_request", message = "That request wasn't valid." });
        return;
    }
    ctx.Response.StatusCode = 500;
    await ctx.Response.WriteAsJsonAsync(new { error = "server_error", message = "Something went wrong. Try again." });
}));
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (config.GetValue("App:EnableDocs", app.Environment.IsDevelopment()))
{
    app.MapOpenApi();
    app.MapScalarApiReference("/docs");
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
var api = app.MapGroup("/api/v1");
// Expected errors (bad input, wrong password, not found) go back as { error, message } without an error log entry.
api.AddEndpointFilter(async (ctx, next) =>
{
    try { return await next(ctx); }
    catch (AppException ae) { return Results.Json(new { error = ae.Code, message = ae.Message }, statusCode: ae.Status); }
});
api.MapAuthEndpoints();
api.MapAccountEndpoints();
api.MapContentEndpoints();
api.MapPrayerEndpoints();
api.MapSavedEndpoints();
api.MapWallEndpoints();
api.MapAppVersionEndpoints();
api.MapAdminEndpoints();

await app.RunAsync();
return 0;

public partial class Program;
