using ChristSays.Core.Bible;
using ChristSays.Core.Wall;

namespace ChristSays.Api.Endpoints;

internal static class AdminEndpoints
{
    public static void MapAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin").RequireAuthorization("admin");
        // Loads (or reloads) the Bible text now. It normally loads by itself at first start.
        admin.MapPost("/bible/import", (BibleImporter importer, CancellationToken ct) => importer.ImportAsync(ct));

        // Prayer wall reports. Apple expects reports to be looked at within a day.
        admin.MapGet("/wall/reports", (WallService s, CancellationToken ct) => s.ReportedAsync(ct));
        admin.MapPost("/wall/{id:guid}/keep", async (Guid id, WallService s, CancellationToken ct) =>
        {
            await s.ReviewAsync(id, keep: true, ct);
            return Results.NoContent();
        });
        admin.MapPost("/wall/{id:guid}/remove", async (Guid id, WallService s, CancellationToken ct) =>
        {
            await s.ReviewAsync(id, keep: false, ct);
            return Results.NoContent();
        });
    }
}
