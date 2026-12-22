using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;

namespace Microsoft.AspNetCore.Routing
{
    public static class RoutesExtensions
    {
        public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, string prefix = "/api/messages") where T : IEndpointRouteBuilder
        {
            var group = routeBuilder.MapGroup(prefix);

            group.MapPost("/dispatch", async (
                MessageEnvelopeDto dto,
                IMessageEnvelopeMapper mapper,
                IMessageProcessor messageProcessor,
                IMessageContextAccessor messageContextAccessor,
                IMessageContextProvider messageContextProvider,
                IInboundHeaderPolicy inboundHeaderPolicy,
                CancellationToken cancellationToken) =>
            {
                var result = await mapper
                    .ToMessageEnvelope(dto)
                    .BindAsync(async envelope =>
                    {
                        // TODO - read headers from envelope
                        var context = messageContextAccessor.MessageContext ??= messageContextProvider.CreateContext();
                        var (headers, removed) = ReservedHeaders.Strip(envelope.Headers);
                        var admitted = inboundHeaderPolicy.Admit(removed, context);
                        if (admitted.IsLeft)
                        {
                            return admitted.Map(_ => Unit.Default);
                        }

                        foreach (var header in headers)
                        {
                            context.Headers.Add(header.Key, header.Value);
                        }
                        return await messageProcessor.ProcessMessageAsync(envelope.Message, messageContextAccessor.MessageContext, cancellationToken);
                    });

                return result.ToHttpResult();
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

        // Shared Right→200/Left→Problem mapping for the command, query and /dispatch endpoints, and for NEvo.Iam.Web.
        // Matches on the BCL UnauthorizedAccessException (403) and NEvo.Messaging's
        // ResourceNotFoundException (404), not on NEvo.Messaging.Authorization's derived types —
        // this file has, and gains, no project reference to that package. Everything else,
        // including KeyNotFoundException, stays a 500.
        internal static IResult ToHttpResult<TResult>(this Either<Exception, TResult> result)
            => result.Match(
                Right: value => Results.Ok(value),
                Left: ex => ex switch
                {
                    UnauthorizedAccessException => Results.Problem(detail: ex.Message, statusCode: 403),
                    ResourceNotFoundException => Results.Problem(detail: ex.Message, statusCode: 404),
                    _ => Results.Problem(detail: ex.Message, statusCode: 500)
                }
            );
    }
}
