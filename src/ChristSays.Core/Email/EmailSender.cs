using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ChristSays.Core.Email;

public sealed record EmailMessage(string To, string Subject, string TextBody, string HtmlBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>Sends over SMTP (Resend: smtp.resend.com, port 465, user "resend", password = API key).</summary>
public sealed class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(o.FromName, o.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

        using var client = new SmtpClient();
        var security = o.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(o.SmtpHost, o.SmtpPort, security, ct);
        await client.AuthenticateAsync(o.SmtpUser, o.SmtpPassword, ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(true, ct);
        logger.LogInformation("Sent \"{Subject}\" email.", message.Subject);
    }
}

/// <summary>Used when no SMTP host is set: writes the email to the log so sign-up and resets can be tested without Resend.</summary>
public sealed class LogEmailSender(ILogger<LogEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        logger.LogWarning("Email not sent (Email__SmtpHost is empty). To: {To} Subject: {Subject}\n{Body}", message.To, message.Subject, message.TextBody);
        return Task.CompletedTask;
    }
}

public static class EmailTemplates
{
    public static EmailMessage VerifyEmail(string to, string name, string link) => new(
        to,
        "Confirm your email for Christ Says",
        $"Hi {name},\n\nConfirm your email for Christ Says by opening this link:\n{link}\n\nThe link works for 48 hours. If you didn't sign up, you can ignore this email.",
        $"""
        <p>Hi {System.Net.WebUtility.HtmlEncode(name)},</p>
        <p>Confirm your email for Christ Says:</p>
        <p><a href="{System.Net.WebUtility.HtmlEncode(link)}">Confirm my email</a></p>
        <p>The link works for 48 hours. If you didn't sign up, you can ignore this email.</p>
        """);

    public static EmailMessage ResetCode(string to, string name, string code) => new(
        to,
        "Your Christ Says reset code",
        $"Hi {name},\n\nYour code to reset your Christ Says password is {code}. It works for 15 minutes.\n\nIf you didn't ask for this, you can ignore this email.",
        $"""
        <p>Hi {System.Net.WebUtility.HtmlEncode(name)},</p>
        <p>Your code to reset your Christ Says password is:</p>
        <p style="font-size:28px;letter-spacing:4px"><strong>{code}</strong></p>
        <p>It works for 15 minutes. If you didn't ask for this, you can ignore this email.</p>
        """);
}
