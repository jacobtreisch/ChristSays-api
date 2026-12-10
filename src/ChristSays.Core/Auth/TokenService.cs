using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Dapper;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ChristSays.Core.Common;
using ChristSays.Core.Data;

namespace ChristSays.Core.Auth;

public sealed record AuthTokens(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt);

/// <summary>Issues the API's own access tokens (JWT) and rotating refresh tokens, whatever way the user signed in.</summary>
public sealed class TokenService(Db db, IOptions<JwtOptions> options, TimeProvider clock)
{
    private readonly JwtOptions _o = options.Value;

    public static SymmetricSecurityKey SigningKey(JwtOptions o)
    {
        if (string.IsNullOrWhiteSpace(o.SigningKey) || o.SigningKey.Length < 32)
            throw new InvalidOperationException("Set Jwt__SigningKey to at least 32 random characters.");
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.SigningKey));
    }

    public string CreateAccessToken(Guid userId, string? email, bool isAdmin, out DateTime expiresAt)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        expiresAt = now.AddMinutes(_o.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };
        if (email is not null) claims.Add(new Claim(JwtRegisteredClaimNames.Email, email));
        if (isAdmin) claims.Add(new Claim("role", "admin"));

        var token = new JwtSecurityToken(_o.Issuer, _o.Audience, claims, now, expiresAt,
            new SigningCredentials(SigningKey(_o), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public async Task<AuthTokens> IssueAsync(Guid userId, string? email, bool isAdmin, CancellationToken ct)
    {
        var access = CreateAccessToken(userId, email, isAdmin, out var accessExpires);
        var refresh = Tokens.NewToken();
        var refreshExpires = clock.GetUtcNow().UtcDateTime.AddDays(_o.RefreshTokenDays);
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("INSERT INTO RefreshTokens (TokenHash, UserId, ExpiresAt) VALUES (@hash, @userId, @refreshExpires)",
            new { hash = Tokens.Sha256(refresh), userId, refreshExpires });
        return new AuthTokens(access, accessExpires, refresh, refreshExpires);
    }

    /// <summary>Swaps a refresh token for a new pair. Each refresh token works once.</summary>
    public async Task<Guid> RedeemRefreshTokenAsync(string refreshToken, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var userId = await conn.ExecuteScalarAsync<Guid?>("""
            UPDATE RefreshTokens SET RevokedAt = now()
            WHERE TokenHash = @hash AND RevokedAt IS NULL AND ExpiresAt > now()
            RETURNING UserId;
            """, new { hash = Tokens.Sha256(refreshToken) });
        return userId ?? throw AppException.Unauthorized();
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("UPDATE RefreshTokens SET RevokedAt = now() WHERE TokenHash = @hash AND RevokedAt IS NULL",
            new { hash = Tokens.Sha256(refreshToken) });
    }

    public async Task RevokeAllAsync(Guid userId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("UPDATE RefreshTokens SET RevokedAt = now() WHERE UserId = @userId AND RevokedAt IS NULL", new { userId });
    }
}
