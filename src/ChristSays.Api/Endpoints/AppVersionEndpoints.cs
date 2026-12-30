using Microsoft.Extensions.Options;
using ChristSays.Core;
using ChristSays.Core.AppVersions;

namespace ChristSays.Api.Endpoints;

internal static class AppVersionEndpoints
{
    public static void MapAppVersionEndpoints(this RouteGroupBuilder api)
    {
        // GET /app-version
        // { ios: { latestVersion, minimumVersion, storeUrl }, android: { ... } }, from the App__Latest*/Minimum*/
        // *StoreUrl settings in Coolify. No sign-in, since the "Please update" screen has to show before sign-in too.
        // Any value left unset comes back null, and the app then shows no prompt for it.
        api.MapGet("/app-version", (HttpContext http, IOptions<AppOptions> app) =>
        {
            // Short, so a changed setting reaches phones within minutes of a restart.
            http.Response.Headers.CacheControl = "public, max-age=300";
            return AppVersionInfo.From(app.Value);
        }).RequireRateLimiting("public");
    }
}
