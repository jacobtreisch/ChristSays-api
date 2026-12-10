using ChristSays.Core.Saved;

namespace ChristSays.Api.Endpoints;

public sealed record SaveVerseRequest(int? EndVerseId, string? Note);

internal static class SavedEndpoints
{
    public static void MapSavedEndpoints(this RouteGroupBuilder api)
    {
        var saved = api.MapGroup("/saved").RequireAuthorization();
        saved.MapGet("", (HttpContext http, SavedService s, CancellationToken ct) => s.ListAsync(http.User.UserId(), ct));
        saved.MapGet("/ids", (HttpContext http, SavedService s, CancellationToken ct) => s.SavedIdsAsync(http.User.UserId(), ct));
        saved.MapPut("/{verseId:int}", async (int verseId, SaveVerseRequest? r, HttpContext http, SavedService s, CancellationToken ct) =>
        {
            await s.SaveAsync(http.User.UserId(), verseId, r?.EndVerseId, r?.Note, ct);
            return Results.NoContent();
        });
        saved.MapDelete("/{verseId:int}", async (int verseId, HttpContext http, SavedService s, CancellationToken ct) =>
        {
            await s.RemoveAsync(http.User.UserId(), verseId, ct);
            return Results.NoContent();
        });
    }
}
