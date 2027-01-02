---
id: guides.application-modules
type: product
title: Application modules
status: current
summary: >
  How a module of an application gets to the screen: where its screens go, four ways to host them, the lines that connect
  it to a monolith or a service of its own, and a module that only keeps data, from the endpoint to the table and the
  screen.
read_when:
  - adding a module to an application that has screens
  - deciding where the front end of a module goes or how it is hosted
  - connecting a module to a monolith or moving it into a service of its own
  - writing a module that only creates, reads, changes and deletes data
related:
  - guides.domain-driven-design
  - guides.api-addresses
  - guides.repeatable-operations
  - development.booking-frontend
  - development.react-code
---

# Application modules

## Goal

Add a module to an application and see it on the screen: its screens, the host that serves them, the lines that connect
the module, and the code of a module that only keeps data. The [booking system](example-app-walkthrough.md) is the
example.

## Prerequisites

- The [layout of a module](../development/coding-conventions.md#layout-of-a-module): which folder holds what.
- The [addresses of an HTTP API](api-addresses.md): one prefix `/api/<module>` for each module.
- For a module with rules of its own, [Domain-driven design](domain-driven-design.md).

The front end of an application is called `NEvo.<System>.Ui`, as in
[`examples/BookingSystem/NEvo.Booking.Ui`](../../examples/BookingSystem/NEvo.Booking.Ui).

## Screens

**One application has one front end, next to its hosts and not in a module.** The same built files are served by the
monolith and by the web server in front of the services.

| Backend | Front end |
|---|---|
| A module, `RoomManagement` | No folder of its own. A feature is what the user works with: `features/rooms` and `features/hotels` both use this module |
| `UseCases/RenameHotel.cs` | `features/hotels/name/`: the operation with its hook, its rules, its texts and their tests. The request is in `features/hotels/api.ts` |
| `UseCases/GetHotels.cs` | `features/hotels/read-model/`: types, request, query. Other features may read only this |
| `my-rights` of the module | What the screens show and offer. The backend decides all the same |
| The code of a refusal | The text for it, in the operation that can get it |

The folders inside the front end and the directions between them are in [React code](../development/react-code.md) and,
for this application, [Booking example front end](../development/booking-frontend.md). The browser knows addresses and
never a host: every request goes to `/api/<module>/…` of its own origin, so nothing changes when a module becomes a
service.

A module has no `Ui/` folder: a screen often needs several modules (a room shows its present stay), and the .NET build
would need Node. One front end for each module would have sign-in, navigation, rights and the chosen hotel three times.
A package that is published with screens of its own, such as `NEvo.Iam.AdminUi`, is a product for other applications,
not a module of one.

## Hosting

| Way | When | Example | Address |
|---|---|---|---|
| A. By the host of the modules | a monolith | `NEvo.Booking.Monolith` | 7210 |
| B. By a web server in front of the services | several services | target `ui` of the `Dockerfile`, with Docker Compose and with Aspire | 7209 |
| C. From a package | screens that other applications take over | `NEvo.Iam.AdminUi` in `NEvo.IamConsole.Host` | 7443, `/admin` |
| D. By the development server | while you write screens | `npm run dev` | 7209 |

The built files are the same in A and B: only `/config.json` and what answers `/api` differ. In both the identity host
has to know the address for `/callback` and `/signed-out`.

### A. By the host of the modules

The host stays an ordinary .NET application. A published host takes the built files along
([`NEvo.Booking.Monolith.csproj`](../../examples/BookingSystem/NEvo.Booking.Monolith/NEvo.Booking.Monolith.csproj)):

```xml
<ItemGroup>
  <Content Include="../NEvo.Booking.Ui/dist/**/*" Link="ui/%(RecursiveDir)%(Filename)%(Extension)" CopyToPublishDirectory="PreserveNewest" />
</ItemGroup>
```

Without publishing it reads them where npm puts them
([`appsettings.Development.json`](../../examples/BookingSystem/NEvo.Booking.Monolith/appsettings.Development.json)):

```json
{
  "Ui": { "Path": "../NEvo.Booking.Ui/dist" }
}
```

`Program.cs` maps the endpoints first and the screens last: `app.UseBookingUi();`, see [Connection](#connection). The
method is the host's own ([`BookingUi.cs`](../../examples/BookingSystem/NEvo.Booking.Monolith/BookingUi.cs)):

```csharp
using Microsoft.Extensions.FileProviders;

namespace NEvo.Booking.Monolith;

internal static class BookingUi
{
    private static readonly PathString[] Reserved = ["/api", "/internal", "/iam", "/health", "/alive"];

    public static void UseBookingUi(this WebApplication app)
    {
        var authority = app.Configuration["Authentication:Schemes:NevoIdentity:Authority"];
        app.MapGet("/config.json", () => new { authority, clientId = "booking" }).ExcludeFromDescription();

        var folder = app.Configuration["Ui:Path"] is { Length: > 0 } path
            ? Path.GetFullPath(path, app.Environment.ContentRootPath)
            : Path.Combine(AppContext.BaseDirectory, "ui");
        var page = Path.Combine(folder, "index.html");
        if (!File.Exists(page))
        {
            const string message = "Build the Booking UI with npm ci and npm run build in examples/BookingSystem/NEvo.Booking.Ui, then restart the monolith.";
            app.Logger.LogWarning("{Message} Missing {Page}", message, page);
            app.UseWhen(context => IsUiRequest(context) && context.Request.Path == "/",
                branch => branch.Run(context => Results.Text(message).ExecuteAsync(context)));
            return;
        }

        var files = new PhysicalFileProvider(folder);
        app.Lifetime.ApplicationStopped.Register(files.Dispose);
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            OnPrepareResponse = response =>
            {
                if (response.Context.Request.Path == "/index.html")
                    response.Context.Response.Headers.CacheControl = "no-cache";
            }
        });

        app.UseWhen(IsUiRequest, branch => branch.Run(context =>
        {
            if (Reserved.Any(prefix => context.Request.Path.StartsWithSegments(prefix)))
                return Results.NotFound().ExecuteAsync(context);

            context.Response.Headers.CacheControl = "no-cache";
            return Results.File(page, "text/html").ExecuteAsync(context);
        }));
    }

    private static bool IsUiRequest(HttpContext context) =>
        context.GetEndpoint() is null && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method));
}
```

Run it from the root of the repository:

```bash
npm --prefix examples/BookingSystem/NEvo.Booking.Ui ci
npm --prefix examples/BookingSystem/NEvo.Booking.Ui run build
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile monolith     # http://localhost:7210
```

### B. By a web server in front of the services

One address for the browser. The web server serves the files, makes `/config.json` and sends each prefix to its service.
The image is two stages of the [`Dockerfile`](../../examples/BookingSystem/Dockerfile):

```dockerfile
FROM node:24-bookworm AS ui-build
WORKDIR /repo/examples/BookingSystem/NEvo.Booking.Ui
COPY web/iam/vendor /repo/web/iam/vendor
COPY examples/BookingSystem/NEvo.Booking.Ui/package.json examples/BookingSystem/NEvo.Booking.Ui/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY examples/BookingSystem/NEvo.Booking.Ui ./
RUN npm run build

FROM nginx:1.29-alpine AS ui
COPY --from=ui-build /repo/examples/BookingSystem/NEvo.Booking.Ui/dist /usr/share/nginx/html
ENV IDENTITY_URL="https://localhost:7204"
ENV ROOM_MANAGEMENT_URL="http://network:7211"
ENV AVAILABILITY_URL="http://network:7212"
ENV RESERVATIONS_URL="http://network:7213"
COPY examples/BookingSystem/docker/ui.conf /etc/nginx/templates/default.conf.template
COPY examples/BookingSystem/docker/ui.inc /etc/nginx/booking.inc
```

[`docker/ui.conf`](../../examples/BookingSystem/docker/ui.conf) substitutes the environment variables at container start:

```nginx
# The public address of the identity host and the three services. The image fills them in at every start.
map $host $identity { default "${IDENTITY_URL}"; }
map $host $room_management { default "${ROOM_MANAGEMENT_URL}"; }
map $host $availability { default "${AVAILABILITY_URL}"; }
map $host $reservations { default "${RESERVATIONS_URL}"; }

server {
  listen 80;
  include /etc/nginx/booking.inc;
}
```

[`docker/ui.inc`](../../examples/BookingSystem/docker/ui.inc) defaults to `http://network:7211`–`7213` for Docker Compose
and takes the service addresses from the environment when started by Aspire:

```nginx
root /usr/share/nginx/html;
# Another site must not draw the booking UI in a frame and lead a click.
add_header Content-Security-Policy "frame-ancestors 'self'";

# Resolve upstream hosts on each request so services can be stopped and started without restarting the UI.
resolver 127.0.0.11 valid=5s ipv6=off;

proxy_http_version 1.1;
proxy_set_header Host $http_host;
proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
proxy_set_header X-Forwarded-Proto $scheme;
proxy_connect_timeout 5s;
proxy_send_timeout 20s;
proxy_read_timeout 20s;

location = /config.json {
  default_type application/json;
  return 200 '{"authority":"$identity","clientId":"booking"}';
}

location ~ ^/api/room-management(/|$) {
  set $upstream $room_management;
  proxy_pass $upstream;
}

location ~ ^/api/availability(/|$) {
  set $upstream $availability;
  proxy_pass $upstream;
}

location ~ ^/api/reservations(/|$) {
  set $upstream $reservations;
  proxy_pass $upstream;
}

location = /api {
  return 404;
}

location /api/ {
  return 404;
}

# Messages between the services stay between them.
location = /internal {
  return 404;
}

location /internal/ {
  return 404;
}

location / {
  try_files $uri /index.html;
}
```

In [`NEvo.Booking.AppHost/Program.cs`](../../examples/BookingSystem/NEvo.Booking.AppHost/Program.cs), the `microservices`
profile builds and starts the same image as `Ui`:

```csharp
builder.AddDockerfile("Ui", "../../..", "examples/BookingSystem/Dockerfile", "ui")
    .WithHttpEndpoint(port: 7209, targetPort: 80)
    .WithEnvironment("IDENTITY_URL", "https://localhost:7204")
    .WithEnvironment("ROOM_MANAGEMENT_URL", roomManagement.GetEndpoint("http"))
    .WithEnvironment("AVAILABILITY_URL", availability.GetEndpoint("http"))
    .WithEnvironment("RESERVATIONS_URL", reservations.GetEndpoint("http"))
    .WithHttpHealthCheck("/config.json")
    .WaitFor(identity);
```

Run it with Aspire from the root of the repository:

```bash
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile microservices  # http://localhost:7209
```

Or with Docker Compose, using the service in [`compose.yaml`](../../examples/BookingSystem/compose.yaml):

```yaml
  ui:
    image: nevo-booking-ui
    build: { context: ../.., dockerfile: examples/BookingSystem/Dockerfile, target: ui }
    ports:
      - "127.0.0.1:7209:80"
    depends_on:
      network: { condition: service_healthy }
      identity: { condition: service_healthy }
    healthcheck:
      test: ["CMD-SHELL", "wget -q -O /dev/null http://127.0.0.1/config.json"]
      interval: 10s
      timeout: 5s
      retries: 6
      start_period: 5s
```

Run it in `examples/BookingSystem`:

```bash
node demo/prepare-compose.mjs          # once: development certificate and random secrets
docker compose up --build --wait       # http://localhost:7209
```

### C. From a package

The files are embedded in the assembly, so a host needs one line and no Node. It is right for screens that are a product
of their own. An application does not need it for its own screens.

The package embeds what its front end built
([`NEvo.Iam.AdminUi.csproj`](../../src/NEvo.Iam.AdminUi/NEvo.Iam.AdminUi.csproj)):

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <IsPackable>false</IsPackable>
    <Site>$(MSBuildThisFileDirectory)../../web/iam/dist/admin/</Site>
  </PropertyGroup>

  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
    <EmbeddedResource Include="$(Site)**/*" LogicalName="web/%(RecursiveDir)%(Filename)%(Extension)" />
  </ItemGroup>

  <Target Name="RequireSite" BeforeTargets="CoreCompile" Condition="!Exists('$(Site)index.html')">
    <Error Text="Build the frontend first: npm run build in web/iam." />
  </Target>

</Project>
```

[`AdminUiEndpoints`](../../src/NEvo.Iam.AdminUi/AdminUiEndpoints.cs) serves those files, `config.json` and the routes of
the panel. The host references the project and maps it
([`Program.cs` of the console host](../../examples/IamConsole/NEvo.IamConsole.Host/Program.cs)):

```csharp
app.MapNevoIamAdminUi("/admin"); // the console served by IAM itself, next to the one that runs on its own
```

The client it signs in with needs the redirect URI `{panel}/callback`. Running it:
[IAM console example](../../examples/IamConsole/README.md).

### D. By the development server

Changes are seen at once. It takes the place of B at the same address, so stop the `Ui` resource in the Aspire dashboard
(or run `docker compose stop ui`) first. It talks to the services, not to the monolith. From
[`vite.config.ts`](../../examples/BookingSystem/NEvo.Booking.Ui/vite.config.ts) (the theme plugins are left out):

```ts
import react from '@vitejs/plugin-react';
import { defineConfig, loadEnv } from 'vite';

const PORT = 7209;

const SERVICES = {
  '/api/room-management': 'http://localhost:7211',
  '/api/availability': 'http://localhost:7212',
  '/api/reservations': 'http://localhost:7213',
};

export default defineConfig(({ mode }) => {
  const identity = loadEnv(mode, import.meta.dirname, '').IDENTITY_URL ?? 'https://localhost:7204';

  return {
    publicDir: false,
    plugins: [
      react(),
      {
        // What a static file next to the page says in production.
        name: 'dev-config',
        configureServer: (server) => {
          server.middlewares.use('/config.json', (_request, response) => {
            response.setHeader('content-type', 'application/json');
            response.end(JSON.stringify({ authority: identity, clientId: 'booking' }));
          });
        },
      },
    ],
    server: { host: 'localhost', port: PORT, strictPort: true, proxy: SERVICES },
  };
});
```

```bash
# in examples/BookingSystem, after stopping the Ui resource in Aspire (or: docker compose stop ui)
npm --prefix NEvo.Booking.Ui ci
npm --prefix NEvo.Booking.Ui run dev     # http://localhost:7209
```

## Connection

The host is the only place that knows all modules. A new module needs these lines there, in this order, and none in
another module. `<Module>` stands for the projects of the module, `X` for its name.

| # | In the monolith | Where |
|---|---|---|
| 1 | Reference to `<Module>` and `<Module>.Api` | the project file |
| 2 | `AddBookingDbContext<XDbContext>(XDbContext.Schema)`: the same connection and transaction, a schema and a history of migrations of its own. The migrations run before the host starts | `Program.cs`, data |
| 3 | `.TrackChangesIn<XDbContext>()` in `AddBookingAudit`, when its changes are audited | `Program.cs`, audit |
| 4 | `AddX()`, and its options from the configuration | `Program.cs`, modules |
| 5 | `AddXPermissions()`, and the permissions in the roles that need them | `MonolithAuthorization.cs` |
| 6 | `MapXEndpoints()`, at `/api/<module>`, **before** `UseBookingUi()` | `Program.cs` |

[`Program.cs`](../../examples/BookingSystem/NEvo.Booking.Monolith/Program.cs) and
[`MonolithAuthorization.cs`](../../examples/BookingSystem/NEvo.Booking.Monolith/MonolithAuthorization.cs) have these
lines for the three modules. `AddBookingOperations()` is there once for the host. A module needs nothing for it: its
commands implement `IRepeatableMessage` when they may be repeated ([Repeatable operations](repeatable-operations.md)).

The first administrator of the development setup holds the permissions listed as `Iam__Bootstrap__Grants__…` in
[`launchSettings.json`](../../examples/BookingSystem/NEvo.Booking.Monolith/Properties/launchSettings.json): add the new
ones there to try them with that account.

**The screens** need one line in the whole host, `app.UseBookingUi()`, after all endpoints:

1. `npm ci` and `npm run build` in `NEvo.Booking.Ui` make its `dist`. In Development the host reads it from there
   (`Ui:Path`), in a published host from the folder `ui` beside it. Publishing copies it.
2. The order of an answer: an endpoint, a file, 404 for what is left under `/api`, `/internal`, `/iam`, `/health` and
   `/alive`, and for everything else the page. So an address of a panel can be opened directly, and a wrong address of the
   API is never answered with a page.
3. `/config.json` tells the browser where to sign in. The identity host has to know the address of the monolith for
   `/callback` and `/signed-out`.
4. Without a build the host starts, and `/` says how to make one. Reloading while you write works with `npm run dev` and
   the services; for the monolith build again.

### As a service of its own

The module gets a host `<Module>.Service` with the same calls for this one module
([RoomManagement](../../examples/BookingSystem/NEvo.Booking.RoomManagement.Service/Program.cs),
[Reservations](../../examples/BookingSystem/NEvo.Booking.Reservations.Service/Program.cs)), `AddBookingOperations()` when
its commands are repeatable, and only what a split needs:

| What | Line in `Program.cs` of the service |
|---|---|
| Outbox and inbox | `AddBookingServiceMessaging()`, `AddBookingDbContext<MessagingDbContext>(…)` |
| Commands and queries it **sends** to another module | `AddBookingServiceDispatcher(configuration, "<service>", typeof(…))`, once for each service it asks |
| Events it **publishes** that another service handles | `AddBookingServiceEventReceiver(configuration, "<service>", typeof(…))`, once for each receiving service: it delivers them from the outbox to that service |
| Messages that others send to it, the events it handles among them | `MapBookingServiceDispatch<CallX>(…)` at `/internal/messages/dispatch`, with a permission `CallX` for the callers |
| Who may do what | its own authorization with the roles of the users, as in [`ServiceAuthorization.cs`](../../examples/BookingSystem/NEvo.Booking.RoomManagement.Service/ServiceAuthorization.cs) |

To handle the events of another service, a service maps the dispatch endpoint, and the **publishing** host names it with
`AddBookingServiceEventReceiver`. It does not call that method for what it handles.

A service that sends, commands, queries or events, calls as itself
([`ServiceCalls`](../../examples/BookingSystem/NEvo.Booking.ServiceHosting/ServiceCalls.cs)):

| What | Where |
|---|---|
| `ServiceCalls:ClientId`, `TokenEndpoint` and `Addresses:<service>` of the sender | its [`appsettings.Development.json`](../../examples/BookingSystem/NEvo.Booking.Reservations.Service/appsettings.Development.json); the AppHost sets the addresses and the token endpoint again |
| The client of the sender at the identity host | `Example:Setup:Clients` in [its settings](../../examples/BookingSystem/NEvo.Booking.Identity.Api/appsettings.Development.json) |
| The secret, for the sender and for the identity host | `CallsAs` in the [AppHost](../../examples/BookingSystem/NEvo.Booking.AppHost/Program.cs); `compose.yaml`, with `demo/prepare-compose.mjs`, which makes it |
| The permission `CallX` for `service:<ClientId>` | `Authorization:LocalRoles:Grants` of the **receiver**, as in [Availability](../../examples/BookingSystem/NEvo.Booking.Availability.Service/appsettings.Development.json) |

Around the host: its database and resource in the [AppHost](../../examples/BookingSystem/NEvo.Booking.AppHost/Program.cs),
its stages in the `Dockerfile` and service in `compose.yaml`, one rule for the prefix in `docker/ui.inc` and one in
`vite.config.ts`. Module, endpoints and screens stay as they are.

### When it is done

- The addresses are in [`HostAddressTests`](../../tests/NEvo.Booking.Tests/HostAddressTests.cs) for both deployments.
- [`ModuleReferenceTests`](../../tests/NEvo.Booking.Tests/ModuleReferenceTests.cs) sees the module: it finds one by its
  `<Module>.Domain` project. `ServiceProject_OfAModule_SeesOnlyTheContractsOfOthers` names the modules one by one: add
  the new one only when it has a service. A module that is in the monolith alone would fail it.
- A check says that every handler is registered, as
  [`ReservationsArchitectureTests`](../../tests/NEvo.Booking.Tests/ReservationsArchitectureTests.cs) does for
  Reservations. It covers that module only, so write one for the new module.
- A user without a right gets 403 and sees no action.
- The screen does the operation in the monolith from the built files.

## Plain data

A module is plain when it creates, reads, changes and deletes, and its rules look at one record or at whether others
still use it. Hotels of RoomManagement are the shortest example.

**What stays away:** aggregates, domain events, typed ids, the packages of DDD, a repository. **What stays:** permission,
version, audit, one file for each operation, `Either` to the border. They are not there for the rules but for two people
who work at the same time.

| Operation | File and address | What it has to do |
|---|---|---|
| List | `GetHotels.cs`, `GET /api/room-management/hotels` | through `authorizer.For<T>().Query(…)`, in a fixed order, with a limit, in the database. Each item has its version |
| Add | `AddHotel.cs`, `POST …/hotels` | the browser chooses the id. An id that is there is refused and never becomes a change |
| Change | `RenameHotel.cs`, `POST …/hotels/rename` | load by id and scope, `RequireVersion`, change, save, return the new version |
| Delete | `DeleteHotel.cs`, `POST …/hotels/delete` | the same, and refuse while something still uses it: `hotel.has-rooms` |
| Take out of use | `DeactivateRoom.cs`, `POST …/rooms/deactivate` | instead of deleting when other modules point to it. It publishes an integration event |

- **Version** wherever two people can edit the same record. **`OperationId`** wherever the screen offers "Try again". A
  command with neither need has neither, such as `RenameShop` in Concepts.
- One command says what the user does. There is no `UpdateHotel` with every field: a form with two fields that are saved
  together is one command, and "take out of use" is another.
- No generic handler, endpoint, form or table: permission, refusals, audit and events differ for each operation. The
  addresses are `GET` and `POST`, never `PUT`, `PATCH` or `DELETE`: the command endpoint of NEvo takes `POST`.

### One change, from the endpoint to the table

The code below is the form a plain module takes. The files of RoomManagement in the repository are not in this form yet;
the hotels will be the example in
[`NEvo.Booking.RoomManagement`](../../examples/BookingSystem/NEvo.Booking.RoomManagement). Only renaming and the list are
shown.

`RoomManagement.Domain/Refusal.cs` and `Refusals.cs`, a business "no" as a value:

```csharp
namespace NEvo.Booking.RoomManagement.Domain;

public sealed record Refusal(string Code, string Message);
```

```csharp
namespace NEvo.Booking.RoomManagement.Domain;

public static class Refusals
{
    public static Refusal HotelInvalidName { get; } = new("hotel.invalid-name", "A hotel needs a name.");

    public static Refusal HotelNameTooLong { get; } = new("hotel.name-too-long", "The name of a hotel is at most 100 characters.");
}
```

`RoomManagement.Domain/Hotel.cs`: a plain class with a private setter and one method for each change. The method checks
the values and answers with a refusal. ASP.NET checks only that the fields are there.

```csharp
using LanguageExt;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement.Domain;

public sealed class Hotel(Guid id, string name)
{
    public const int MaxNameLength = 100;

    public Guid Id { get; private set; } = id;

    public string Name { get; private set; } = name;

    public Either<Refusal, Unit> Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Refusals.HotelInvalidName;
        }

        if (name.Length > MaxNameLength)
        {
            return Refusals.HotelNameTooLong;
        }

        Name = name;
        return unit;
    }
}
```

`Authorization/`, three files:

```csharp
// RoomManagementScopes.cs
using NEvo.Authorization;

