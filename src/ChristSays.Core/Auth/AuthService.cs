using System.Net.Mail;
using Dapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ChristSays.Core.Common;
using ChristSays.Core.Data;
using ChristSays.Core.Email;

namespace ChristSays.Core.Auth;

public sealed record UserDto(Guid UserId, string? Email, bool EmailVerified, string DisplayName, bool Onboarded, bool HasPassword, IReadOnlyList<string> LinkedProviders);

public sealed record AuthResult(AuthTokens Tokens, UserDto User, bool IsNewUser);

public sealed class AuthService(
    Db db,
    TokenService tokens,
    IExternalTokenValidator external,
    IEmailSender email,
    IOptions<AppOptions> app,
    ILogger<AuthService> logger)
{
    private const byte PurposeVerify = 1;
    private const byte PurposeReset = 2;
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object HashUser = new();

    public const int MinPasswordLength = 8;

    public async Task<AuthResult> RegisterAsync(string rawEmail, string password, string? displayName, CancellationToken ct)
    {
        var (emailAddr, normalized) = ParseEmail(rawEmail);
        ValidatePassword(password);
        var name = CleanName(displayName) ?? emailAddr.Split('@')[0];

        await using var conn = await db.OpenAsync(ct);
        if (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*)::int FROM Users WHERE EmailNormalized = @normalized::citext", new { normalized }) > 0)
            throw AppException.Conflict("email_taken", "An account with that email already exists. Try signing in.");

        var userId = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO Users (UserId, Email, EmailNormalized, PasswordHash, DisplayName, LastLoginAt)
            VALUES (@userId, @emailAddr, @normalized, @hash, @name, now())
            """, new { userId, emailAddr, normalized, hash = Hasher.HashPassword(HashUser, password), name });

        await SendVerificationAsync(userId, emailAddr, name, ct);
        return await SignInAsync(userId, isNew: true, ct);
    }

    public async Task<AuthResult> LoginAsync(string rawEmail, string password, CancellationToken ct)
    {
        var normalized = NormalizeEmail(rawEmail);
        await using var conn = await db.OpenAsync(ct);
        var user = await conn.QuerySingleOrDefaultAsync<(Guid UserId, string? PasswordHash, DateTime? EmailVerifiedAt)>(
            "SELECT UserId, PasswordHash, EmailVerifiedAt FROM Users WHERE EmailNormalized = @normalized::citext", new { normalized });

        if (user.UserId == Guid.Empty || user.PasswordHash is null)
            throw AppException.Unauthorized("That email and password don't match.");

        var check = Hasher.VerifyHashedPassword(HashUser, user.PasswordHash, password);
        if (check == PasswordVerificationResult.Failed) throw AppException.Unauthorized("That email and password don't match.");
        if (check == PasswordVerificationResult.SuccessRehashNeeded)
            await conn.ExecuteAsync("UPDATE Users SET PasswordHash = @hash WHERE UserId = @id", new { hash = Hasher.HashPassword(HashUser, password), id = user.UserId });

        if (app.Value.RequireVerifiedEmail && user.EmailVerifiedAt is null)
            throw new AppException(403, "email_not_verified", "Confirm your email first. We sent you a link.");

        return await SignInAsync(user.UserId, isNew: false, ct);
    }

    public async Task<AuthResult> GoogleAsync(string idToken, CancellationToken ct)
    {
        var identity = await external.ValidateGoogleAsync(idToken, ct);
        return await ExternalSignInAsync(identity, null, ct);
    }

    public async Task<AuthResult> AppleAsync(string idToken, string? rawNonce, string? fullName, CancellationToken ct)
    {
        var identity = await external.ValidateAppleAsync(idToken, rawNonce, ct);
        return await ExternalSignInAsync(identity, CleanName(fullName), ct);
    }

    /// <summary>Finds the user linked to this Google/Apple account, links it to a same-email account, or creates one.</summary>
    internal async Task<AuthResult> ExternalSignInAsync(ExternalIdentity identity, string? nameHint, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var linked = await conn.ExecuteScalarAsync<Guid?>(
            "SELECT UserId FROM UserLogins WHERE Provider = @Provider AND ProviderSubject = @Subject", identity);
        if (linked is Guid existingId) return await SignInAsync(existingId, isNew: false, ct);

        var normalized = identity.Email is null ? null : NormalizeEmail(identity.Email);
        Guid? userId = null;
        if (normalized is not null && identity.EmailVerified)
            // Link only to an account whose email was already confirmed, so nobody can pre-register someone else's email to catch their Google/Apple sign-in.
            userId = await conn.ExecuteScalarAsync<Guid?>(
                "SELECT UserId FROM Users WHERE EmailNormalized = @normalized::citext AND EmailVerifiedAt IS NOT NULL", new { normalized });

        var isNew = userId is null;
        if (userId is null)
        {
            userId = Guid.CreateVersion7();
            var name = nameHint ?? CleanName(identity.Name) ?? identity.Email?.Split('@')[0] ?? "Friend";
            // Only claim the email if no one else has it (an unverified Apple relay address can still be unique).
            var emailTaken = normalized is not null &&
                await conn.ExecuteScalarAsync<int>("SELECT COUNT(*)::int FROM Users WHERE EmailNormalized = @normalized::citext", new { normalized }) > 0;
            await conn.ExecuteAsync("""
                INSERT INTO Users (UserId, Email, EmailNormalized, EmailVerifiedAt, DisplayName, LastLoginAt)
                VALUES (@userId, @email, @normalized, @verifiedAt, @name, now())
                """, new
            {
                userId,
                email = emailTaken ? null : identity.Email,
                normalized = emailTaken ? null : normalized,
                verifiedAt = identity.EmailVerified && !emailTaken ? DateTime.UtcNow : (DateTime?)null,
                name = Text.Truncate(name, 100),
            });
        }
        else if (identity.EmailVerified)
        {
            await conn.ExecuteAsync("UPDATE Users SET EmailVerifiedAt = COALESCE(EmailVerifiedAt, now()) WHERE UserId = @userId", new { userId });
        }

        await conn.ExecuteAsync("""
            INSERT INTO UserLogins (Provider, ProviderSubject, UserId, Email) VALUES (@Provider, @Subject, @userId, @Email)
            """, new { identity.Provider, identity.Subject, userId, identity.Email });

        return await SignInAsync(userId.Value, isNew, ct);
    }

    public async Task<AuthResult> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var userId = await tokens.RedeemRefreshTokenAsync(refreshToken, ct);
        return await SignInAsync(userId, isNew: false, ct, touchLogin: false);
    }

    public Task LogoutAsync(string refreshToken, CancellationToken ct) => tokens.RevokeAsync(refreshToken, ct);

    public async Task<bool> VerifyEmailAsync(string token, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var userId = await conn.ExecuteScalarAsync<Guid?>("""
            UPDATE EmailTokens SET UsedAt = now()
            WHERE TokenHash = @hash AND Purpose = @purpose AND UsedAt IS NULL AND ExpiresAt > now()
            RETURNING UserId;
            """, new { hash = Tokens.Sha256(token), purpose = PurposeVerify });
        if (userId is null) return false;
        await conn.ExecuteAsync("UPDATE Users SET EmailVerifiedAt = COALESCE(EmailVerifiedAt, now()) WHERE UserId = @userId", new { userId });
        return true;
    }

    public async Task ResendVerificationAsync(Guid userId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var u = await conn.QuerySingleOrDefaultAsync<(string? Email, string DisplayName, DateTime? EmailVerifiedAt)>(
            "SELECT Email, DisplayName, EmailVerifiedAt FROM Users WHERE UserId = @userId", new { userId });
        if (u.Email is null || u.EmailVerifiedAt is not null) return;
        await SendVerificationAsync(userId, u.Email, u.DisplayName, ct);
    }

    /// <summary>Always looks the same to the caller, so it can't be used to find out who has an account.</summary>
    public async Task ForgotPasswordAsync(string rawEmail, CancellationToken ct)
    {
        string normalized;
        try { normalized = NormalizeEmail(rawEmail); } catch (AppException) { return; }
        await using var conn = await db.OpenAsync(ct);
        var u = await conn.QuerySingleOrDefaultAsync<(Guid UserId, string? Email, string DisplayName)>(
            "SELECT UserId, Email, DisplayName FROM Users WHERE EmailNormalized = @normalized::citext", new { normalized });
        if (u.UserId == Guid.Empty || u.Email is null) return;

        var recent = await conn.ExecuteScalarAsync<int>("""
            SELECT COUNT(*)::int FROM EmailTokens WHERE UserId = @UserId AND Purpose = @purpose AND CreatedAt > now() - interval '15 minutes'
            """, new { u.UserId, purpose = PurposeReset });
        if (recent >= 3) return;

        var code = Tokens.NewCode();
        await conn.ExecuteAsync("""
            INSERT INTO EmailTokens (TokenHash, UserId, Purpose, ExpiresAt) VALUES (@hash, @UserId, @purpose, now() + interval '15 minutes')
            """, new { hash = Tokens.Sha256($"{u.UserId:N}:{code}"), u.UserId, purpose = PurposeReset });
        await SendSafelyAsync(EmailTemplates.ResetCode(u.Email, u.DisplayName, code), ct);
    }

    public async Task<AuthResult> ResetPasswordAsync(string rawEmail, string code, string newPassword, CancellationToken ct)
    {
        ValidatePassword(newPassword);
        var normalized = NormalizeEmail(rawEmail);
        await using var conn = await db.OpenAsync(ct);
        var userId = await conn.ExecuteScalarAsync<Guid?>("SELECT UserId FROM Users WHERE EmailNormalized = @normalized::citext", new { normalized });
        var invalid = AppException.BadRequest("bad_code", "That code is wrong or has expired. Ask for a new one.");
        if (userId is null) throw invalid;

        // Newest unused code; five wrong tries uses it up.
        var token = await conn.QuerySingleOrDefaultAsync<(byte[] TokenHash, int Attempts)>("""
            SELECT TokenHash, Attempts::int AS Attempts FROM EmailTokens
            WHERE UserId = @userId AND Purpose = @purpose AND UsedAt IS NULL AND ExpiresAt > now()
            ORDER BY CreatedAt DESC
            LIMIT 1
            """, new { userId, purpose = PurposeReset });
        if (token.TokenHash is null || token.Attempts >= 5) throw invalid;

        var expected = Tokens.Sha256($"{userId:N}:{code.Trim()}");
        if (!expected.AsSpan().SequenceEqual(token.TokenHash))
        {
            await conn.ExecuteAsync("UPDATE EmailTokens SET Attempts = Attempts + 1 WHERE TokenHash = @h", new { h = token.TokenHash });
            throw invalid;
        }

        await conn.ExecuteAsync("""
            UPDATE EmailTokens SET UsedAt = now() WHERE TokenHash = @h;
            UPDATE Users SET PasswordHash = @hash, EmailVerifiedAt = COALESCE(EmailVerifiedAt, now()) WHERE UserId = @userId;
            """, new { h = token.TokenHash, hash = Hasher.HashPassword(HashUser, newPassword), userId });
        await tokens.RevokeAllAsync(userId.Value, ct);
        return await SignInAsync(userId.Value, isNew: false, ct);
    }

    public async Task ChangePasswordAsync(Guid userId, string? currentPassword, string newPassword, CancellationToken ct)
    {
        ValidatePassword(newPassword);
        await using var conn = await db.OpenAsync(ct);
        var hash = await conn.ExecuteScalarAsync<string?>("SELECT PasswordHash FROM Users WHERE UserId = @userId", new { userId });
        if (hash is not null && (currentPassword is null || Hasher.VerifyHashedPassword(HashUser, hash, currentPassword) == PasswordVerificationResult.Failed))
            throw AppException.BadRequest("wrong_password", "Your current password isn't right.");
        await conn.ExecuteAsync("UPDATE Users SET PasswordHash = @h WHERE UserId = @userId", new { h = Hasher.HashPassword(HashUser, newPassword), userId });
    }

    public async Task<UserDto> GetUserAsync(Guid userId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var u = await conn.QuerySingleOrDefaultAsync<UserRow>("""
            SELECT UserId, Email, EmailVerifiedAt, DisplayName, OnboardedAt, (PasswordHash IS NOT NULL) AS HasPassword, IsAdmin
            FROM Users WHERE UserId = @userId
            """, new { userId }) ?? throw AppException.Unauthorized();
        var providers = (await conn.QueryAsync<string>("SELECT Provider FROM UserLogins WHERE UserId = @userId", new { userId })).ToList();
        return new UserDto(u.UserId, u.Email, u.EmailVerifiedAt is not null, u.DisplayName, u.OnboardedAt is not null, u.HasPassword, providers);
    }

    private async Task<AuthResult> SignInAsync(Guid userId, bool isNew, CancellationToken ct, bool touchLogin = true)
    {
        await using var conn = await db.OpenAsync(ct);
        var u = await conn.QuerySingleOrDefaultAsync<UserRow>("SELECT UserId, Email, IsAdmin FROM Users WHERE UserId = @userId", new { userId })
            ?? throw AppException.Unauthorized();
        if (touchLogin) await conn.ExecuteAsync("UPDATE Users SET LastLoginAt = now() WHERE UserId = @userId", new { userId });
        var issued = await tokens.IssueAsync(userId, u.Email, u.IsAdmin, ct);
        return new AuthResult(issued, await GetUserAsync(userId, ct), isNew);
    }

    private async Task SendVerificationAsync(Guid userId, string emailAddr, string name, CancellationToken ct)
    {
        var token = Tokens.NewToken();
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("""
            INSERT INTO EmailTokens (TokenHash, UserId, Purpose, ExpiresAt) VALUES (@hash, @userId, @purpose, now() + interval '48 hours')
            """, new { hash = Tokens.Sha256(token), userId, purpose = PurposeVerify });
        var link = $"{app.Value.PublicBaseUrl.TrimEnd('/')}/api/v1/auth/verify-email?token={Uri.EscapeDataString(token)}";
        await SendSafelyAsync(EmailTemplates.VerifyEmail(emailAddr, name, link), ct);
    }

    /// <summary>An email failure shouldn't block sign-up; it's logged and the user can ask again.</summary>
    private async Task SendSafelyAsync(EmailMessage message, CancellationToken ct)
    {
        try { await email.SendAsync(message, ct); }
        catch (Exception ex) { logger.LogError(ex, "Sending \"{Subject}\" email failed.", message.Subject); }
    }

    internal static (string Email, string Normalized) ParseEmail(string? raw)
    {
        var trimmed = raw?.Trim() ?? "";
        if (trimmed.Length is < 3 or > 320 || !MailAddress.TryCreate(trimmed, out var parsed) || parsed.Address != trimmed)
            throw AppException.BadRequest("bad_email", "Enter a valid email address.");
        return (trimmed, trimmed.ToUpperInvariant());
    }

    internal static string NormalizeEmail(string? raw) => ParseEmail(raw).Normalized;

    internal static void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            throw AppException.BadRequest("weak_password", $"Use at least {MinPasswordLength} characters for your password.");
        if (password.Length > 200) throw AppException.BadRequest("weak_password", "That password is too long.");
    }

    private static string? CleanName(string? name)
    {
        var n = name?.Trim();
        return string.IsNullOrEmpty(n) ? null : Text.Truncate(n, 100);
    }

    private sealed class UserRow
    {
        public Guid UserId { get; set; }
        public string? Email { get; set; }
        public DateTime? EmailVerifiedAt { get; set; }
        public string DisplayName { get; set; } = "";
        public DateTime? OnboardedAt { get; set; }
        public bool HasPassword { get; set; }
        public bool IsAdmin { get; set; }
    }
}
