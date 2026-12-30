using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using NEvo.Messaging.Outbox;

namespace NEvo.Ddd.EventSourcing.Tests;

/// <summary>D36, F41: the mappings of a base class apply to the aggregate; those of a state are refused.</summary>
public class MappingInheritanceTests
{
    private record Note(string Text) : Event;

    private record PaperNote(string Text) : Event;

    private sealed class DocumentNotes : IIntegrationEventMapper<EditableDocument>
    {
        public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [];
    }

    public abstract class Paper(Guid id) : IAggregateRoot<Guid>
    {
        public Guid Id { get; } = id;
    }

    public record WriteMemo(Guid MemoId) : Command, IAggregateCommand<Memo, Guid>
    {
        public Guid StreamId => MemoId;
    }

    public record MemoWritten(Guid MemoId) : IAggregateEvent<Memo, Guid>
    {
        public Guid StreamId => MemoId;
    }

    public class Memo(Guid id) : Paper(id)
    {
        public static Either<Exception, IEnumerable<MemoWritten>> Write(WriteMemo command)
            => new[] { new MemoWritten(command.MemoId) };

        public static Memo Apply(MemoWritten written) => new(written.MemoId);
    }

    /// <summary>A state that also collects events, so an aggregate-aware mapper can be registered for it.</summary>
    private sealed class SealedMemo(Guid id) : Memo(id), IDomainEventSource
    {
        public IReadOnlyList<IDomainEvent> DomainEvents => [];

        public IReadOnlyList<IDomainEvent> TakeDomainEvents() => [];
    }

    private sealed class SealedMemoNotes : IAggregateIntegrationEventMapper<SealedMemo>
    {
        public IEnumerable<Event> Map(SealedMemo aggregate, IReadOnlyList<IDomainEvent> raised) => [];
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<Event> Published { get; } = [];

        public Task<Either<Exception, Unit>> PublishAsync(Event @event, CancellationToken cancellationToken)
        {
            Published.Add(@event);
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    private readonly RecordingPublisher _publisher = new();

    private static void Mapping(IServiceCollection services)
        => services.AddIntegrationEventMapping<EditableDocument, DocumentCreated, Note>(e => new(e.Data));

    private static void Mapper(IServiceCollection services)
        => services.AddIntegrationEventMapper<EditableDocument, DocumentNotes>();

    private void Register(IServiceCollection services, Type aggregate, Action<IServiceCollection> configure)
    {
        services.AddMessages();
        services.AddCommands();
        services.AddEventSourcing(aggregate);
        services.AddSingleton<IEventPublisher>(_publisher);
        configure(services);
    }

    private IHost BuildHost(Action<IServiceCollection> configure, Type? aggregate = null)
    {
        var builder = Host.CreateApplicationBuilder();
        Register(builder.Services, aggregate ?? typeof(Document), configure);
        return builder.Build();
    }

    [Fact]
    public async Task Send_BaseClassAndAggregateRegistrations_AnnouncesTheBaseClassFirst()
    {
        // arrange
        using var host = BuildHost(
            services => services
                .AddIntegrationEventMapping<Memo, MemoWritten, Note>(_ => new("memo"))
                .AddIntegrationEventMapping<Paper, MemoWritten, PaperNote>(_ => new("paper")),
            typeof(Memo));
        await host.StartAsync();
        await using var scope = host.Services.CreateAsyncScope();

        // act
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>()
            .DispatchAsync(new WriteMemo(Guid.NewGuid()), CancellationToken.None);

        // assert
        result.Should().BeRight();
        _publisher.Published.Select(published => published.GetType()).Should().Equal(typeof(PaperNote), typeof(Note));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_RegistrationForAState_NamesTheAggregate(bool mapper)
    {
        // arrange
        using var host = BuildHost(mapper ? Mapper : Mapping);

        // act
        var start = () => host.StartAsync();

        // assert
        (await start.Should().ThrowAsync<DomainEventConfigurationException>())
            .Which.Message.Should().ContainAll(
                typeof(EditableDocument).FullName, $"Register it for '{typeof(Document).FullName}'");
    }

    [Fact]
    public async Task Start_AggregateMapperForAState_NamesTheAggregate()
    {
        // arrange
        using var host = BuildHost(
            services => services.AddAggregateIntegrationEventMapper<SealedMemo, SealedMemoNotes>(), typeof(Memo));

        // act
        var start = () => host.StartAsync();

        // assert
        (await start.Should().ThrowAsync<DomainEventConfigurationException>())
            .Which.Message.Should().ContainAll(nameof(SealedMemoNotes), $"Register it for '{typeof(Memo).FullName}'");
    }

    [Fact]
    public async Task Send_AggregateMapperForAStateWithoutGenericHost_FailsAndStoresNothing()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddLogging();
        Register(services, typeof(Memo), s => s.AddAggregateIntegrationEventMapper<SealedMemo, SealedMemoNotes>());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var id = Guid.NewGuid();

        // act
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>()
            .DispatchAsync(new WriteMemo(id), CancellationToken.None);

        // assert
        result.Should().BeLeft().Which.Should().BeOfType<DomainEventConfigurationException>()
            .Which.Message.Should().Contain(nameof(SealedMemoNotes));
        var stored = await scope.ServiceProvider.GetRequiredService<IAggregateRepository>()
            .LoadAggregateAsync<Memo, Guid>(id, CancellationToken.None);
        stored.Should().BeRight().Which.Should().BeNone();
    }

    [Fact]
    public async Task Start_StateRegistrationAndAnotherMistake_ReportsTheOtherMistakeFirst()
    {
        // arrange
        using var host = BuildHost(services =>
        {
            Mapping(services);
            services.Configure<OutboxDeliveryOptions>(o => o.Route(typeof(DocumentCreated), "elsewhere"));
        });

        // act
        var start = () => host.StartAsync();

        // assert
        (await start.Should().ThrowAsync<DomainEventConfigurationException>())
            .Which.Message.Should().Contain("outbox has a route");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Send_RegistrationForAStateWithoutGenericHost_FailsAndStoresNothing(bool mapper)
    {
        // arrange
        var services = new ServiceCollection();
        services.AddLogging();
        Register(services, typeof(Document), mapper ? Mapper : Mapping);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var id = Guid.NewGuid();

        // act
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>()
            .DispatchAsync(new CreateDocument(id, "Data"), CancellationToken.None);

        // assert
        result.Should().BeLeft().Which.Should().BeOfType<DomainEventConfigurationException>()
            .Which.Message.Should().Contain(typeof(EditableDocument).FullName);
        var stored = await scope.ServiceProvider.GetRequiredService<IAggregateRepository>()
            .LoadAggregateAsync<Document, Guid>(id, CancellationToken.None);
        stored.Should().BeRight().Which.Should().BeNone();
        _publisher.Published.Should().BeEmpty();
    }
}