namespace NEvo.Booking.RoomManagement.Authorization;

public static class HotelScope
{
    public static readonly ScopeDimension<Guid> Hotel = new("hotel");
}
```

```csharp
// RoomManagementPermissions.cs
using NEvo.Authorization;

namespace NEvo.Booking.RoomManagement.Authorization;

public sealed class ReadRooms : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("rooms.read", "Read rooms").InGroup("rooms").ScopedBy(HotelScope.Hotel);
}

public sealed class ManageHotels : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("hotels.manage", "Add, rename and delete hotels").InGroup("hotels").ScopedBy(HotelScope.Hotel);
}
```

```csharp
// RoomManagementBindings.cs: where the hotel of a message and of a row is
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Booking.RoomManagement.UseCases;

namespace NEvo.Booking.RoomManagement.Authorization;

internal sealed class RoomManagementBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<Hotel>().Dimension(HotelScope.Hotel, hotel => hotel.Id);
        bindings.For<RenameHotel>().Dimension(HotelScope.Hotel, command => command.HotelId);
    }
}
```

`Persistence/RoomManagementDbContext.cs`. The version is a shadow property: the entity does not know it.

```csharp
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.EntityFramework;

namespace NEvo.Booking.RoomManagement.Persistence;

public sealed class RoomManagementDbContext(DbContextOptions<RoomManagementDbContext> options) : DbContext(options)
{
    public const string Schema = "rooms";

