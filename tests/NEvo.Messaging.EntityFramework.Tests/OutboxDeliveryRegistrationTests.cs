using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Configurations;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Publishing.External;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class OutboxDeliveryRegistrationTests
{
    private sealed class OwnStrategy : IExternalMessagePublishStrategy
    {
        public Task<Either<Exception, Unit>> PublishAsync(IMessage message, IMessageContext messageContext, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class OwnStore : IOutboxDeliveryStore
    {
        public Task<Either<Exception, Unit>> SaveAsync(MessageEnvelopeDto message, IReadOnlyCollection<string> receivers, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, IReadOnlyList<OutboxDelivery>>> LeaseAsync(IReadOnlyCollection<string> receivers, int count, TimeSpan duration, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, bool>> CompleteAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, bool>> ReleaseAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, bool>> DeferAsync(OutboxDelivery delivery, string error, DateTime retryAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, bool>> FailAsync(OutboxDelivery delivery, string error, DateTime? retryAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, IReadOnlyList<UndeliveredEvent>>> GetUndeliveredAsync(int count, string? receiver = null, string? key = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, bool>> RetryAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, bool>> DiscardAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>The mapping of the former version: the key of a message is the message alone.</summary>
    private sealed class OldKeyDbContext(DbContextOptions<OldKeyDbContext> options) : DbContext(options), IOutboxDbContext
    {
        public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyOutboxConfiguration();
            modelBuilder.Entity<OutboxMessage>().HasKey(x => x.MessageId);
        }
    }

    [Theory]
    [InlineData("alone")]
    [InlineData("AddOutbox first")]
    [InlineData("AddOutbox after")]
    [InlineData("AddEntityFrameworkOutbox first")]
    public void TheDeliveryStrategyIsTheExternalOne_WhateverTheOrderOfTheCalls(string order)
    {
        var services = new ServiceCollection();
        if (order == "AddOutbox first")
            services.AddOutbox();
        if (order == "AddEntityFrameworkOutbox first")
            services.AddEntityFrameworkOutbox<OrdersMessagingDbContext>();
        services.AddEntityFrameworkOutboxDelivery<OrdersMessagingDbContext>();
        if (order == "AddOutbox after")
            services.AddOutbox();

        services.Where(d => d.ServiceType == typeof(IExternalMessagePublishStrategy)).Should().ContainSingle()
            .Which.ImplementationType!.Name.Should().Be("OutboxDeliveryPublishStrategy");
        services.Should().ContainSingle(d => d.ServiceType == typeof(IOutboxDeliveryStore));
        services.Should().ContainSingle(d => d.ServiceType == typeof(IMessageOutbox));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOwnStrategyAndStoreRegisteredFirstAreKept(bool withAddOutbox)
    {
        var store = new OwnStore();
        var services = new ServiceCollection();
        services.AddScoped<IExternalMessagePublishStrategy, OwnStrategy>();
        services.AddSingleton<IOutboxDeliveryStore>(store);
        if (withAddOutbox)
            services.AddOutbox();
        services.AddEntityFrameworkOutboxDelivery<OrdersMessagingDbContext>();

        services.Where(d => d.ServiceType == typeof(IExternalMessagePublishStrategy)).Should().ContainSingle()
            .Which.ImplementationType.Should().Be<OwnStrategy>();
        services.Where(d => d.ServiceType == typeof(IOutboxDeliveryStore)).Should().ContainSingle()
            .Which.ImplementationInstance.Should().BeSameAs(store);
    }

    [Fact]
    public async Task TheHostStarts_WithTheDefaults()
    {
        using var host = Build<OrdersMessagingDbContext>(null);

        await host.StartAsync();
        await host.StopAsync();
    }

    [Theory]
    [InlineData(nameof(OutboxDeliveryOptions.LeaseDuration), 0)]
    [InlineData(nameof(OutboxDeliveryOptions.LeaseDuration), -1)]
    [InlineData(nameof(OutboxDeliveryOptions.BatchSize), 0)]
    [InlineData(nameof(OutboxDeliveryOptions.BatchSize), -1)]
    [InlineData(nameof(OutboxDeliveryOptions.MaxAttempts), 0)]
    [InlineData(nameof(OutboxDeliveryOptions.MaxAttempts), -1)]
    public async Task TheHostDoesNotStart_WhenASettingIsNotPositive(string setting, int value)
    {
        using var host = Build<OrdersMessagingDbContext>(o =>
        {
            switch (setting)
            {
                case nameof(OutboxDeliveryOptions.LeaseDuration): o.LeaseDuration = TimeSpan.FromSeconds(value); break;
                case nameof(OutboxDeliveryOptions.BatchSize): o.BatchSize = value; break;
                default: o.MaxAttempts = value; break;
            }
        });

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message.Should().Contain(setting);
    }

    [Fact]
    public async Task TheHostDoesNotStart_WithTheFormerKeyOfTheOutbox()
    {
        using var host = Build<OldKeyDbContext>(null);

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message.Should().Contain("MessageId and Receiver");
    }

    private static IHost Build<TDbContext>(Action<OutboxDeliveryOptions>? configure) where TDbContext : DbContext, IOutboxDbContext
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Services.AddDbContext<TDbContext>(o => o.UseSqlite(new SqliteConnection("Data Source=:memory:")));
        builder.Services.AddEntityFrameworkMessageTransactions<TDbContext>();
        builder.Services.AddEntityFrameworkOutboxDelivery<TDbContext>(configure);
        return builder.Build();
    }
}
