using LanguageExt;
using NEvo.ExampleApp.ServiceA.Api.Database;
using NEvo.Iam;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework;
using NEvo.Messaging.Handling;

namespace NEvo.ExampleApp.ServiceA.Api.Iam;

/// <summary>
/// The inbox of the business database. It leaves out the messages of NEvo.Iam: they commit in the IAM database, so a row here could not be
/// atomic with them, and the inbox would refuse to join their transaction. Every IAM request of this host arrives once, over HTTP.
/// </summary>
internal sealed class BusinessInbox(EntityFrameworkMessageInbox inbox) : IMessageInbox
{
    public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => IsIam(message) ? Never : inbox.IsAlreadyProcessedAsync(message, context, cancellationToken);

    public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => IsIam(message) ? Never : inbox.IsAlreadyProcessedAsync(handler, message, context, cancellationToken);

    public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => IsIam(message) ? Nothing : inbox.RegisterProcessedAsync(message, context, cancellationToken);

    public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => IsIam(message) ? Nothing : inbox.RegisterProcessedAsync(handler, message, context, cancellationToken);

    private static Task<Either<Exception, bool>> Never => Task.FromResult(Either<Exception, bool>.Right(false));

    private static Task<Either<Exception, Unit>> Nothing => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));

    private static bool IsIam(IMessage message) => message.GetType().Assembly == typeof(IamPersistence).Assembly;
}

public static class BusinessInboxExtensions
{
    /// <summary>Embedded IAM: register before <c>AddEntityFrameworkInbox</c>, which keeps an inbox that is already registered.</summary>
    public static IServiceCollection AddBusinessInbox(this IServiceCollection services)
        => services.AddScoped<IMessageInbox>(sp => new BusinessInbox(new EntityFrameworkMessageInbox(
            sp.GetRequiredService<ExampleDbContext>(), sp.GetService<NEvo.EntityFramework.Transactions.IEfTransactionCoordinator>())));
}