    public DbSet<Hotel> Hotels => Set<Hotel>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Hotel>(hotel =>
        {
            hotel.ToTable("Hotels");
            hotel.HasKey(x => x.Id);
            hotel.Property(x => x.Id).ValueGeneratedNever();
            hotel.Property(x => x.Name).HasMaxLength(Hotel.MaxNameLength).IsRequired();
            hotel.HasVersion();
        });
    }
}
```

`UseCases/RenameHotel.cs`. The permission is checked on the message, and the id of a hotel is its scope. For a record
whose scope is not in the message, load it through `authorizer.For<T>().Query(…)`.

```csharp
using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Operations;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement.UseCases;

[RequirePermission<ManageHotels>]
public sealed record RenameHotel(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] string Name,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedHotel>, IRepeatableMessage;

public sealed record SavedHotel(Guid Version);

public sealed class HotelNotFoundException(Guid hotelId) : ResourceNotFoundException($"Hotel {hotelId} not found.");

[Audited("hotels.rename")]
public sealed class RenameHotelHandler(RoomManagementDbContext db) : ICommandHandler<RenameHotel, SavedHotel>
{
    public async Task<Either<Exception, SavedHotel>> HandleAsync(
        RenameHotel command, IMessageContext context, CancellationToken cancellationToken)
    {
        var hotel = await db.Hotels.SingleOrDefaultAsync(x => x.Id == command.HotelId, cancellationToken);
        if (hotel is null)
        {
            return new HotelNotFoundException(command.HotelId);
        }

        return await db.RequireVersion(hotel, command.Version)
            .Bind(current => current.Rename(command.Name)
                .MapLeft(refusal => (Exception)new MessageRefusedException(refusal.Code, refusal.Message)))
            .BindAsync(async _ =>
            {
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, SavedHotel>(new SavedHotel(db.VersionOf(hotel)));
            });
    }
}
```

When a second operation needs the translation of a refusal or the exception, move it to a file beside the use cases.

`UseCases/GetHotels.cs`:

```csharp
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.RoomManagement.UseCases;

