
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Kaarigar.Services;

/// <summary>
/// Sends emails through the configured SMTP server using MailKit.
/// </summary>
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
        var fromDisplayName = section["FromDisplayName"] ?? "KAARIGAR";

        var message = new MimeMessage();

        message.From.Add(
            new MailboxAddress(fromDisplayName, fromEmail));

        message.To.Add(MailboxAddress.Parse(toEmail));

        message.Subject = subject;

        message.Body = new BodyBuilder
        {
            HtmlBody = htmlBody
        }.ToMessageBody();

        using var client = new SmtpClient();

        try
        {
            await client.ConnectAsync(
                host,
                port,
                SecureSocketOptions.SslOnConnect);

            await client.AuthenticateAsync(userName, password);

            await client.SendAsync(message);

            await client.DisconnectAsync(true);

            _logger.LogInformation(
                "Email successfully sent to {ToEmail}", toEmail);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to send email to {ToEmail}", toEmail);

            throw;
        }
    }
}
