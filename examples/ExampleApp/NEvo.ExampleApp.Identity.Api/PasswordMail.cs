using System.Net;
using System.Net.Mail;
using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using NEvo.Iam.Identity;

namespace NEvo.ExampleApp.Identity.Api;

/// <summary><c>Example:Smtp</c>: the mail server for password links.</summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Example:Smtp";

    /// <summary>Without a host no mail is sent.</summary>
    public string? Host { get; set; }

    public int Port { get; set; } = 25;

    /// <summary>STARTTLS. Needed for every server that is not a test mailbox.</summary>
    public bool EnableSsl { get; set; }

    public string? UserName { get; set; }

    /// <summary>Never commit it.</summary>
    public string? Password { get; set; }

    public string From { get; set; } = "no-reply@example.test";

    /// <summary>
    /// The public address of this host, for the link; by default <c>Iam:Identity:Issuer</c>. It is a setting and not the host name of
    /// the request, because a caller chooses that name and could send somebody a link to another site.
    /// </summary>
    public string? PublicUrl { get; set; }
}

public static class PasswordMailServiceCollectionExtensions
{
    /// <summary>How password links reach their owner: by SMTP when <c>Example:Smtp:Host</c> is set, else, only in Development, in the log.</summary>
    public static IServiceCollection AddPasswordMail(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection(SmtpOptions.SectionName);
        if (string.IsNullOrEmpty(section[nameof(SmtpOptions.Host)]))
            return environment.IsDevelopment() ? services.AddSingleton<IEmailSender<IamUser>, DevelopmentPasswordResetSender>() : services;

        services.AddOptions<SmtpOptions>().Bind(section)
            .PostConfigure(options => options.PublicUrl ??= configuration["Iam:Identity:Issuer"])
            .Validate(options => Uri.TryCreate(options.PublicUrl, UriKind.Absolute, out _),
                $"{SmtpOptions.SectionName}:PublicUrl or Iam:Identity:Issuer must be the public address of this host.")
            .Validate(options => MailAddress.TryCreate(options.From, out _), $"{SmtpOptions.SectionName}:From must be an email address.")
            .ValidateOnStart();
        services.AddHttpContextAccessor();
        services.AddSingleton<SmtpPasswordMail>();
        services.AddSingleton<IEmailSender<IamUser>>(provider => provider.GetRequiredService<SmtpPasswordMail>());
        services.AddHostedService(provider => provider.GetRequiredService<SmtpPasswordMail>());
        return services;
    }
}

/// <summary>
/// Sends password links by SMTP. The request only queues the message, so the response time does not tell which accounts exist. The
/// queue is in memory: a message that was not sent before a restart, or that the server refused, is lost and the link has to be
/// requested again. A production host keeps its messages in an outbox.
/// </summary>
internal sealed class SmtpPasswordMail(
    IOptions<SmtpOptions> smtp, IOptions<IamIdentityOptions> identity, IHttpContextAccessor accessor, ILogger<SmtpPasswordMail> logger)
    : BackgroundService, IEmailSender<IamUser>
{
    private readonly Channel<Message> _queue = Channel.CreateUnbounded<Message>(new() { SingleReader = true });

    public Task SendPasswordResetCodeAsync(IamUser user, string email, string resetCode)
    {
        var link = new Uri(new Uri(smtp.Value.PublicUrl!),
            $"{IamLoginPaths.ResetPassword}?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(resetCode)}");
        var minutes = identity.Value.PasswordResetTokenLifetime.TotalMinutes;
        // An account without a password was created by an administrator, or an administrator reset it.
        var (subject, intro, ending) = (IsPolish(), user.PasswordHash is null) switch
        {
            (true, true) => ("Ustaw hasło", "Ustaw hasło do swojego konta", PolishEnding(minutes)),
            (true, false) => ("Zmiana hasła", "Otrzymaliśmy prośbę o zmianę hasła do konta", PolishEnding(minutes)),
            (false, true) => ("Set your password", "Set a password for your account", EnglishEnding(minutes)),
            (false, false) => ("Reset your password", "Somebody asked for a new password for your account", EnglishEnding(minutes))
        };
        return _queue.Writer.WriteAsync(new(user.Id, email, subject,
            $"""
             {intro} {user.UserName}:

             {link.AbsoluteUri}

             {ending}
             """)).AsTask();
    }

    private static string EnglishEnding(double minutes) => $"The link works once, for {minutes:0} minutes. If you did not expect this message, ignore it.";

    private static string PolishEnding(double minutes) => $"Link działa jeden raz, przez {minutes:0} min. Jeśli nie spodziewasz się tej wiadomości, zignoruj ją.";

    /// <summary>IAM stores no language of an account, so the browser of the request decides: of the user, or of the administrator who invites.</summary>
    private bool IsPolish()
        => accessor.HttpContext?.Request.GetTypedHeaders().AcceptLanguage
            .OrderByDescending(language => language.Quality ?? 1).FirstOrDefault()?.Value.StartsWith("pl", StringComparison.OrdinalIgnoreCase) ?? false;

    public Task SendPasswordResetLinkAsync(IamUser user, string email, string resetLink) => throw new NotSupportedException();

    public Task SendConfirmationLinkAsync(IamUser user, string email, string confirmationLink) => throw new NotSupportedException();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await SendAsync(message, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The text is not logged: it has the token.
                logger.LogError(exception, "The password message for account {UserId} was not sent.", message.UserId);
            }
        }
    }

    private async Task SendAsync(Message message, CancellationToken cancellationToken)
    {
        var options = smtp.Value;
        using var client = new SmtpClient(options.Host, options.Port) { EnableSsl = options.EnableSsl };
        if (options.UserName is { Length: > 0 })
            client.Credentials = new NetworkCredential(options.UserName, options.Password);
        // The parser also takes "name address"; the account must hold the address alone.
        if (!MailAddress.TryCreate(message.To, out var to) || to.Address != message.To)
            throw new FormatException("The account has no valid email address.");
        using var mail = new MailMessage(new MailAddress(options.From), to)
        {
            Subject = message.Subject, SubjectEncoding = Encoding.UTF8, Body = message.Text, BodyEncoding = Encoding.UTF8
        };
        await client.SendMailAsync(mail, cancellationToken);
    }

    private sealed record Message(string UserId, string To, string Subject, string Text);
}