[RequirePermission<ReadRooms>]
public sealed record GetHotels(int Skip = 0, int Take = 20) : Query<HotelPage>;

public sealed record HotelDto(Guid HotelId, string Name, Guid Version);

public sealed record HotelPage(IReadOnlyList<HotelDto> Items, int Total);

public sealed class GetHotelsHandler(IAuthorizer authorizer, RoomManagementDbContext db) : IQueryHandler<GetHotels, HotelPage>
{
    private const int MaxTake = 100;

    public Task<Either<Exception, HotelPage>> HandleAsync(
        GetHotels query, IMessageContext context, CancellationToken cancellationToken)
    {
        var visible = authorizer.For<ReadRooms>().Query(db.Hotels);

        // ToListAsync and CountAsync of NEvo answer with an Either.
        return visible
            .OrderBy(hotel => hotel.Name)
            .ThenBy(hotel => hotel.Id)
            .Skip(Math.Max(query.Skip, 0))
            .Take(Math.Clamp(query.Take, 0, MaxTake))
            .Select(hotel => new HotelDto(hotel.Id, hotel.Name, EF.Property<Guid>(hotel, "Version")))
            .ToListAsync(cancellationToken)
            .BindAsync(items => visible.CountAsync(cancellationToken)
                .MapAsync(total => new HotelPage(items, total)));
    }
}
```

`RoomManagementModule.cs`, registration only:

```csharp
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.UseCases;
using NEvo.Messaging.Handling;

