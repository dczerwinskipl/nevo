using System.Net;
using System.Net.Mail;
using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using NEvo.Iam.Identity;

namespace NEvo.IamConsole.Host;

internal sealed class ConsoleSmtpOptions
{
    public const string SectionName = "Example:Smtp";

    public string? Host { get; set; }
    public int Port { get; set; } = 25;
    public bool EnableSsl { get; set; }
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "no-reply@example.test";
    public string? PublicUrl { get; set; }
}

internal static class ConsolePasswordMailExtensions
{
    public static IServiceCollection AddConsolePasswordMail(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection(ConsoleSmtpOptions.SectionName);
        if (string.IsNullOrEmpty(section[nameof(ConsoleSmtpOptions.Host)]))
            return environment.IsDevelopment() ? services.AddSingleton<IEmailSender<IamUser>, LogPasswordResetSender>() : services;

        services.AddOptions<ConsoleSmtpOptions>().Bind(section)
            .PostConfigure(options => options.PublicUrl ??= configuration["Iam:Identity:Issuer"])
            .Validate(options => Uri.TryCreate(options.PublicUrl, UriKind.Absolute, out _),
                $"{ConsoleSmtpOptions.SectionName}:PublicUrl or Iam:Identity:Issuer must be an absolute URI.")
            .Validate(options => MailAddress.TryCreate(options.From, out _),
                $"{ConsoleSmtpOptions.SectionName}:From must be an email address.")
            .ValidateOnStart();
        services.AddSingleton<SmtpPasswordResetSender>();
        services.AddSingleton<IEmailSender<IamUser>>(provider => provider.GetRequiredService<SmtpPasswordResetSender>());
        services.AddHostedService(provider => provider.GetRequiredService<SmtpPasswordResetSender>());
        return services;
    }
}

internal sealed class LogPasswordResetSender(ILogger<LogPasswordResetSender> logger) : IEmailSender<IamUser>
{
    public Task SendPasswordResetCodeAsync(IamUser user, string email, string resetCode)
    {
        logger.LogWarning("Password reset link: {Link}",
            $"{IamLoginPaths.ResetPassword}?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(resetCode)}");
        return Task.CompletedTask;
    }

    public Task SendPasswordResetLinkAsync(IamUser user, string email, string resetLink) => throw new NotSupportedException();
    public Task SendConfirmationLinkAsync(IamUser user, string email, string confirmationLink) => throw new NotSupportedException();
}

internal sealed class SmtpPasswordResetSender(IOptions<ConsoleSmtpOptions> smtp, ILogger<SmtpPasswordResetSender> logger)
    : BackgroundService, IEmailSender<IamUser>
{
    private readonly Channel<Message> _queue = Channel.CreateUnbounded<Message>(new() { SingleReader = true });

    public Task SendPasswordResetCodeAsync(IamUser user, string email, string resetCode)
    {
        var link = new Uri(new Uri(smtp.Value.PublicUrl!),
            $"{IamLoginPaths.ResetPassword}?userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(resetCode)}");
        return _queue.Writer.WriteAsync(new(user.Id, email, "Set your password", $"Set your password for {user.UserName}:\n\n{link.AbsoluteUri}")).AsTask();
    }

    public Task SendPasswordResetLinkAsync(IamUser user, string email, string resetLink) => throw new NotSupportedException();
    public Task SendConfirmationLinkAsync(IamUser user, string email, string confirmationLink) => throw new NotSupportedException();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                var options = smtp.Value;
                using var client = new SmtpClient(options.Host, options.Port) { EnableSsl = options.EnableSsl };
                if (options.UserName is { Length: > 0 })
                    client.Credentials = new NetworkCredential(options.UserName, options.Password);
                using var mail = new MailMessage(new MailAddress(options.From), new MailAddress(message.To))
                {
                    Subject = message.Subject, SubjectEncoding = Encoding.UTF8, Body = message.Body, BodyEncoding = Encoding.UTF8
                };
                await client.SendMailAsync(mail, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "The password message for account {UserId} was not sent.", message.UserId);
            }
        }
    }

    private sealed record Message(string UserId, string To, string Subject, string Body);
}
