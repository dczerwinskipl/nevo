# Public API draft

What this Specification adds to the public API of NEvo. F1 and F2 are approved and built. **F4 to F10 are proposed**, and the owner approves them with this design
([D-13](decisions.md#d-13-changes-of-nevo)). F3 is no change. Every type in the code exists in the repository or is defined here.

## F1: the path of dispatch, `NEvo.Messaging.Web`

```csharp
namespace NEvo.Messaging.Web;

/// <summary>Where hosts receive messages from other hosts.</summary>
public static class MessagesEndpoint
{
    /// <summary>
    /// The default prefix, for the receiver and the sender. Dispatch is below it: <c>/internal/messages/dispatch</c>. The path is no
    /// protection: require a permission for the endpoint, and do not publish it by a proxy.
    /// </summary>
    public const string DefaultPrefix = "/internal/messages";

    /// <summary>The address to send to at a host that receives at the default prefix. Has a slash at its end.</summary>
    /// <param name="host">Scheme and authority, optionally the base path under which the host is mounted.</param>
    public static Uri AddressAt(Uri host);
}
```

```csharp
// changed default, otherwise the same signatures
public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, string prefix = MessagesEndpoint.DefaultPrefix) where T : IEndpointRouteBuilder;
public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, Action<MessagesEndpointOptions> configure, string prefix = MessagesEndpoint.DefaultPrefix) where T : IEndpointRouteBuilder;
```

Usage:

```csharp
// a permission of the receiving host, granted to the calling services and to no user.
// Registered there with AddNevoAuthorization(auth => auth.AddPermission<ReceiveMessages>())
public sealed class ReceiveMessages : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("messages.receive", "Send messages to this host").InGroup("services");
}

// receiver
app.MapMessagesEndpoints().RequirePermission<ReceiveMessages>();

// sender that names only the host
services.AddRestMessageDispatcher(client =>
{
    client.Name = "availability";
    client.BaseAddress = MessagesEndpoint.AddressAt(new Uri("https://availability.example"));
}, typeof(HoldRoom));

// sender with an explicit address: unchanged, used exactly as it is
client.BaseAddress = new Uri("https://availability.example/api/messages/");
```

| Rule | Behaviour |
|---|---|
| `AddressAt` with a relative address, a query or a fragment | `ArgumentException` that names the value |
| Host with a base path, `https://host/base` or `https://host/base/` | `https://host/base/internal/messages/` |
| `BaseAddress` | keeps its meaning; nothing is completed or replaced |
| A `const` as a default parameter | is compiled into the caller. An application gets the new default when it is built again, which the note about the breaking change says |

`HttpClientServiceConfiguration` is in `NEvo.Web`, which knows nothing about messages. That is why the helper is in `NEvo.Messaging.Web` and makes an address, instead of a new property there.

**Breaking.** The commit and the pull request carry `!` and a `BREAKING CHANGE` note; the package page gets the three ways from
[F1](backend.md#framework-changes).

## F2: the base path of the management API, `NEvo.Iam.AdminUi`

```csharp
public sealed class AdminUiOptions
{
    public string? Authority { get; set; }
    public string ClientId { get; set; } = "iam-admin";

    /// <summary>Where the identity host has mapped the management API (<c>MapNevoIam</c>). It belongs to <see cref="Authority"/>.</summary>
    public string ApiBasePath { get; set; } = "/iam";
}
```

- `config.json` becomes `{ authority, clientId, apiBasePath }`. A console that finds no `apiBasePath` uses `/iam`.
- `MapNevoIamAdminUi` throws `ArgumentException` at the start when the path does not begin with `/`, or contains `?`, `#` or `//`. A slash at the end is removed.
- `web/iam/admin/shared/config.ts` gives `apiAddress`, which is authority and path together. `http.ts` uses only that.
- `examples/IamConsole`: the container takes `IAM_API_PATH`, default `/iam`. The AppHost of Booking sets `/api/iam`.

Compatible: nothing changes for an application that does not set it.

## F4: commands with a result, `NEvo.Messaging.Cqrs` and `NEvo.Messaging.Web`

**Cause.** `ICommandHandler<T>` returns `Unit`, so a handler that makes something can tell it only by a side effect (A7).

```csharp
namespace NEvo.Messaging.Cqrs.Commands;

/// <summary>A command that answers with what it made, such as the new version. It has exactly one handler.</summary>
public abstract record Command<TResult> : Command, IMessage<TResult>;

public interface ICommandHandler<in TCommand, TResult> where TCommand : Command<TResult>
{
    Task<Either<Exception, TResult>> HandleAsync(TCommand command, IMessageContext messageContext, CancellationToken cancellationToken);
}

public interface ICommandDispatcher
{
    Task<Either<Exception, Unit>> DispatchAsync(Command command, CancellationToken cancellationToken);                       // as today
    Task<Either<Exception, TResult>> DispatchAsync<TResult>(Command<TResult> command, CancellationToken cancellationToken);  // new
}
```

```csharp
// Microsoft.AspNetCore.Routing.RoutesExtensions, next to the one for commands without a result
public static RouteHandlerBuilder MapCommandEndpoint<TCommand, TResult>(this IEndpointRouteBuilder routeBuilder, string routeName)
    where TCommand : Command<TResult>;
```

| Rule | Behaviour |
|---|---|
| Registration | in `MessageHandlerExtractorConfiguration.Handlers`, as for every handler. No new call |
| Transaction, retry, permission, audit, `[Audited]`, `AuditAllCommands` | as for a command without a result |
| Dispatched as `Command`, through the base type | runs, and the result is dropped |
| Inbox | leaves it out, like every message with a result. A user's repetition is the matter of F5 |
| Another host | **Not supported.** `AddRestMessageDispatcher(…, typeof(ChangeRoom))` throws `ArgumentException` that says so. No example needs it, and an answer that crosses hosts needs rules of its own, as queries have |
| Answer over HTTP | 200 with the result as JSON |

**Not 204 for a command without a result.** `MapCommandEndpoint<TCommand>` answers every one of them with 200 today, and `/dispatch` and IAM do the same. Its body is `{}`. Another status for deletions alone
would be special infrastructure, and for all of them a breaking change. So it stays 200.

## F5: operations that can be repeated

**Cause.** A user repeats a request because the answer was lost. The inbox protects against a message that is delivered twice; it knows no caller, contents, refusal, result or age.

**Consumer.** A command says that it can be repeated, and the host says where that is remembered. The complete code is in the
[comparison](execution-comparison.md#the-consumer-alternative-b).

```csharp
namespace NEvo.Messaging.Operations;

/// <summary>
/// A message that its caller may send again because they did not learn the result. It is carried out at most once for each caller and id.
/// The caller makes the id: a UUID of version 7, whose time says how old the operation is.
/// </summary>
public interface IRepeatableMessage : IMessage { Guid OperationId { get; } }

public sealed class OperationOptions
{
    /// <summary>How long an operation is remembered. An older id is refused, never carried out.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);
}

/// <summary>Who sends the message, as a stable key. Asked after the permission was judged.</summary>
public interface IOperationCaller
{
    Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context);
}

/// <summary>Where operations are remembered. It works in the transaction that is open.</summary>
public interface IOperationStore
{
    /// <summary>None: it is new, and is remembered with the open transaction. Some: what is remembered. Waits while the same one runs elsewhere.</summary>
    Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken);
    Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken);
    /// <summary>Removes some that ended before <paramref name="before"/>, and says how many.</summary>
    Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken);
}

public sealed record OperationKey(string Caller, Guid OperationId);

/// <param name="Code">The code of a final refusal; null when it was done.</param>
/// <param name="Result">The result of the handler as JSON; null for a command without one.</param>
public sealed record OperationEntry(
    OperationKey Key, string Fingerprint, DateTimeOffset ExpiresAt, string? Code = null, string? Detail = null, string? Result = null);

/// <summary>A message whose form is wrong, so that it cannot be judged. 400 over HTTP.</summary>
public class MalformedMessageException(string code, string message) : Exception(message) { public string Code { get; } = code; }
```

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static IServiceCollection AddOperations(this IServiceCollection services, Action<OperationOptions>? configure = null);       // NEvo.Messaging
public static IServiceCollection AddEntityFrameworkOperations<TDbContext>(this IServiceCollection services)
    where TDbContext : DbContext, IOperationDbContext;                                                                                // NEvo.Messaging.EntityFramework

namespace NEvo.Messaging.EntityFramework;

public interface IOperationDbContext : IDbContext { DbSet<OperationRow> Operations { get; } }                                         // as IInboxDbContext
public static ModelBuilder ApplyOperationConfiguration(this ModelBuilder modelBuilder, string? schema = null);
public sealed class OperationRow { /* the fields of OperationEntry, read by the store alone */ }
```

`NEvo.Messaging.Authorization` brings the `IOperationCaller`, registered by `AddMessageAuthorization`. Two new public constants name the places in the pipeline:
`MessageProcessingStage.Operation = 350` and `MessageProcessingHandlerStage.Operation = 350`.

| Rule | Behaviour |
|---|---|
| Order | form of the id, transaction, permission, age, known or new, handler ([life of an operation](backend.md#the-life-of-an-operation)) |
| Contents | all properties of the message except `Id` and `CreatedAt`, with the type of the message. So the hotel is a part of it |
| Same id and contents, done or refused for good | the first result or refusal. The handler does not run and the audit writes nothing |
| Same id, other contents, while it is remembered | refused, `operation.reused` |
| Older than the retention | refused, `operation.expired`, whether it is remembered or not |
| No UUID of version 7, or more than one day in the future | `MalformedMessageException`, `operation.malformed` |
| Final refusal | `MessageRefusedException` and an outdated version (F6). Everything else, "not found" included, is judged anew the next time |
| The store is not in the transaction of the message | an error. The inbox lets such a message pass; here that would silently carry out a change twice |
| A scoped permission that was not judged on the message, because its binding is missing | an error that names the message and the permission. A replay is answered without the handler, so there is no second place that could notice it |
| Sent by a handler, inside the transaction of another message | an ordinary message: the outer one is the operation |
| No `AddOperations()` | `IRepeatableMessage` would mean nothing. `AddOperations` is therefore checked at the start: a registered handler of such a message without it stops the host |
| Cleaning | a hosted service, once an hour, 500 at a time, each portion in its own transaction, one hour after the end |
| Over HTTP | a lost race that no try could win, and a database that does not answer in time: 503 with `operation.try-again`, only for these messages |

**Security.** Nothing is read or written before the permission was judged on this request. The key contains the caller, so nobody learns of the ids of others. The result is stored for
the retention: it must hold nothing that a caller may not see later. The guide says so; Booking stores a version only.

## F6: the version a user has seen, `NEvo.EntityFramework` and `NEvo.Transactions`

**Cause.** NEvo knows a race that was lost at the store. It does not know a version that a client has seen (A8).

```csharp
namespace NEvo.EntityFramework;

public static class EntityVersions
{
    /// <summary>Gives the entity a version outside its class: new with each stored change, and checked by each write.</summary>
    public static PropertyBuilder<Guid> HasVersion<TEntity>(this EntityTypeBuilder<TEntity> entity) where TEntity : class;

    public static Guid VersionOf<TEntity>(this DbContext db, TEntity entity) where TEntity : class;

    /// <summary>The entity, when its present version is <paramref name="seen"/>. Otherwise an <see cref="OutdatedVersionException"/>.</summary>
    public static Either<Exception, TEntity> RequireVersion<TEntity>(this DbContext db, TEntity entity, Guid seen) where TEntity : class;
}

namespace NEvo.Transactions;

/// <summary>The caller decided on a version that is not the present one. No host tries again: the caller has to look.</summary>
public sealed class OutdatedVersionException(string? message = null) : ConcurrencyConflictException(message);
```

- The version is a shadow property named `Version`, a random value (D-3). An interceptor that `AddTransactionalDbContext` adds gives it a new value when a changed entity is saved.
- **It never changes when nothing changed**, because EF then saves nothing.
- Both kinds of conflict stay `concurrency-conflict` with 409 for a command without F5, as today. The difference is the type: the engine already never repeats a derived type, by its present rule.
- A race that is lost between `RequireVersion` and the write is an ordinary lost race. With the retry switched on, the next try reads the new version and answers "outdated". That is
  step 5 of [N1](behaviour.md#n1-the-order-in-which-a-request-is-judged) without code of the application.
- Reads: `EF.Property<Guid>(room, "Version")` in the projection.

## F7: the answer for a result, `NEvo.Messaging.Web`

```csharp
namespace NEvo.Messaging.Web;

public static class HttpResults
{
    /// <summary>200 with the value; a refusal 409, "not found" 404, no right 403, a malformed message 400; everything else 500.</summary>
    public static IResult ToHttpResult<TResult>(this Either<Exception, TResult> result);
}
```

Exists today as an internal method. `NEvo.Iam.Web` reads it by `InternalsVisibleTo`, which goes. An endpoint of an application that is no command or query uses the same translation.

## F8: a query without parameters, `NEvo.Messaging.Web`

No new API. `MapQueryEndpoint<TQuery, TResult>` creates the query itself when `TQuery` has a constructor without parameters and declares no property of its own. Before, ASP.NET
asked for the id and the time of the message in the address, and answered 400.

```csharp
// before: refusals became 500
app.MapGet("/api/room-management/my-rights", async (IQueryDispatcher queries, CancellationToken cancellationToken) =>
    TypedResults.Ok((await queries.DispatchAsync(new GetMyRoomRights(), cancellationToken)).Match(value => value, error => throw error)));
// after
app.MapQueryEndpoint<GetMyRoomRights, MyRoomRights>("/api/room-management/my-rights").RequireAuthorization();
```

## F9: client credentials, `NEvo.Web`

**Cause.** The options of a client hold the strategy that gets its token, and the strategy needs the factory that reads these options. Set up in the obvious way, the first call waits for
itself for ever ([known issue](../../../docs/project/known-issues.md)).

```csharp
namespace NEvo.Web.Client;

public sealed class ClientCredentialsOptions
{
    /// <summary>The name of the HTTP client that asks for the token, for example to give it a timeout.</summary>
    public const string HttpClientName = "NEvo.ClientCredentials";
    public string TokenEndpoint { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
}

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>The HTTP client <paramref name="client"/> sends a token of the client-credentials grant. The token is kept until shortly before its end.</summary>
public static IServiceCollection AddClientCredentials(this IServiceCollection services, string client, Action<ClientCredentialsOptions> configure);
```

```csharp
// Booking after it: the nested class with its container, lock and late creation goes
services.AddHttpClient(ClientCredentialsOptions.HttpClientName, client => client.Timeout = TokenTimeout);
services.AddClientCredentials("availability", options => configuration.GetSection("Service").Bind(options));
```

## F10: the signed-in user, `NEvo.Iam.Identity`

**Cause.** The console `NEvo.Iam.AdminUi` asks `{prefix}/me`, but NEvo has no such endpoint. Its page tells every host to write one, and the only one is in Booking, from where
`examples/IamConsole` takes the source file (A16, A26).

`MapNevoIamIdentity(prefix)` also maps `GET {prefix}/me`. The JSON is the one of today: `userName`, `email`, `mfaEnabled` and `permissions` with `permission`, `displayName`,
`group` and `scope`. It needs a signed-in user and no permission, because nobody can ask about somebody else. An application that signs in gets 404. A refusal is 403 instead of 500 (A11).

## Compatibility

| Change | For present users |
|---|---|
| F4 | **Breaking for whoever implements or decorates `ICommandDispatcher`**: one more member. In this repository that is one class for tests. A default implementation that throws was tried and rejected, because it hides the missing member until the first call. For everybody else only an addition |
| F5 | An addition. Without `AddOperations()` nothing changes. Two numbers in the pipeline are taken now: a middleware of an application at exactly 350 runs next to it |
| F5, audit | A record is left out only for a refusal that was answered from memory. Nobody has such refusals without F5 |
| F6 | An addition. An entity without `HasVersion` is untouched |
| F7 | An addition |
| F8 | A query without parameters works instead of answering 400 |
| F9 | An addition. Setting a strategy by hand stays possible |
| F10 | **Breaking for a host that maps `{prefix}/me` itself**, as our own package page told it: two endpoints then answer the same address, which ASP.NET refuses with an error. Remove the own one. The page and the note for the upgrade say so |

F4 and F10 carry `!` and a `BREAKING CHANGE` note, like F1.
