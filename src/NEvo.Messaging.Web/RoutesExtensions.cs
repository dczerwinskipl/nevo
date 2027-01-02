using System.Linq.Expressions;
using System.Reflection;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Exceptions;
using NEvo.Messaging.Transporting;
using NEvo.Messaging.Web;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace Microsoft.AspNetCore.Routing
{
    public static class RoutesExtensions
    {
        public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, string prefix = MessagesEndpoint.DefaultPrefix) where T : IEndpointRouteBuilder
            => routeBuilder.MapMessagesEndpoints(_ => { }, prefix);

        public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, Action<MessagesEndpointOptions> configure, string prefix = MessagesEndpoint.DefaultPrefix) where T : IEndpointRouteBuilder
        {
            // Read now, so that a query result that cannot travel stops the start.
            var options = new MessagesEndpointOptions();
            configure(options);

            var group = routeBuilder.MapGroup(prefix);

            group.MapPost("/dispatch", async (
                MessageEnvelopeDto dto,
                IMessageEnvelopeMapper mapper,
                IMessageProcessor messageProcessor,
                IMessageContextAccessor messageContextAccessor,
                IMessageContextProvider messageContextProvider,
                IInboundHeaderPolicy inboundHeaderPolicy,
                HttpContext httpContext,
                ILoggerFactory loggerFactory,
                CancellationToken cancellationToken) =>
            {
                var logger = loggerFactory.CreateLogger(typeof(RoutesExtensions));
                var isEvent = false;
                try
                {
                    var result = await mapper
                        .ToMessageEnvelope(dto)
                        .BindAsync(async envelope =>
                        {
                            isEvent = envelope.Message is Event;

                            // TODO - read headers from envelope
                            var context = messageContextAccessor.MessageContext ??= messageContextProvider.CreateContext();
                            var (headers, removed) = ReservedHeaders.Strip(envelope.Headers);
                            var admitted = inboundHeaderPolicy.Admit(removed, context);
                            if (admitted.IsLeft)
                            {
                                return admitted.Map(_ => Results.Empty);
                            }

                            foreach (var header in headers)
                            {
                                context.Headers.Add(header.Key, header.Value);
                            }

                            if (isEvent && options.RejectEventsWithoutHandler && !HasHandler(envelope.Message.GetType(), httpContext))
                            {
                                return new NoHandlerFoundException(envelope.Message.GetType());
                            }

                            var query = options.TryAnswerQuery(messageProcessor, envelope.Message, context, cancellationToken);
                            if (query is not null)
                            {
                                return await query;
                            }

                            var processed = await messageProcessor.ProcessMessageAsync(envelope.Message, context, cancellationToken);
                            return processed.Map(unit => Results.Ok(unit));
                        });

                    return result.Match(
                        Right: answer => answer,
                        Left: ex => DispatchProblem(ex, isEvent, httpContext, logger));
                }
                // An aborted request gets no answer: nobody waits for it.
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Dispatch of message {MessageId} of type {MessageType} threw an exception.", dto.MessageId, dto.MessageType);

                    return ThrownProblem(ex, isEvent, httpContext, logger);
                }
            });

            return group;
        }

        public static RouteHandlerBuilder MapCommandEndpoint<TCommand>(this IEndpointRouteBuilder routeBuilder, string routeName)
            where TCommand : Command
        {
            var handler = routeBuilder.MapPost(routeName, async (TCommand command, CancellationToken token, ICommandDispatcher commandDispatcher) =>
            {
                var result = await commandDispatcher.DispatchAsync(command, token);

                return result.ToHttpResult();
            });

            return handler;
        }

        public static RouteHandlerBuilder MapCommandEndpoint<TCommand, TResult>(this IEndpointRouteBuilder routeBuilder, string routeName)
            where TCommand : Command<TResult>
        {
            var handler = routeBuilder.MapPost(routeName, async (TCommand command, CancellationToken token, ICommandDispatcher commandDispatcher) =>
            {
                var result = await commandDispatcher.DispatchAsync(command, token);

                return result.ToHttpResult();
            });

            return handler;
        }

        public static RouteHandlerBuilder MapQueryEndpoint<TQuery, TResult>(this IEndpointRouteBuilder routeBuilder, string routeName)
            where TQuery : Query<TResult>
        {
            if (TryCreateParameterlessQueryFactory<TQuery, TResult>(out var createQuery))
            {
                return routeBuilder.MapGet(routeName, async (CancellationToken token, IQueryDispatcher queryDispatcher) =>
                {
                    var result = await queryDispatcher.DispatchAsync(createQuery(), token);

                    return result.ToHttpResult();
                });
            }

            var handler = routeBuilder.MapGet(routeName, async ([AsParameters] TQuery query, CancellationToken token, IQueryDispatcher queryDispatcher) =>
            {
                var result = await queryDispatcher.DispatchAsync(query, token);

                return result.ToHttpResult();
            });

            return handler;
        }

        private static bool TryCreateParameterlessQueryFactory<TQuery, TResult>(out Func<TQuery> createQuery)
            where TQuery : Query<TResult>
        {
            var queryType = typeof(TQuery);
            var ctor = queryType.GetConstructor(Type.EmptyTypes);
            var hasOwnProperties = queryType
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(property => property.DeclaringType != typeof(Message)
                                 && property.DeclaringType != typeof(Message<TResult>)
                                 && property.DeclaringType != typeof(Query<TResult>));

            if (ctor is null || hasOwnProperties)
            {
                createQuery = null!;
                return false;
            }

            createQuery = Expression.Lambda<Func<TQuery>>(Expression.New(ctor)).Compile();
            return true;
        }

        private static bool HasHandler(Type messageType, HttpContext httpContext)
            => httpContext.RequestServices.GetRequiredService<IMessageHandlerRegistry>().GetMessageHandlers(messageType).Any();

        // Handlers of an event return their errors inside an AggregateException, so an event has no other outcome than these two.
        private static IResult DispatchProblem(Exception exception, bool isEvent, HttpContext httpContext, ILogger logger)
        {
            var outcome = TransientFailures.IsTransient(exception, error => IsTransientForProvider(error, httpContext, logger))
                ? "unavailable"
                : HttpResults.Failed;

            return isEvent
                ? HttpResults.Problem(exception, StatusCodes.Status500InternalServerError, outcome)
                : HttpResults.ToProblem(exception, outcome);
        }

        // A provider that cannot be built or asked must not replace the answer about the error of the message.
        private static bool IsTransientForProvider(Exception error, HttpContext httpContext, ILogger logger)
        {
            try
            {
                // Processing has ended before the endpoint looks at the error.
                return httpContext.RequestServices.GetService<ITransactionProvider>()
                    ?.IsTransientFailure(error, TransactionCompletionState.RolledBack) == true;
            }
            catch (Exception providerError)
            {
                logger.LogError(providerError, "The transaction provider could not say whether an error is transient.");
                return false;
            }
        }

        // A thrown exception was a 500 before /dispatch answered it, and stays one. Only a refusal and a conflict have their own status.
        private static IResult ThrownProblem(Exception exception, bool isEvent, HttpContext httpContext, ILogger logger)
            => exception is UnauthorizedAccessException or ResourceNotFoundException
                ? HttpResults.Problem(exception, StatusCodes.Status500InternalServerError, HttpResults.Failed)
                : DispatchProblem(exception, isEvent, httpContext, logger);
    }
}
