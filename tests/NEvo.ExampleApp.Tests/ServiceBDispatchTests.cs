extern alias ServiceB;

using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Transporting;
using ServiceB::NEvo.ExampleApp.ServiceB.Api.ExampleDomain;
using Xunit;

namespace NEvo.ExampleApp.Tests;

/// <summary>ServiceB's <c>/dispatch</c>: only the service principal of ServiceA may run its command.</summary>
public sealed class ServiceBDispatchTests : IAsyncLifetime
{
    private ExampleIdentityHost _identity = default!;
    private ServiceBHost _serviceB = default!;

    public async Task InitializeAsync()
    {
        _identity = await ExampleIdentityHost.StartAsync();
        _serviceB = new ServiceBHost(_identity);
    }

    public async Task DisposeAsync()
    {
        await _serviceB.DisposeAsync();
        await _identity.DisposeAsync();
    }

    [Fact]
    public async Task Dispatch_needs_a_token_and_the_permission_of_the_service()
    {
        await _identity.SetPasswordAsync("admin");
        var user = await _identity.PasswordTokenAsync("admin");

        (await DispatchAsync(null)).Should().Be(HttpStatusCode.Unauthorized);
        (await DispatchAsync(user)).Should().Be(HttpStatusCode.Forbidden);
        (await _serviceB.HandledAsync()).Should().Be(0);

        (await DispatchAsync(await _identity.ServiceTokenAsync())).Should().Be(HttpStatusCode.OK);
        (await _serviceB.HandledAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ServiceA_calls_it_with_its_own_client_credentials()
    {
        await using var serviceA = new ServiceAHost("local-roles", _identity, serviceB: _serviceB,
            settings: ("ServiceB:ClientSecret", ExampleIdentityHost.ServiceASecret));

        var response = await serviceA.Client(serviceA.Token("anna")).PostAsJsonAsync("/api/world", new { foo = "hello from A" });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await _serviceB.HandledAsync()).Should().Be(1);
    }

    private async Task<HttpStatusCode> DispatchAsync(string? token)
    {
        using var scope = _serviceB.Services.CreateScope();
        var envelope = scope.ServiceProvider.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(new ServiceBCommand("hello"), new MessageContextHeaders()))
            .Match(dto => dto, error => throw error);
        return (await _serviceB.Client(token).PostAsJsonAsync("/api/messages/dispatch", envelope)).StatusCode;
    }
}