namespace NEvo.Booking.RoomManagement;

public static class RoomManagementModule
{
    public static IServiceCollection AddRoomManagement(this IServiceCollection services) =>
        services.Configure<MessageHandlerExtractorConfiguration>(options =>
        {
            options.Handlers.Add(typeof(RenameHotelHandler));
            options.Handlers.Add(typeof(GetHotelsHandler));
        });

    public static NevoAuthorizationBuilder AddRoomManagementPermissions(this NevoAuthorizationBuilder builder) =>
        builder.AddPermission<ReadRooms>()
            .AddPermission<ManageHotels>()
            .AddScopeBindings<RoomManagementBindings>();
}
```

`RoomManagementEndpoints.cs`, addresses only, in the `.Api` project:

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using NEvo.Booking.RoomManagement.UseCases;

namespace NEvo.Booking.RoomManagement;

public static class RoomManagementEndpoints
{
    public static IEndpointRouteBuilder MapRoomManagementEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapQueryEndpoint<GetHotels, HotelPage>("/api/room-management/hotels").RequireAuthorization();
        app.MapCommandEndpoint<RenameHotel, SavedHotel>("/api/room-management/hotels/rename").RequireAuthorization();
        return app;
    }
}
```

The screen. The request, in `features/hotels/api.ts`:

