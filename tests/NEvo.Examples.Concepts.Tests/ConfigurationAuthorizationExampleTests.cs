using FluentAssertions;
using FluentAssertions.LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Configuration;
using Shop.Configuration.Authorization;
using Shop.Configuration.Persistence;
using Shop.Configuration.UseCases;
using Shop.Hosts;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>The messages of Configuration on a host that checks their permissions. Anna holds none of them.</summary>
public sealed class ConfigurationAuthorizationExampleTests : IAsyncDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-config-authorization-{Guid.NewGuid():N}.db");
    private readonly WebApplication _app;

    public ConfigurationAuthorizationExampleTests()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ConnectionStrings:Config"] = $"Data Source={_path};Pooling=False;Default Timeout=10";
        ConfigurationHost.Configure(builder);
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddTransactionalMessaging();
        builder.Services.AddNevoAuthorization(auth => auth
            .AddPermission<ManageConfiguration>()
            .AddMessageAuthorization()
            .UseLocalRoles(_ => { }));
        builder.Services.AddConfiguration();
        _app = builder.Build();

        using var scope = _app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ConfigDbContext>().Database.EnsureCreated();
    }

    [Fact]
    public async Task RotateApiKey_CallerWithoutThePermission_IsDeniedAndStoresNoKey()
    {
        // Arrange
        using var anna = _app.Services.GetRequiredService<IExecutionIdentityScope>()
            .Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "anna")));
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new RotateApiKey("billing"), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        (await db.Settings.CountAsync()).Should().Be(0);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
    }
}
