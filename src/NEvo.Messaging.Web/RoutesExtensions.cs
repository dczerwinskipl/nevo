using System.Text.Json;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

        public static RouteHandlerBuilder MapQueryEndpoint<TQuery, TResult>(this IEndpointRouteBuilder routeBuilder, string routeName)
            where TQuery : Query<TResult>
        {
            var handler = routeBuilder.MapGet(routeName, async ([AsParameters] TQuery query, CancellationToken token, IQueryDispatcher queryDispatcher) =>
            {
                var result = await queryDispatcher.DispatchAsync(query, token);

                return result.ToHttpResult();
            });

            return handler;
        }

        // Shared Right→200/Left→Problem mapping for the command and query endpoints, and for NEvo.Iam.Web; /dispatch builds on
        // it. A concurrency conflict, also inside a wrapper, is 409 (ConcurrencyConflictException.Find). Otherwise it matches on
        // the BCL UnauthorizedAccessException (403) and NEvo.Messaging's MessageRefusedException (409) and
        // ResourceNotFoundException (404), not on NEvo.Messaging.Authorization's derived types —
        // this file has, and gains, no project reference to that package. Everything else,
        // including KeyNotFoundException, stays a 500.
        internal static IResult ToHttpResult<TResult>(this Either<Exception, TResult> result)
            => result.Match(
                Right: value => Results.Ok(value),
                Left: ex => ToProblem(ex)
            );

        private static IResult ToProblem(Exception exception, string otherOutcome = Failed)
            => ConcurrencyConflictException.Find(exception) is { } conflict
                ? Problem(conflict, StatusCodes.Status409Conflict, "refused", ConcurrencyConflictException.Code)
                : exception switch
                {
                    MessageRefusedException refused => Problem(exception, StatusCodes.Status409Conflict, "refused", refused.Code),
                    UnauthorizedAccessException => Problem(exception, StatusCodes.Status403Forbidden, "forbidden"),
                    ResourceNotFoundException => Problem(exception, StatusCodes.Status404NotFound, "not-found"),
                    _ => Problem(exception, StatusCodes.Status500InternalServerError, otherOutcome)
                };

        private static bool HasHandler(Type messageType, HttpContext httpContext)
            => httpContext.RequestServices.GetRequiredService<IMessageHandlerRegistry>().GetMessageHandlers(messageType).Any();

        // Handlers of an event return their errors inside an AggregateException, so an event has no other outcome than these two.
        private static IResult DispatchProblem(Exception exception, bool isEvent, HttpContext httpContext, ILogger logger)
        {
            var outcome = TransientFailures.IsTransient(exception, error => IsTransientForProvider(error, httpContext, logger))
                ? "unavailable"
                : Failed;

            return isEvent
                ? Problem(exception, StatusCodes.Status500InternalServerError, outcome)
                : ToProblem(exception, outcome);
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
                ? Problem(exception, StatusCodes.Status500InternalServerError, Failed)
                : DispatchProblem(exception, isEvent, httpContext, logger);

        private const string Failed = "failed";

        private static IResult Problem(Exception exception, int statusCode, string outcome, string? code = null)
        {
            var members = new Dictionary<string, object?> { ["nevoOutcome"] = outcome };
            if (code is not null)
            {
                members["nevoCode"] = code;
            }

            return Results.Problem(detail: Detail(exception.Message), statusCode: statusCode, extensions: members);
        }

        // A caller keeps the first 32 KB of an answer, and nevoOutcome comes after the detail. So a longer message is cut.
        private static string Detail(string message)
        {
            const int maxBytes = 24 * 1024;
            if (JsonSerializer.SerializeToUtf8Bytes(message).Length <= maxBytes)
            {
                return message;
            }

            // A character takes at most six bytes of JSON.
            var length = maxBytes / 6;
            return message[..(char.IsHighSurrogate(message[length - 1]) ? length - 1 : length)];
        }
    }
}