```ts
import { http } from '../../shared/api/http';

export interface HotelRename {
  operationId: string;
  version: string;
  hotelId: string;
  name: string;
}

export const renameHotel = (hotel: HotelRename) =>
  http.post<{ version: string }>('/room-management/hotels/rename', hotel);
```

The operation, in `features/hotels/name/useRenameHotel.ts`. `operationId()` makes the UUID of version 7 that a repeatable
command needs.

```ts
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';

import { operationId } from '../../../shared/api/operation';
import { renameHotel, type HotelRename } from '../api';
import { HOTELS_KEY, type Hotel } from '../read-model';

export function useRenameHotel(hotel: Hotel) {
  const queries = useQueryClient();
  // Only what was typed, and the version the user has seen. Without a version the present one has been seen.
  const [draft, setDraft] = useState<{ name: string; version?: string }>();
  // Kept after a lost answer, so that "Try again" is the same operation and is carried out at most once.
  const attempt = useRef<HotelRename>(undefined);
  const read = () => queries.invalidateQueries({ queryKey: HOTELS_KEY });

  const save = useMutation({
    mutationFn: renameHotel,
    onSuccess: async () => {
      attempt.current = undefined;
      await read();
      setDraft(undefined);
    },
    onError: async (error) => {
      const { status, data } = error as { status?: number; data?: { nevoCode?: string } };
      // A refusal is final: the next press is another operation. Without an answer it is not known.
      if (status !== undefined && status < 500) {
        attempt.current = undefined;
      }
      if (data?.nevoCode === 'concurrency-conflict') {
        await read();
        setDraft((typed) => typed && { name: typed.name });
      }
    },
  });

  return {
    name: draft?.name ?? hotel.name,
    /** The present name, to show next to what was typed after a conflict. */
    present: draft && draft.version === undefined ? hotel.name : undefined,
    busy: save.isPending,
    failure: save.error as { data?: { nevoCode?: string } } | null,
    change: (name: string) => setDraft((typed) => ({ name, version: typed ? typed.version : hotel.version })),
    save: () => {
      if (!draft || save.isPending) {
        return;
      }
      const version = draft.version ?? hotel.version;
      const last = attempt.current;
      attempt.current =
        last && last.name === draft.name && last.version === version
          ? last
          : { operationId: operationId(), hotelId: hotel.hotelId, name: draft.name, version };
      save.mutate(attempt.current);
    },
  };
}
```

