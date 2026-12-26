using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transporting;
using NEvo.Web.Client;

namespace NEvo.Messaging.Web.Tests;

/// <summary>A query that another host answers gives the caller what it gives in process.</summary>
public sealed class QueriesOverRestTests
{
    public enum Kind { Single, Suite }

    public record Room(Guid Id, string Name, Kind Kind, decimal? Price, IReadOnlyList<string> Tags);

    public record GetRoom(string What) : Query<Room>;

    public record GetRooms(int Count) : Query<IReadOnlyList<Room>>;

    public record Unlisted : Query<string>;

    private static Room ARoom(int number)
        => new(new Guid(number, 0, 0, new byte[8]), $"Pokój {number}", Kind.Suite, 12.50m, ["sea", "quiet"]);

    public class GetRoomHandler : IQueryHandler<GetRoom, Room>
    {
        public Task<Either<Exception, Room>> HandleAsync(GetRoom query, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            Either<Exception, Room> result = query.What switch
            {
                "refused" => new MessageRefusedException("room.not-available", "taken"),
                "not-found" => new ResourceNotFoundException("gone"),
                "null" => Either<Exception, Room>.Right(null!),
                _ => ARoom(1)
            };
            return Task.FromResult(result);
        }
    }

    public class GetRoomsHandler : IQueryHandler<GetRooms, IReadOnlyList<Room>>
    {
        public Task<Either<Exception, IReadOnlyList<Room>>> HandleAsync(GetRooms query, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, IReadOnlyList<Room>>>(Enumerable.Range(1, query.Count).Select(ARoom).ToList());
    }

    public class UnlistedHandler : IQueryHandler<Unlisted, string>
    {
        public Task<Either<Exception, string>> HandleAsync(Unlisted query, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, string>>("local");
    }

