# Public API draft

What F1 and F2 add to the public API of the framework, and the contract of the example's own project. F1 and F2 themselves are approved; here is their form.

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

## The example's own project

**Open again, not to be built further.** This part hid its cost: `access` is an `IServiceProvider`, and what it returns is a tuple with a delegate that asks for the permission again
([A1, A2, A20](audit.md#execution-of-an-operation)). It stays here until the revised design replaces it, and it is the example on which the new questions of the review are tried (AC51).
The fields `operationId` and `version` and the JSON of the answer stay.

Not a package of NEvo and not published. `NEvo.Booking.Operations` has no web reference, `NEvo.Booking.Operations.Api` has.

```csharp
namespace NEvo.Booking.Operations;

/// <summary>A command of a user that is done at most once. The user makes the id, a UUID version 7.</summary>
public interface IUserOperation { Guid OperationId { get; } }

/// <summary>A command on something that exists, with the version the user has seen.</summary>
public interface IVersionedOperation : IUserOperation { string Version { get; } }

/// <summary>The operation that is being carried out. The handler says which version it made.</summary>
public sealed class CurrentOperation { public void Made(Guid version); }

public static class UserOperationsModel { public static ModelBuilder ApplyUserOperations(this ModelBuilder model); }
public static class UserOperationsServices { public static IServiceCollection AddUserOperations<TContext>(this IServiceCollection services) where TContext : DbContext; }
```

```csharp
// NEvo.Booking.Operations.Api
app.MapUserOperation<CancelReservation, ReservationsDbContext>(
    "/api/reservations/cancel",
    (access, command, ct) => access.ReservationAsync(command.ReservationId, ct));
```

The last argument finds the hotel the operation belongs to, as the caller may see it. The module writes it, because only the module knows its data.

Answer when it was done, for every operation of a user:

```json
{ "replayed": false, "version": "0f8e2c1a7b5d4e6f9a3b1c2d3e4f5a6b" }
```

`version` is what the operation made; `null` after a deletion.
