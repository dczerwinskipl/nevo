extern alias Identity;

using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Identity::NEvo.Booking.Identity.Api;
using NEvo.Iam.Identity;
using Xunit;

namespace NEvo.Booking.Tests;

/// <summary>The sender of password links that <c>Example:Smtp</c> turns on.</summary>
public sealed class PasswordMailTests
{
    [Theory]
    [InlineData("en,pl;q=0.5", "account anna", "60 minutes")]
    [InlineData("pl-PL,en;q=0.5", "konta anna", "60 min.")]
    public async Task PasswordMail_WithAServer_LinksToThePublicAddressWithTheToken(string language, string account, string lifetime)
    {
        // Arrange
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        await using var services = Services(((IPEndPoint)server.LocalEndpoint).Port);
        var sender = services.GetRequiredService<IHostedService>();
        await sender.StartAsync(default);
        services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { Request = { Headers = { AcceptLanguage = language } } };

        // Act
        // Returns before the server accepted anything.
        await services.GetRequiredService<IEmailSender<IamUser>>()
            .SendPasswordResetCodeAsync(new IamUser("anna") { Id = "a/1" }, "anna@example.test", "to+ken/==");

        var (recipient, text) = await ReceiveAsync(server).WaitAsync(TimeSpan.FromSeconds(10));
        await sender.StopAsync(default);

        // Assert
        recipient.Should().Contain("<anna@example.test>");
        text.Split('\n').Select(line => line.Trim()).Should().Contain("https://id.example.test/Account/ResetPassword?userId=a%2F1&token=to%2Bken%2F%3D%3D");
        text.Should().Contain(account).And.Contain(lifetime);
    }

    [Fact]
    public void PasswordMail_WithoutAServer_GoesToTheLogOnlyInDevelopment()
    {
        // Act & Assert
        Sender(Environments.Development).Should().NotBeNull();
        Sender(Environments.Production).Should().BeNull();

        static object? Sender(string environment)
        {
            var services = new ServiceCollection().AddLogging();
            services.AddPasswordMail(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = environment });
            return services.BuildServiceProvider().GetService<IEmailSender<IamUser>>();
        }
    }

    private static ServiceProvider Services(int port)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Example:Smtp:Host"] = "127.0.0.1",
            ["Example:Smtp:Port"] = $"{port}",
            ["Iam:Identity:Issuer"] = "https://id.example.test/"
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddPasswordMail(configuration, new HostingEnvironment { EnvironmentName = Environments.Production });
        return services.BuildServiceProvider();
    }

    /// <summary>One conversation with an SMTP client, as much as a single message needs.</summary>
    private static async Task<(string Recipient, string Text)> ReceiveAsync(TcpListener server)
    {
        using var connection = await server.AcceptTcpClientAsync();
        using var reader = new StreamReader(connection.GetStream(), Encoding.ASCII);
        await using var writer = new StreamWriter(connection.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 test");
        var recipient = "";
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("RCPT", StringComparison.OrdinalIgnoreCase))
                recipient = line;
            if (!line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
            {
                await writer.WriteLineAsync("250 ok");
                continue;
            }

            await writer.WriteLineAsync("354 go on");
            while (await reader.ReadLineAsync() is { Length: > 0 }) { }   // headers
            var body = new StringBuilder();
            while (await reader.ReadLineAsync() is { } part && part != ".")
                body.Append(part);
            await writer.WriteLineAsync("250 ok");
            return (recipient, Encoding.UTF8.GetString(Convert.FromBase64String(body.ToString())));
        }

        throw new InvalidOperationException("The client sent no message.");
    }
}
