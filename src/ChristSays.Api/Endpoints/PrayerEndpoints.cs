using ChristSays.Core.Prayers;

namespace ChristSays.Api.Endpoints;

public sealed record CreatePrayerRequest(string? Title, string? Details, string? Category, int? VerseId);
public sealed record UpdatePrayerRequest(string? Title, string? Details, string? Category);
public sealed record AnsweredRequest(bool Answered, string? Note);
public sealed record PrayedRequest(string? Date);

internal static class PrayerEndpoints
{
    public static void MapPrayerEndpoints(this RouteGroupBuilder api)
    {
        var prayers = api.MapGroup("/prayers").RequireAuthorization();
        prayers.MapGet("", (string? status, HttpContext http, PrayerService s, CancellationToken ct) => s.ListAsync(http.User.UserId(), status, ct));
        prayers.MapGet("/{id:guid}", (Guid id, HttpContext http, PrayerService s, CancellationToken ct) => s.GetAsync(http.User.UserId(), id, ct));
        prayers.MapPost("", (CreatePrayerRequest r, HttpContext http, PrayerService s, CancellationToken ct) =>
            s.CreateAsync(http.User.UserId(), r.Title, r.Details, r.Category, r.VerseId, ct));
        prayers.MapPatch("/{id:guid}", (Guid id, UpdatePrayerRequest r, HttpContext http, PrayerService s, CancellationToken ct) =>
            s.UpdateAsync(http.User.UserId(), id, r.Title, r.Details, r.Category, ct));
        prayers.MapPost("/{id:guid}/answered", (Guid id, AnsweredRequest r, HttpContext http, PrayerService s, CancellationToken ct) =>
            s.SetAnsweredAsync(http.User.UserId(), id, r.Answered, r.Note, ct));
        prayers.MapPost("/{id:guid}/prayed", (Guid id, PrayedRequest? r, HttpContext http, PrayerService s, CancellationToken ct) =>
            s.PrayedAsync(http.User.UserId(), id, r?.Date, ct));
        prayers.MapDelete("/{id:guid}", async (Guid id, HttpContext http, PrayerService s, CancellationToken ct) =>
        {
            await s.DeleteAsync(http.User.UserId(), id, ct);
            return Results.NoContent();
        });
    }
}
