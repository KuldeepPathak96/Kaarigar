
using System.Net;
using System.Text.RegularExpressions;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Kaarigar.Services;

public class EmailSenderService : IEmailSenderService
{
    private readonly IConfiguration _config;
    private readonly ILogger<EmailSenderService> _logger;

    public EmailSenderService(
        IConfiguration config,
        ILogger<EmailSenderService> logger)
    {
        _config = config;
        _logger = logger;
    }

    public async Task SendAsync(
        string toEmail,
        string subject,
        string htmlBody)
    {
        var section = _config.GetSection("SmtpSettings");

        var host = section["Host"]
            ?? throw new InvalidOperationException("SMTP Host is missing.");

        var port = int.Parse(section["Port"] ?? "465");

        var userName = section["UserName"]
            ?? throw new InvalidOperationException("SMTP Username is missing.");

        var password = section["Password"]
            ?? throw new InvalidOperationException("SMTP Password is missing.");

        var fromEmail = section["FromEmail"] ?? userName;
        var fromDisplayName = section["FromDisplayName"] ?? "Kaarigar";
        var replyTo = section["ReplyTo"];

        if (string.IsNullOrWhiteSpace(toEmail))
            throw new ArgumentException("Recipient email is required.");

        if (string.IsNullOrWhiteSpace(htmlBody))
            throw new ArgumentException("Email body is required.");

        // Configure TLS based on SMTP provider settings.
        var security = section["Security"] ?? "SslOnConnect";

        if (!Enum.TryParse<SecureSocketOptions>(
                security, true, out var secureOptions))
        {
            throw new InvalidOperationException(
                "Invalid SMTP Security setting.");
        }

        var message = new MimeMessage();

        message.From.Add(
            new MailboxAddress(fromDisplayName, fromEmail));

        message.To.Add(
            MailboxAddress.Parse(toEmail));

        if (!string.IsNullOrWhiteSpace(replyTo))
        {
            message.ReplyTo.Add(
                MailboxAddress.Parse(replyTo));
        }

        message.Subject = subject;
        message.Date = DateTimeOffset.UtcNow;

        // Identify this as an automatically generated email.
        message.Headers.Add(
            "Auto-Submitted", "auto-generated");

        message.Headers.Add(
            "X-Auto-Response-Suppress", "All");

        // Generate both HTML and plain-text versions.
        var bodyBuilder = new BodyBuilder
        {
            HtmlBody = htmlBody,
            TextBody = HtmlToPlainText(htmlBody)
        };

        message.Body = bodyBuilder.ToMessageBody();

        using var client = new SmtpClient();

        try
        {
            await client.ConnectAsync(
                host,
                port,
                secureOptions);

            await client.AuthenticateAsync(
                userName,
                password);

            await client.SendAsync(message);

            await client.DisconnectAsync(true);

            _logger.LogInformation(
                "Email successfully sent to {ToEmail}",
                toEmail);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to send email to {ToEmail}",
                toEmail);

            throw;
        }
    }

    private static string HtmlToPlainText(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var text = Regex.Replace(
            html,
            @"<(style|script)[^>]*>.*?</\1>",
            string.Empty,
            RegexOptions.Singleline | RegexOptions.IgnoreCase);

        text = Regex.Replace(
            text,
            @"<\s*br\s*/?>|</\s*(p|div|tr|h[1-6]|li)\s*>",
            "\n",
            RegexOptions.IgnoreCase);

        text = Regex.Replace(text, "<[^>]+>", string.Empty);

        text = WebUtility.HtmlDecode(text);

        text = Regex.Replace(text, @"[ \t]+\n", "\n");

        text = Regex.Replace(text, @"\n{3,}", "\n\n");

        return text.Trim();
    }
}
