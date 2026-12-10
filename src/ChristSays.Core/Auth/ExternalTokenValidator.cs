using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ChristSays.Core.Common;

namespace ChristSays.Core.Auth;

public sealed record ExternalIdentity(string Provider, string Subject, string? Email, bool EmailVerified, string? Name);

public interface IExternalTokenValidator
{
    Task<ExternalIdentity> ValidateGoogleAsync(string idToken, CancellationToken ct);
    Task<ExternalIdentity> ValidateAppleAsync(string idToken, string? rawNonce, CancellationToken ct);
}

/// <summary>
/// Checks ID tokens the app got from native Google or Apple sign-in: signature (against the provider's
/// published keys), issuer, audience (our client ids) and expiry.
/// </summary>
public sealed class ExternalTokenValidator : IExternalTokenValidator
{
    private readonly ConfigurationManager<OpenIdConnectConfiguration> _google;
    private readonly ConfigurationManager<OpenIdConnectConfiguration> _apple;
    private readonly GoogleAuthOptions _googleOptions;
    private readonly AppleAuthOptions _appleOptions;

    public ExternalTokenValidator(IOptions<GoogleAuthOptions> google, IOptions<AppleAuthOptions> apple, IHttpClientFactory httpFactory)
    {
        _googleOptions = google.Value;
        _appleOptions = apple.Value;
        var retriever = new HttpDocumentRetriever(httpFactory.CreateClient("oidc")) { RequireHttps = true };
        _google = new ConfigurationManager<OpenIdConnectConfiguration>(
            "https://accounts.google.com/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), retriever);
        _apple = new ConfigurationManager<OpenIdConnectConfiguration>(
            "https://appleid.apple.com/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), retriever);
    }

    public async Task<ExternalIdentity> ValidateGoogleAsync(string idToken, CancellationToken ct)
    {
        var audiences = Split(_googleOptions.ClientIds);
        if (audiences.Length == 0) throw AppException.BadRequest("google_not_configured", "Google sign-in isn't set up on the server yet.");
        var principal = await ValidateAsync(_google, idToken, ["https://accounts.google.com", "accounts.google.com"], audiences, ct);
        return new ExternalIdentity("google", principal.Subject, principal.Email, principal.EmailVerified, principal.Name);
    }

    public async Task<ExternalIdentity> ValidateAppleAsync(string idToken, string? rawNonce, CancellationToken ct)
    {
        var audiences = Split(_appleOptions.ClientIds);
        if (audiences.Length == 0) throw AppException.BadRequest("apple_not_configured", "Apple sign-in isn't set up on the server yet.");
        var principal = await ValidateAsync(_apple, idToken, ["https://appleid.apple.com"], audiences, ct);
        if (rawNonce is not null && principal.Nonce != Tokens.Sha256Hex(rawNonce) && principal.Nonce != rawNonce)
            throw AppException.Unauthorized("Apple sign-in couldn't be verified. Try again.");
        return new ExternalIdentity("apple", principal.Subject, principal.Email, principal.EmailVerified, null);
    }

    private sealed record Principal(string Subject, string? Email, bool EmailVerified, string? Name, string? Nonce);

    private static async Task<Principal> ValidateAsync(
        ConfigurationManager<OpenIdConnectConfiguration> manager, string idToken, string[] issuers, string[] audiences, CancellationToken ct)
    {
        OpenIdConnectConfiguration config;
        try { config = await manager.GetConfigurationAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new AppException(503, "provider_unavailable", "We couldn't reach the sign-in provider. Try again in a minute.");
        }
        var parameters = new TokenValidationParameters
        {
            ValidIssuers = issuers,
            ValidAudiences = audiences,
            IssuerSigningKeys = config.SigningKeys,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
        };
        var result = await new JwtSecurityTokenHandler().ValidateTokenAsync(idToken, parameters);
        if (!result.IsValid)
        {
            // Keys may have rotated: refresh once and retry.
            manager.RequestRefresh();
            parameters.IssuerSigningKeys = (await manager.GetConfigurationAsync(ct)).SigningKeys;
            result = await new JwtSecurityTokenHandler().ValidateTokenAsync(idToken, parameters);
            if (!result.IsValid) throw AppException.Unauthorized("That sign-in couldn't be verified. Try again.");
        }

        string? Claim(string type) => result.Claims.TryGetValue(type, out var v) ? v?.ToString() : null;
        var sub = Claim("sub") ?? throw AppException.Unauthorized();
        var verified = Claim("email_verified") is { } ev && (ev.Equals("true", StringComparison.OrdinalIgnoreCase));
        return new Principal(sub, Claim("email"), verified, Claim("name"), Claim("nonce"));
    }

    private static string[] Split(string csv) => csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
