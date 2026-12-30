using Microsoft.Extensions.Options;
using ChristSays.Core;
using ChristSays.Core.AppVersion;

namespace ChristSays.Api.Endpoints;

/// <summary>The update prompt: which app versions are current. No account needed, since it's checked before sign-in.</summary>
internal static class AppVersionEndpoints
{
    public static void MapAppVersionEndpoints(this RouteGroupBuilder api)
    {
        // Set by AppVersion__* env vars in Coolify: change them and restart the API, no new app build needed.
        api.MapGet("/app-version", (string? platform, IOptions<AppVersionOptions> options, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return AppVersionService.For(options.Value, platform);
        }).RequireRateLimiting("public");
    }
}
