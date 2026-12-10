using System.Net;
using ChristSays.Core.Auth;

namespace ChristSays.Api.Endpoints;

public sealed record RegisterRequest(string Email, string Password, string? DisplayName);
public sealed record LoginRequest(string Email, string Password);
public sealed record GoogleRequest(string IdToken);
public sealed record AppleRequest(string IdToken, string? Nonce, string? FullName);
public sealed record RefreshRequest(string RefreshToken);
public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(string Email, string Code, string NewPassword);
public sealed record ChangePasswordRequest(string? CurrentPassword, string NewPassword);

internal static class AuthEndpoints
{
    public static void MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").RequireRateLimiting("auth");

        auth.MapPost("/register", (RegisterRequest r, AuthService s, CancellationToken ct) => s.RegisterAsync(r.Email, r.Password, r.DisplayName, ct));
        auth.MapPost("/login", (LoginRequest r, AuthService s, CancellationToken ct) => s.LoginAsync(r.Email, r.Password, ct));
        auth.MapPost("/google", (GoogleRequest r, AuthService s, CancellationToken ct) => s.GoogleAsync(r.IdToken, ct));
        auth.MapPost("/apple", (AppleRequest r, AuthService s, CancellationToken ct) => s.AppleAsync(r.IdToken, r.Nonce, r.FullName, ct));
        auth.MapPost("/refresh", (RefreshRequest r, AuthService s, CancellationToken ct) => s.RefreshAsync(r.RefreshToken, ct));
        auth.MapPost("/logout", async (RefreshRequest r, AuthService s, CancellationToken ct) =>
        {
            await s.LogoutAsync(r.RefreshToken, ct);
            return Results.NoContent();
        });
        auth.MapPost("/forgot-password", async (ForgotPasswordRequest r, AuthService s, CancellationToken ct) =>
        {
            await s.ForgotPasswordAsync(r.Email, ct);
            return Results.Accepted(); // Same answer whether or not the email has an account.
        });
        auth.MapPost("/reset-password", (ResetPasswordRequest r, AuthService s, CancellationToken ct) => s.ResetPasswordAsync(r.Email, r.Code, r.NewPassword, ct));
        auth.MapPost("/change-password", async (ChangePasswordRequest r, HttpContext http, AuthService s, CancellationToken ct) =>
        {
            await s.ChangePasswordAsync(http.User.UserId(), r.CurrentPassword, r.NewPassword, ct);
            return Results.NoContent();
        }).RequireAuthorization();
        auth.MapPost("/resend-verification", async (HttpContext http, AuthService s, CancellationToken ct) =>
        {
            await s.ResendVerificationAsync(http.User.UserId(), ct);
            return Results.Accepted();
        }).RequireAuthorization();

        // The link in the verification email. GET only shows a button, so link scanners in mail apps can't use up the token.
        auth.MapGet("/verify-email", (string? token) =>
            Results.Content(Page("Confirm your email", $"""
                <p>Tap the button to confirm this email address for Christ Says.</p>
                <form method="post"><input type="hidden" name="token" value="{WebUtility.HtmlEncode(token ?? "")}">
                <button type="submit">Confirm email</button></form>
                """), "text/html"));
        auth.MapPost("/verify-email", async (HttpRequest req, AuthService s, CancellationToken ct) =>
        {
            var form = await req.ReadFormAsync(ct);
            var ok = await s.VerifyEmailAsync(form["token"].ToString(), ct);
            return Results.Content(ok
                ? Page("Email confirmed", "<p>Thanks, your email is confirmed. You can go back to the app.</p>")
                : Page("Link expired", "<p>This link has expired or was already used. Ask for a new one from your profile in the app.</p>"), "text/html");
        }).DisableAntiforgery();
    }

    private static string Page(string title, string body) => $$"""
        <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{{title}}</title>
        <style>body{font-family:system-ui,sans-serif;max-width:28rem;margin:4rem auto;padding:0 1rem;color:#1b1712;background:#f8f4ec}
        h1{font-size:1.4rem}button{background:#8c1c2b;color:#fff;border:0;border-radius:.5rem;padding:.8rem 1.2rem;font-size:1rem}</style>
        </head><body><h1>{{title}}</h1>{{body}}</body></html>
        """;
}
