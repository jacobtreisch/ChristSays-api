using ChristSays.Core.Wall;

namespace ChristSays.Api.Endpoints;

public sealed record CreateWallPostRequest(string? Body, bool Anonymous);
public sealed record ReportRequest(string? Reason);

internal static class WallEndpoints
{
    public static void MapWallEndpoints(this RouteGroupBuilder api)
    {
        var wall = api.MapGroup("/wall").RequireAuthorization();
        wall.MapGet("", (string? before, bool? mine, HttpContext http, WallService s, CancellationToken ct) =>
            s.ListAsync(http.User.UserId(), before, mine ?? false, ct));
        wall.MapPost("", (CreateWallPostRequest r, HttpContext http, WallService s, CancellationToken ct) =>
            s.CreateAsync(http.User.UserId(), r.Body, r.Anonymous, ct));
        wall.MapDelete("/{id:guid}", async (Guid id, HttpContext http, WallService s, CancellationToken ct) =>
        {
            await s.DeleteAsync(http.User.UserId(), id, ct);
            return Results.NoContent();
        });
        wall.MapPost("/{id:guid}/praying", (Guid id, HttpContext http, WallService s, CancellationToken ct) =>
            s.SetPrayingAsync(http.User.UserId(), id, true, ct));
        wall.MapDelete("/{id:guid}/praying", (Guid id, HttpContext http, WallService s, CancellationToken ct) =>
            s.SetPrayingAsync(http.User.UserId(), id, false, ct));
        wall.MapPost("/{id:guid}/report", async (Guid id, ReportRequest? r, HttpContext http, WallService s, CancellationToken ct) =>
        {
            await s.ReportAsync(http.User.UserId(), id, r?.Reason, ct);
            return Results.NoContent();
        });
        wall.MapPost("/{id:guid}/block", (Guid id, HttpContext http, WallService s, CancellationToken ct) =>
            s.BlockAuthorAsync(http.User.UserId(), id, ct));

        var blocks = api.MapGroup("/me/blocks").RequireAuthorization();
        blocks.MapGet("", (HttpContext http, WallService s, CancellationToken ct) => s.BlocksAsync(http.User.UserId(), ct));
        blocks.MapDelete("/{id:guid}", async (Guid id, HttpContext http, WallService s, CancellationToken ct) =>
        {
            await s.UnblockAsync(http.User.UserId(), id, ct);
            return Results.NoContent();
        });
    }
}
