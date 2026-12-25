using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Booking.Tests.Services;

internal enum Answer
{
    Arrives,

    /// <summary>The receiver handles the message, and its answer does not come back.</summary>
    Lost,

    /// <summary>The receiver handles the message, and the sender waits until it gives up.</summary>
    Never
}

/// <summary>A message as one request carried it to <c>/dispatch</c>.</summary>
internal sealed record SentMessage(Guid MessageId, string Type, string Body);

/// <summary>
/// The connection of one service to Availability. It sits in the HTTP client inside the resilience handler, so every repetition
/// passes it. A test loses an answer only after the receiver has handled the message with success.
/// </summary>
internal sealed class Network
{
    private readonly ConcurrentQueue<SentMessage> _sent = new();

    /// <summary>What happens to the answer of a message, by the name of its type. Null: every answer arrives.</summary>
    public Func<string, Answer>? Rule { get; set; }

    /// <summary>Every request, repetitions included.</summary>
    public IReadOnlyList<SentMessage> Sent => [.. _sent];

    public IReadOnlyList<SentMessage> SentOf(string type) => [.. _sent.Where(m => m.Type == type)];

    public void Use(IServiceCollection services) =>
        services.AddHttpClient("availability").AddHttpMessageHandler(() => new Tap(this));

    private sealed class Tap(Network network) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var envelope = JsonDocument.Parse(body);
            var type = envelope.RootElement.GetProperty("MessageType").GetString()!.Split(',')[0].Split('.')[^1];
            network._sent.Enqueue(new(envelope.RootElement.GetProperty("MessageId").GetGuid(), type, body));

            var response = await base.SendAsync(request, cancellationToken);
            var answer = network.Rule?.Invoke(type) ?? Answer.Arrives;
            if (answer == Answer.Arrives || !response.IsSuccessStatusCode)
            {
                return response;
            }

            response.Dispose();
            if (answer == Answer.Never)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            throw new HttpRequestException($"The test loses the answer to {type}.");
        }
    }
}

/// <summary>The connection of a service to the identity host, where it gets a token before every message.</summary>
internal sealed class IdentityConnection
{
    public enum State { Up, Down, Slow }

    public State Now { get; set; }

    public void Use(IServiceCollection services) =>
        services.AddHttpClient(BookingServiceCalls.TokenClient).AddHttpMessageHandler(() => new Tap(this));

    private sealed class Tap(IdentityConnection connection) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (connection.Now == State.Slow)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return connection.Now == State.Down
                ? throw new HttpRequestException("The test stops the identity host.")
                : await base.SendAsync(request, cancellationToken);
        }
    }
}
