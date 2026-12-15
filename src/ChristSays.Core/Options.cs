namespace ChristSays.Core;

// All settings come from environment variables in Coolify, using ASP.NET's double-underscore form,
// for example Jwt__SigningKey or ConnectionStrings__ChristSays. See README.md.

public sealed class DatabaseOptions
{
    public bool RunMigrations { get; set; } = true;
}

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "christsays-api";
    public string Audience { get; set; } = "christsays-app";
    /// <summary>At least 32 random characters. Required.</summary>
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 90;
}

public sealed class GoogleAuthOptions
{
    /// <summary>Comma-separated OAuth client ids whose ID tokens we accept (web, iOS and Android clients).</summary>
    public string ClientIds { get; set; } = "";
}

public sealed class AppleAuthOptions
{
    /// <summary>Comma-separated audiences: the app's bundle id, plus host.exp.Exponent while testing in Expo Go.</summary>
    public string ClientIds { get; set; } = "com.christsays,host.exp.Exponent";
}

public sealed class EmailOptions
{
    /// <summary>Empty means emails are written to the log instead of sent (handy for testing).</summary>
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 465;
    public string SmtpUser { get; set; } = "resend";
    public string SmtpPassword { get; set; } = "";
    public string FromAddress { get; set; } = "noreply@notify.christsays.com";
    public string FromName { get; set; } = "Christ Says";
}

public sealed class AppOptions
{
    /// <summary>Public address of this API, used in email links, e.g. https://api.christsays.com</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:8080";
    public bool RequireVerifiedEmail { get; set; } = false;
    /// <summary>Where to email when a prayer wall post is reported. Empty means no email (reports are still kept).</summary>
    public string ModerationEmail { get; set; } = "";
}

public sealed class BibleOptions
{
    /// <summary>
    /// Load the Bible text on start when the database doesn't have it yet. The text is the World English Bible
    /// (public domain), USFM edition from eBible.org, with the words of Jesus marked.
    /// </summary>
    public bool AutoImport { get; set; } = true;

    /// <summary>Where to get the USFM zip. A local file path works too, for a server that can't reach eBible.org.</summary>
    public string SourceUrl { get; set; } = "https://ebible.org/Scriptures/engwebp_usfm.zip";
}
