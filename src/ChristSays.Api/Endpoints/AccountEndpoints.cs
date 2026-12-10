using ChristSays.Core.Account;
using ChristSays.Core.Auth;
using ChristSays.Core.Prayers;

namespace ChristSays.Api.Endpoints;

public sealed record UpdateMeRequest(string? DisplayName, bool? Onboarded);
public sealed record CheckInRequest(string? Date);

internal static class AccountEndpoints
{
    public static void MapAccountEndpoints(this RouteGroupBuilder api)
    {
        var me = api.MapGroup("/me").RequireAuthorization();
        me.MapGet("", (HttpContext http, AuthService auth, CancellationToken ct) => auth.GetUserAsync(http.User.UserId(), ct));
        me.MapPatch("", async (UpdateMeRequest r, HttpContext http, AuthService auth, AccountService account, CancellationToken ct) =>
        {
            var id = http.User.UserId();
            await account.UpdateProfileAsync(id, r.DisplayName, r.Onboarded, ct);
            return await auth.GetUserAsync(id, ct);
        });
        me.MapDelete("", async (HttpContext http, AccountService account, CancellationToken ct) =>
        {
            await account.DeleteAsync(http.User.UserId(), ct);
            return Results.NoContent();
        });

        // Streaks count days with a prayer. "date" is the phone's local date, so the streak follows the person's own day.
        me.MapGet("/stats", (string? date, HttpContext http, PrayerService s, CancellationToken ct) => s.StatsAsync(http.User.UserId(), date, ct));
        me.MapPost("/checkin", (CheckInRequest? r, HttpContext http, PrayerService s, CancellationToken ct) => s.CheckInAsync(http.User.UserId(), r?.Date, ct));
    }
}
