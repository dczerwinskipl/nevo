extern alias ServiceB;

using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ServiceB::NEvo.ExampleApp.ServiceB.Api.Database;
using ServiceB::NEvo.ExampleApp.ServiceB.Api.ExampleDomain;

namespace NEvo.ExampleApp.Tests;

/// <summary>The ServiceB example host with its launch profile, on SQLite; it validates the tokens of the in-test identity host.</summary>
public sealed class ServiceBHost(ExampleIdentityHost identity) : WebApplicationFactory<ServiceBCommand>
{
    private readonly SqliteTestDatabase _database = new("serviceb");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in ExampleRepository.LaunchProfile("NEvo.ExampleApp.ServiceB.Api", "NEvo.ExampleApp.ServiceB.Api"))
            builder.UseSetting(key, value);
        builder.UseEnvironment(Environments.Development);
        builder.UseSetting("ConnectionStrings:ServiceBSql", "Server=unused;Database=unused");
        builder.ConfigureTestServices(services =>
        {
            _database.Replace<ExampleDbContext>(services);
            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o => o.BackchannelHttpHandler = identity.Handler());
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExampleDbContext>().Database.EnsureCreated();
        return host;
    }

    public HttpClient Client(string? token)
    {
        var client = CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>How many commands were handled: the handler inbox has one row for each.</summary>
    public async Task<int> HandledAsync()
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ExampleDbContext>().InboxProcessedHandlers.CountAsync();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _database.Dispose();
    }
}