The form, in `features/hotels/name/RenameHotelForm.tsx`, with the texts of
[`features/hotels/messages.ts`](../../examples/BookingSystem/NEvo.Booking.Ui/features/hotels/messages.ts). In a panel of this
application the button stands in its [bar of actions](../development/booking-frontend.md#the-bar-of-actions).

```tsx
import { Button, Field, TextInput } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { PresentValue } from '../../../shared/panel/PresentValue';
import type { Hotel } from '../read-model';
import { useRenameHotel } from './useRenameHotel';

const REFUSALS: Partial<Record<string, string>> = {
  'hotel.invalid-name': 'hotels.error.empty',
  'hotel.name-too-long': 'hotels.error.long',
  'concurrency-conflict': 'hotels.changed',
};

export function RenameHotelForm({ hotel }: { hotel: Hotel }) {
  const { t } = useTranslation();
  const rename = useRenameHotel(hotel);

  return (
    <form
      className="grid gap-4"
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        rename.save();
      }}
    >
      <Field invalid={rename.failure !== null}>
        <Field.Label>{t('hotels.name')}</Field.Label>
        <TextInput
          onChange={(event) => rename.change(event.target.value)}
          readOnly={rename.busy}
          value={rename.name}
        />
        {rename.failure ? (
          <Field.Error>{t(REFUSALS[rename.failure.data?.nevoCode ?? ''] ?? 'hotels.saveFailed')}</Field.Error>
        ) : null}
        <PresentValue value={rename.present} />
      </Field>
      <Button type="submit">{t('hotels.save')}</Button>
    </form>
  );
}
```

The draft belongs to one hotel: mount the form with `key={hotel.hotelId}`, as in
`<RenameHotelForm hotel={hotel} key={hotel.hotelId} />`, so that a name typed for one hotel is never saved for another.

The rest of the screen of hotels is today in [`features/hotels`](../../examples/BookingSystem/NEvo.Booking.Ui/features/hotels). In the
front end the five operations are `list/` with the rows, `details/` as the panel, `add/`, `change/` or `name/`, and
`delete/` or `take-out-of-use/`. A draft has only what was typed, and the version the user has seen. After a conflict it
stays, next to the present values.

### Every file of a new plain module

For a module `<Module>` with a record `<Record>`:

| Backend: add | Contents |
|---|---|
| `NEvo.Booking.<Module>.Domain`: project, `<Record>.cs`, `Refusal.cs`, `Refusals.cs` | the entity and its refusals. The project references `LanguageExt.Core` only |
| `NEvo.Booking.<Module>`: project, `<Module>Module.cs` | `Add<Module>()`, `Add<Module>Permissions()`. It references its `.Domain`, `NEvo.Audit`, `NEvo.Authorization`, `NEvo.EntityFramework`, `NEvo.Messaging`, `NEvo.Messaging.Cqrs`, the provider of EF Core and, with `PrivateAssets` `all`, `Microsoft.EntityFrameworkCore.Design` |
| `Authorization/<Module>Permissions.cs`, `<Module>Scopes.cs`, `<Module>Bindings.cs` | scopes and bindings only when a permission is scoped |
| `UseCases/Get<Record>s.cs`, `Add<Record>.cs`, `Rename<Record>.cs`, `Delete<Record>.cs`, `GetMy<Module>Rights.cs` | one operation in each; `GetMy<Module>Rights` answers what the caller may do, as [`GetMyRoomRights.cs`](../../examples/BookingSystem/NEvo.Booking.RoomManagement/UseCases/GetMyRoomRights.cs) |
| `Persistence/<Module>DbContext.cs`, `<Module>DesignTimeFactory.cs`, `Migrations/` | the design-time factory is for `dotnet ef migrations add` |
| `NEvo.Booking.<Module>.Api`: project, `<Module>Endpoints.cs` | the addresses. It references the module and `NEvo.Messaging.Web` |
| `NEvo.Booking.<Module>.Contracts` | only when other modules use something of it |
| **Change** `NEvo.sln`, the tests under [When it is done](#when-it-is-done) | the new projects and addresses |
| **Change** the monolith | the six lines of [Connection](#connection) |

| Front end: add in `features/<feature>/` | Contents |
|---|---|
| `read-model/types.ts`, `api.ts`, `queries.ts`, `index.ts` | what is read |
| `api.ts`, `messages.ts` | requests that change something, texts in English and Polish |
| `list/` | the page, its rows, and which panel an address opens |
| `details/`, `add/`, `name/`, `delete/` | the panels and one operation in each |

| Front end: change | Line |
|---|---|
| `shared/rights.ts` | the module in `Module`, its permissions in `Permission` and `moduleOf` |
| `app/api.ts` | its address in `ADDRESSES` |
| `app/useApplication.ts` | the module in `MODULES`, so that its rights are read |
| `app/applicationState.ts` | the module in `unknown`, so that rights that could not be read are not shown as no access |
| `app/places.ts` | the place in `PLACES`, and in `placesFor` who sees it |
| `app/paths.ts` | its path in `PATHS`, and in `redirectFor` who may open a panel |
| `app/router.tsx` | the route of the list and of its panel |
| `app/Navigation.tsx` | icon and label in `SHOWN` |
| `app/messages.ts` | the texts of the feature |
| `architecture/rules.ts` | the feature in `screens` and `readModels` |
| `test-support/application.ts` | its rights and answers for the tests |

A module that becomes a service adds what [As a service of its own](#as-a-service-of-its-own) lists.

### When plain is no longer enough

A refusal depends on the state the record is in, the same rule stands in two handlers, or a change must have a consequence
in the same module. Then the entity becomes an aggregate ([Domain-driven design](domain-driven-design.md)). Folders, files
and addresses stay.

## Verification

For the booking system: `dotnet test tests/NEvo.Booking.Tests`, and in `examples/BookingSystem/NEvo.Booking.Ui`
`npm run typecheck`, `npm test` and `npm run build`. Then run one of the ways of [Hosting](#hosting) and do the operation
on the screen.

## Next steps

[Domain-driven design](domain-driven-design.md), [Repeatable operations](repeatable-operations.md),
[Authorization](authorization.md) and [Cross-service messaging](cross-service-messaging.md).
