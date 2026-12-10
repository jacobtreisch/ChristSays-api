using ChristSays.Core.Bible;

namespace ChristSays.Api.Endpoints;

internal static class AdminEndpoints
{
    public static void MapAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin").RequireAuthorization("admin");
        // Loads (or reloads) the Bible text now. It normally loads by itself at first start.
        admin.MapPost("/bible/import", (BibleImporter importer, CancellationToken ct) => importer.ImportAsync(ct));
    }
}
