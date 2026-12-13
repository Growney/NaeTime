using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Mail;

namespace NaeTime.Online.Web.Identity;

/// <summary>
/// Verifying users' email addresses, which match them to the pilots on NaeTime clients, and sending the emails that do it. Configured
/// from the <c>Email</c> section.
/// </summary>
public class OnlineEmailOptions
{
    public const string SectionName = "Email";

    /// <summary>
    /// Accounts confirm their email address before they can sign in, and only confirmed addresses are matched to pilots on NaeTime
    /// clients. Turned off in development, where accounts can be used straight away.
    /// </summary>
    public bool RequireConfirmation { get; set; } = true;

    /// <summary>The address emails are sent from.</summary>
    public string? From { get; set; }
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool SmtpEnableSsl { get; set; } = true;
    public string? SmtpUserName { get; set; }
    public string? SmtpPassword { get; set; }

    public bool HasSmtp => !string.IsNullOrWhiteSpace(SmtpHost);
}

/// <summary>Sends the account pages' emails (confirming an address, resetting a password) over SMTP.</summary>
internal sealed class SmtpEmailSender(IOptions<OnlineEmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        OnlineEmailOptions settings = options.Value;
        using MailMessage message = new(settings.From!, email, subject, htmlMessage) { IsBodyHtml = true };
        using SmtpClient client = new(settings.SmtpHost, settings.SmtpPort) { EnableSsl = settings.SmtpEnableSsl };
        if (!string.IsNullOrWhiteSpace(settings.SmtpUserName))
        {
            client.Credentials = new NetworkCredential(settings.SmtpUserName, settings.SmtpPassword);
        }
        try
        {
            await client.SendMailAsync(message).ConfigureAwait(false);
        }
        catch (SmtpException ex)
        {
            logger.LogError(ex, "Couldn't send the email \"{Subject}\"", subject);
            throw;
        }
    }
}

/// <summary>Writes emails to the log instead of sending them, while developing without an SMTP server: the links in them can be followed from there.</summary>
internal sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        logger.LogInformation("Email to {Email}: {Subject}{NewLine}{Message}", email, subject, Environment.NewLine, htmlMessage);
        return Task.CompletedTask;
    }
}