    // Options of a host that must not change how a result is written.
    private static void OwnJsonOptions(IServiceCollection services) => services.ConfigureHttpJsonOptions(o =>
    {
        o.SerializerOptions.PropertyNamingPolicy = null;
        o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.SerializerOptions.NumberHandling = JsonNumberHandling.WriteAsString;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Query_GivesTheSameResult_InProcessAndFromAnotherHost(bool ownJsonOptions)
    {
        await using var receiver = await Receiver(ownJsonOptions ? OwnJsonOptions : null);
        await using var remote = Caller(Address(receiver), typeof(GetRoom), typeof(GetRooms));
        await using var local = InProcess();

        var one = Right(await Ask(remote, new GetRoom("one")));
        var many = Right(await Ask(remote, new GetRooms(3)));

        one.Should().BeEquivalentTo(Right(await Ask(local, new GetRoom("one"))));
        many.Should().HaveCount(3).And.BeEquivalentTo(Right(await Ask(local, new GetRooms(3))), o => o.WithStrictOrdering());
        Right(await Ask(remote, new GetRooms(0))).Should().BeEmpty();
    }

    [Fact]
    public async Task Result_IsWrittenAsWebJson_WhateverTheHostConfigures()
    {
        await using var receiver = await Receiver(OwnJsonOptions);
        using var http = new HttpClient { BaseAddress = Address(receiver) };

        var response = await http.PostAsJsonAsync("dispatch", Envelope(receiver, new GetRoom("one")));

        (await response.Content.ReadAsStringAsync()).Should().Be(JsonSerializer.Serialize(ARoom(1), JsonSerializerOptions.Web));
    }

    [Fact]
    public async Task QueryThatIsNotRegistered_StaysInProcess()
    {
        // Nothing listens there: a call over REST could not answer.
        await using var caller = Caller(new Uri("http://127.0.0.1:1"), [typeof(GetRoom)], o => o.Handlers.Add(typeof(UnlistedHandler)));

        Right(await Ask(caller, new Unlisted())).Should().Be("local");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispatch_RefusesAQueryThatIsNotListed(bool othersListed)
    {
        await using var receiver = await Receiver(accept: othersListed ? null : _ => { });
        await using var caller = Caller(Address(receiver), typeof(Unlisted));

        var error = Left(await Ask(caller, new Unlisted()));

        var response = error.Should().BeOfType<HttpResponseException>().Which;
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Body.Should().Contain("\"nevoOutcome\":\"failed\"").And.NotContain("local");
    }

    [Theory]
    [InlineData("refused", typeof(MessageRefusedException))]
    [InlineData("not-found", typeof(ResourceNotFoundException))]
    public async Task RefusalAndNotFound_ReachTheCaller(string what, Type type)
    {
        await using var receiver = await Receiver();
        await using var remote = Caller(Address(receiver), typeof(GetRoom));
        await using var local = InProcess();

        var error = Left(await Ask(remote, new GetRoom(what)));
        var inProcess = Left(await Ask(local, new GetRoom(what)));

        error.Should().BeOfType(type).And.BeOfType(inProcess.GetType());
        error.Message.Should().Be(inProcess.Message);
    }

    [Fact]
    public async Task NoAnswer_ReachesTheCaller()
    {
        await using var caller = Caller(new Uri("http://127.0.0.1:1"), typeof(GetRoom));

        Left(await Ask(caller, new GetRoom("one"))).Should().BeOfType<MessageReceiverUnavailableException>()
            .Which.Reached.Should().BeFalse();
    }

    [Fact]
    public async Task CancelledQuery_GivesOperationCanceledException()
    {
        await using var caller = Caller(new Uri("http://127.0.0.1:1"), typeof(GetRoom));

        Left(await Ask(caller, new GetRoom("one"), new CancellationToken(canceled: true)))
            .Should().BeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public async Task NullResult_GivesLeft_OnBothWays()
    {
        await using var receiver = await Receiver();
        await using var remote = Caller(Address(receiver), typeof(GetRoom));
        await using var local = InProcess();

        (await Ask(local, new GetRoom("null"))).IsLeft.Should().BeTrue();
        Left(await Ask(remote, new GetRoom("null"))).Should().BeOfType<HttpResponseException>();
    }

    // Also an answer that no NEvo handler wrote.
    [Theory]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("<html>")]
    public async Task SuccessAnswerWithoutAResult_GivesLeft(string body)
    {
        await using var other = Build();
        other.MapPost("/dispatch", () => Results.Content(body, "application/json", Encoding.UTF8));
        await other.StartAsync();
        await using var caller = Caller(Address(other), typeof(GetRoom));

        (await Ask(caller, new GetRoom("one"))).IsLeft.Should().BeTrue();
    }

    public record WithOption(Option<string> Name);
    public record WithEither(Either<string, int> Value);
    public record NullableOption(Option<int>? Count);
    public interface IBase { Option<string> Name { get; } }
    public interface IDerived : IBase;

    public record Result<TResult> : Query<TResult>;

    public static TheoryData<Action<MessagesEndpointOptions>, string> CannotTravel => new()
    {
        // The result.
        { Accept<Option<string>>(), "Option<String>" },
        { Accept<Either<string, int>>(), "Either<String, Int32>" },
        // Its elements.
        { Accept<IReadOnlyList<Option<string>>>(), "Option<String>" },
        { Accept<Either<string, int>[]>(), "Either<String, Int32>" },
        { Accept<Dictionary<string, Option<int>>>(), "Option<Int32>" },
        // Public properties of the result and of its elements.
        { Accept<WithOption>(), "WithOption.Name is Option<String>" },
        { Accept<WithEither>(), "WithEither.Value is Either<String, Int32>" },
        { Accept<NullableOption>(), "NullableOption.Count" },
        { Accept<IDerived>(), "Name is Option<String>" },
        { Accept<IReadOnlyList<WithOption>>(), "WithOption.Name is Option<String>" },
        { Accept<List<WithEither>>(), "WithEither.Value is Either<String, Int32>" },
        { Accept<Dictionary<string, WithOption>>(), "WithOption.Name is Option<String>" },
    };

    private static Action<MessagesEndpointOptions> Accept<TResult>() => o => o.AcceptQuery<Result<TResult>, TResult>();

    [Theory]
    [MemberData(nameof(CannotTravel))]
    public async Task ResultWithOptionOrEither_StopsTheStart(Action<MessagesEndpointOptions> accept, string reason)
    {
        await using var app = Build();

        var map = () => app.MapMessagesEndpoints(accept);

        map.Should().Throw<InvalidOperationException>()
            .WithMessage("AcceptQuery<*")
            .Which.Message.Should().Contain(reason).And.Contain("Option and Either are not supported");
    }

    [Fact]
    public async Task PlainResults_AreAccepted()
    {
        await using var app = Build();

        var map = () => app.MapMessagesEndpoints(o => o
            .AcceptQuery<GetRoom, Room>()
            .AcceptQuery<GetRooms, IReadOnlyList<Room>>()
            .AcceptQuery<Result<string>, string>()
            .AcceptQuery<Result<int?>, int?>()
            .AcceptQuery<Result<Dictionary<string, Room>>, Dictionary<string, Room>>());

        map.Should().NotThrow();
    }

    private static WebApplication Build(Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        configure?.Invoke(builder.Services);
        return builder.Build();
    }

    private static async Task<WebApplication> Receiver(
        Action<IServiceCollection>? configure = null,
        Action<MessagesEndpointOptions>? accept = null)
    {
        var app = Build(services =>
        {
            Handlers(services);
            configure?.Invoke(services);
        });
        app.MapMessagesEndpoints(accept ?? (o => o
            .AcceptQuery<GetRoom, Room>()
            .AcceptQuery<GetRooms, IReadOnlyList<Room>>()), "");
        await app.StartAsync();
        return app;
    }

    private static Uri Address(WebApplication app) => new(app.Urls.First());

    private static void Handlers(IServiceCollection services)
    {
        services.AddMessages();
        services.AddQueries();
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(GetRoomHandler));
            o.Handlers.Add(typeof(GetRoomsHandler));
            o.Handlers.Add(typeof(UnlistedHandler));
        });
    }

    private static ServiceProvider InProcess()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        Handlers(services);
        return services.BuildServiceProvider();
    }

    private static ServiceProvider Caller(Uri address, params Type[] queries) => Caller(address, queries, null);

    private static ServiceProvider Caller(Uri address, Type[] queries, Action<MessageHandlerExtractorConfiguration>? handlers)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMessages();
        services.AddQueries();
        services.Configure<MessageHandlerExtractorConfiguration>(o => handlers?.Invoke(o));
        services.AddRestMessageDispatcher(c =>
        {
            c.Name = "rooms";
            c.BaseAddress = address;
        }, queries);
        return services.BuildServiceProvider();
    }

    private static MessageEnvelopeDto Envelope(WebApplication app, IMessage message)
        => app.Services.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, new MessageContextHeaders()))
            .Match(Right: dto => dto, Left: ex => throw ex);

    private static async Task<Either<Exception, TResult>> Ask<TResult>(ServiceProvider provider, Query<TResult> query, CancellationToken cancellationToken = default)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(query, cancellationToken);
    }

    private static TResult Right<TResult>(Either<Exception, TResult> result)
        => result.Match(Right: value => value, Left: ex => throw new InvalidOperationException("Left", ex));

    private static Exception Left<TResult>(Either<Exception, TResult> result)
        => result.Match(Right: _ => throw new InvalidOperationException("Right"), Left: ex => ex);
}
