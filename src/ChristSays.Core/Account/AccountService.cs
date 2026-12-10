using Dapper;
using ChristSays.Core.Common;
using ChristSays.Core.Data;

namespace ChristSays.Core.Account;

public sealed class AccountService(Db db)
{
    public async Task UpdateProfileAsync(Guid userId, string? displayName, bool? onboarded, CancellationToken ct)
    {
        if (displayName is not null)
        {
            displayName = displayName.Trim();
            if (displayName.Length is 0 or > 100) throw AppException.BadRequest("bad_name", "Names need 1 to 100 characters.");
        }
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("""
            UPDATE Users
               SET DisplayName = COALESCE(@displayName, DisplayName),
                   OnboardedAt = CASE WHEN @onboarded IS TRUE AND OnboardedAt IS NULL THEN now()
                                      WHEN @onboarded IS FALSE THEN NULL ELSE OnboardedAt END
             WHERE UserId = @userId
            """, new { userId, displayName, onboarded });
    }

    /// <summary>Deletes the account and everything in it: prayers, streak days, saved verses, sign-ins.</summary>
    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("DELETE FROM Users WHERE UserId = @userId", new { userId });
    }
}
