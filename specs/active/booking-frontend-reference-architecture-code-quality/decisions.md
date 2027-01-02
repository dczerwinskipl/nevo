# Decisions

The non-obvious choices of the design, with what was given up. "Owner" marks what the owner approves by confirming this step. The designs are in
[Design & contracts](backend.md), [Front-end architecture](architecture.md) and [Public API draft](api-draft.md). D-1, D-5 and D-6 were revised after the [audit](audit.md); D-13 to D-19 are new. D-20 was added with the layout of D-18.

## Summary

| Id | Decision | Answers | Approval |
|---|---|---|---|
| D-1 | The pipeline of NEvo remembers operations, in one table of the host and in the transaction of the change | Q1, Q10, Q11 | Owner: pipeline, persistence |
| D-2 | Version, identity and hotel are fields of the command | Q2 | Hotel: approved on 2027-01-01 |
| D-3 | The version is a random value, not a counter, and is kept outside the domain | Q2, Q13 | Owner: F6 |
| D-4 | The identity is a UUID version 7, so its age is known without a record | Q1 | – |
| D-5 | Each try gets a hold of its own | Q9 | The condition of the owner for D-14 |
| D-6 | The host repeats a lost race by itself | Q1, Q13 | Approved on 2027-01-01 |
| D-7 | No read endpoint for the result, and no list of allowed actions | Q1, Q3 | – |
| D-8 | One store above the pages for what belongs to the open step | Q4 | – |
| D-9 | One owner of the panel above the pages | Q5 | – |
| D-10 | All React Hooks rules, strict from the first day, with a list that shrinks | Q6 | – |
| D-11 | The monolith serves files from a folder; publishing takes `web/dist` along when it is there | Q7 | – |
| D-12 | The scenarios for both deployments are written down and run by hand | Q8 | – |
| D-13 | Seven changes of NEvo, F4 to F10 | Q10 to Q13, Q16 | **Owner, with this design** |
| D-14 | An identity is remembered only with an outcome | Q10 | Approved on 2027-01-01, on condition |
| D-15 | The scope is in the command; the pipeline judges it alone | Q10 | Approved on 2027-01-01 |
| D-16 | An answer has the result of the command and nothing about a replay | Q16 | Approved on 2027-01-01 |
| D-17 | An identity that is refused leaves one failed record of the audit | Q18 | **Owner, with this design** |
| D-18 | Every module of the examples has the same folders, and one file for each operation | – | Owner, 2027-01-01 |
| D-19 | What the modules share about own rights stays in the modules | Q14 | – |
| D-20 | One way to add a module, its screens and plain data to an application. The screens are `NEvo.Booking.Ui`, and both setups of Aspire start them | – | Name and Aspire: approved on 2027-01-01. The rest: **Owner, with this breakdown** |

## D-1: Record of operations

**Chosen.** Two steps of the pipeline, both at 350. The outer one checks the form of the id and, after a rollback, remembers a final refusal. The inner one stands behind the permission of the
handler and inside its transaction: it inserts the id, or answers with what is remembered. The table is in the host. The complete [comparison](execution-comparison.md) has the alternatives, their paths and the trials.

**Why not the runner in front of the pipeline**, which the owner rejected: there nobody has authorized, audited or translated an error yet, so all of it was done a second time by hand.

**What the first version of this decision got wrong**

| It said | What is right |
|---|---|
| "The retry and the transaction are in between" speaks against middlewares | It speaks for them: a refusal must be written outside the transaction, the claim inside it, and the pipeline has both places |
| A record before the work is needed | Only to refuse other contents after a failure for now. The owner gave that up (D-14). With it go one transaction for each operation, the state "open", and its repair |
| It "would be a framework feature by its nature", and one example is not enough for that | The first half was right. The owner has since decided that a gap of NEvo is closed in NEvo (R34), and a [second consumer](backend.md#the-representative-use-case) proves the form |
| One table for all modules lets a module write the data of another one | No module writes it. It belongs to the host, as the log of the audit does |

**One table for each host, not for each module.** The pipeline runs before it is known which module answers. The inbox has the same rule: one for each host. In the monolith all modules share one transaction
already, so the row commits with the change. A module whose data were in another database could not use it, and gets an error that says so.

**Given up.** An operation is remembered for the host it was sent to. When a module moves to a host of its own, the operations of its last seven days stay behind, and are judged by version and id again.

## D-2: Fields instead of headers

`ETag` and `If-Match` are the usual way in HTTP. Here they fit badly: the answer for an outdated version would be 412 while the owner confirmed one conflict answer with 409; versions come in
lists, where a header cannot say them; and "Reserve again" names two reservations. As fields, version and identity are in the contract that Swagger shows, and a command says itself what it needs. NEvo needs no change.

## D-3: Random value instead of a counter

Today `int Version` starts at 0 for a hotel that is added again, which breaks AC3. `rowversion` of SQL Server would change by itself, but SQLite, which most tests use, does not have it, and the value is known only after the write. A
new `Guid` at each real change is known before the commit, so the answer can say which version the operation made. EF checks it in the same statement as before.

**Outside the domain since the audit** (R41). No rule of a room, a hotel or a reservation asks for its version, but every method that changes one had to maintain it. Now it is a shadow property that the mapping
declares. Its cost: a projection reads it by its name. The counter of the room in Availability stays, for another reason: a claim is a row of its own, and changing it must raise something on the room.

The migration replaces the column. Existing rows get a value of their own. Going back is possible, with every version at 0. The databases of the example are made anew by the demo.

## D-4: Age from the identity

The backend must tell an old identity whose record is gone from a new one. Alternatives were a time in a second field, which a caller could change on a retry, and keeping the identities for ever. A UUID version 7 has its time inside.

- Too old is 7 days after the time in it. More than one day in the future is refused as malformed: it would outlive its record.
- The time comes from the caller and is not trusted for anything else. A caller who writes a wrong one harms only themselves: the identity is refused, or the version refuses the work.
- A record is removed when both the identity and the acceptance are older than 7 days, plus one hour. So an identity is always refused before its record goes, as N2 asks.

## D-5: A hold for each try

**Before.** The id of a hold was derived from caller and operation, so that a repetition takes over what a failed try left. The document accepted that a late clean-up of the first try could release the
hold of the second one.

**Why it changes.** The owner allowed D-14 only if a failed try can do no harm. With the derived id it can, and two tests in the copy showed it: the same operation with other days was answered as
done while other days were held, and a late `ReleaseHold` freed the days of a stored reservation. The second one can happen in the code of today.

**Chosen.** Each try makes a new id. Availability accepts a hold next to an open one **of the same reservation and the same days**.

| Rejected | Why |
|---|---|
| Put room and days into the derived id | Repairs the first case only |
| The hold knows when it ends, and a release names that time | Two hosts have two clocks |
| The hold keeps a list of tries | Needs a further table and a field in the messages between the modules |
| Availability knows the id of the operation | The domain would hold an identity that exists only for repetition (R41) |

**What it needs.** One condition in the rule for overlapping claims, and one new rule in Reservations: a proposal for exactly the days it holds is refused there with the code of today, because Availability
would accept it now. The hash, the caller and the id of the operation leave the handlers. A side effect is right too: the hold now ends when the reservation says so, and not when the first try would have.

## D-6: Two meanings of a lost race

A write can lose because somebody changed **this reservation**, or because somebody else reserved **the same room** at the same moment. Only in the first case is there something for the user to look at.

**Chosen.** The host tries again, up to three times, with the repetition that NEvo has. The next try reads what is stored now. If the own entity has another version, that is an outdated version and final. If not,
it is judged anew: done, or the real refusal. The two cases need no code any more that tells them apart.

`operation.try-again` stays for the case that every try loses. The tests of these races on SQL Server expected "try again"; they now expect the real answer. It holds for the commands of maintenance and
for the messages between the modules too. An unreachable host is not repeated by the engine, because its error is not of the store; measured in the trial.

## D-7: No additional endpoints or lists

Sending the operation again tells its result and does nothing twice, so a read adds nothing. A list of allowed actions in each answer would be out of date when a countdown ends, and the browser would compute it anyway.

## D-8: One store instead of three mechanisms

Today what belongs to an open step is kept in components, in refs, in contexts of a page, in the navigation state and in receivers found by name, because a panel is built again when the layout changes. The approved drafts add a sixth place. One store above the
pages, whose entries live as long as the address asks for the step, replaces them.

| Rejected | Why |
|---|---|
| A library for state or forms | A new package, and it does not know when an address leaves a step |
| Reducer in each hook, and `sessionStorage` beside it | Keeps the receivers and adds a synchronisation |
| TanStack Query mutations with persistence | Its mutations are repeated by the library. Here nothing may be sent by itself |
| A generic operation with callbacks for each answer | This would be the framework that R9 excludes. `useOperation` returns the answer, and each operation says in its own code what it means |

## D-9: One owner of the panel

Panels are opened and closed by the page of the list today. Two pages overlap for a moment when the place changes, and the old one closes the panel of the new one. A single owner above the pages has no such moment. With it a stay opens from a room without loading the document again, in the tests at three widths. In
a real browser this is still to be checked.

## D-10: Lint from the first day

Repairing 35 violations before the code is divided would be work twice. Switching the rules on at the end would let new ones in. The file with suppressions of ESLint keeps old ones visible and stops new ones.

## D-11: Files next to the host

| Rejected | Why |
|---|---|
| Embedding the files in an assembly, as `NEvo.Iam.AdminUi` does | That package is published. Here it would need the files at every build of the host |
| Calling npm from the project file | The .NET build must not need Node |
| Copying the files into the repository | Generated code to review in each change |

## D-12: Scenarios by hand

A browser tool would be a new package, a new CI step and several minutes for each change, for one example. The rules that can break are tested below it: host tests for the files, addresses and answers, UI tests for the screens. What remains is whether both fit together, and that is run
when a deployment changes. The scenarios are written down so that a person or an agent does the same each time.

## D-13: Changes of NEvo

[F4 to F10](api-draft.md). For each the question was first whether the examples use NEvo wrongly.

| Change | Its need, without Booking | What would be the workaround |
|---|---|---|
| F4 Result of a command | Any handler that makes something the caller needs | An ambient object (A7), or reading again after each write |
| F5 Repeatable operations | Any API whose callers repeat a request after a lost answer | 130 lines of middleware in each application, and a wrong audit |
| F6 Version | Any form that two people can edit | The comparison by hand in each handler, and a rule about what must not be repeated |
| F7 Public translation of errors | Any endpoint that is neither command nor query | A second translation (A9) |
| F8 Query without parameters | A known issue; NEvo.Iam works around it as well | A route by hand |
| F9 Client credentials | A known issue; every service that calls another one | A nested class with a lock (A14) |
| F10 `me` | The console of NEvo itself asks for it | Every host writes it (A26) |

**Looked at and not proposed:** more type parameters for the executors (A13: a class of one's own is enough), a shared API for own rights (D-19), a new permission API (the bindings do it), registration
of handlers by scanning (S7), and commands with a result between hosts (nobody needs it).

## D-14: An identity is remembered only with an outcome

Approved by the owner on 2027-01-01, provided it is safe between services, whatever the front end sends. That is shown by tests in the copy, for both deployments ([list](execution-comparison.md#what-was-tried)),
and it needed the change of D-5. The Tasks take these tests over, and nothing of the old way is removed before they pass in the real code.

What is lost: other contents after a failure for now are no longer refused as `operation.reused`. They are carried out as what they are, a new request, at most once.

## D-15: The scope is in the command

Approved by the owner on 2027-01-01. The permission is judged before anything is read, so no module has to find the hotel first, and the replay of a deletion needs no recorded scope. The hotel is a claim: every
handler reads the entity by its id and this hotel. 403 instead of 404 for a hotel without the right says nothing about whether it exists.

## D-16: Nothing about a replay in the answer

Approved by the owner on 2027-01-01. The first answer and the one of a replay are the same bytes. Who wants to see replays finds them in the trace: the step adds the tag `nevo.operation.replayed`.

**200 and not 204 for a deletion.** The owner left this to the conventions of NEvo: every command without a result is answered with 200 today, by its endpoint, by dispatch and by IAM.

## D-17: A refused identity in the audit

An audited operation whose identity is too old, or was used for something else, leaves **one failed record** (Q18). It is a request that was authorized and refused, like any other refusal, and somebody who
reads the audit should see it. A replay of a remembered refusal leaves none. Nothing extra is needed: this is what the audit does by itself.

## D-18: One layout for every example module

**Decided by the owner on 2027-01-01.** It replaces the flat layout this decision had before. One file for each operation stays.

**Why.** The same part stood in another place in almost every example: permissions in the root, in a folder, in the registration, with the repository or with the entity. A reader has to know where to
look without searching (R40, R43).

```
<Module>/
  <Module>Module.cs       Add<Module>(): registration only
  <Module>Endpoints.cs    Map<Module>(): addresses only
  Authorization/          <Module>Permissions.cs, <Module>Scopes.cs, <Module>Bindings.cs
  Domain/                 aggregates and entities, ids, refusals, domain events
    Services/             a rule of several aggregates that belongs to none of them
    Policies/             a rule that varies: an interface with its variants
  UseCases/               one file for each operation: message, result, handler. What several share stands beside them
  Integration/            mappings to integration events, handlers of the events of other modules
  Contracts/              what other modules may use: integration events, and messages they may send
  Persistence/            DbContext, mapping, reading through the permission, migrations
```

1. The names are fixed. A module leaves out a folder it does not need, and never names it differently. `Services` and `Policies` are there only when the module has one.
2. A folder is used for one file too.
3. The namespace follows the folder.
4. `Domain`, `Contracts` and the endpoints may be projects of their own, as in Booking (`.Domain`, `.Contracts`, `.Api`). The part keeps its name and its contents.
5. The composition of a host stands in the host, never in a module. A permission that a host defines itself stands in an `Authorization/` folder of the host.
6. `Domain/` takes nothing from messaging, persistence or authorization.

What several operations share keeps the name of what it is (`RoomHolds.cs`), not of its kind (`Helpers.cs`).

**The domain decides, the handler puts the steps in order.**

| | Domain: aggregate, service, policy | Application: handler of the use case |
|---|---|---|
| Decides | whether the change is allowed, and what it changes | in which order the steps run |
| Knows | the aggregates and values it is given | `DbContext`, permission, version the user saw, other modules, clock, settings |
| Does | checks the rules, changes the state, raises domain events | loads, calls the domain, saves, dispatches the events, returns the result |
| Answers | `Either<Refusal, T>` | `Either<Exception, T>`; turns a `Refusal` into the exception |

To find the place of a piece of code, ask in this order:

1. Would the rule still hold without a database, HTTP and a second module? Then it is domain.
2. Does it concern one aggregate? It stands on the aggregate. Several? A domain service. Does it vary by configuration or customer? A policy.
3. Is it about the order of steps, repeating, cleaning up, or asking another module? It is application: in the handler, or beside the use cases when several need it.

`TransferMoney` in Concepts is the model: the handler loads two wallets and calls the domain service `MoneyTransfer`, which asks `ITransferFeePolicy` for the fee. `RoomHolds` looks like a domain
service and is none, because it asks Availability. It belongs in `UseCases/`. A domain service that changes several aggregates means one transaction over all of them, so it stays inside one module;
between modules use an integration event or a command. A `*Service` that loads and saves is a handler with another name.

**A difference that stays.** In EventSourcing the methods of the aggregate take the command, and may take the identity of the caller: that is the convention of `NEvo.Ddd.EventSourcing` and what the
example shows. Rule 6 has this one exception, and the walkthrough of EventSourcing says so.

**Where it applies.** All modules under `examples`. `src` stays as it is, because a namespace of a package is public API. Moving files changes no behaviour, no address and no code, and a moved migration
keeps its id.

| Task | Its part |
|---|---|
| `module-layout` | The rule in the coding conventions, the guides and the questions of the review, with [D-20](#d-20-a-module-from-the-table-to-the-screen). It comes before the Tasks below |
| `reservation-pipeline` | Finishes with the flat files it was designed with |
| `management-pipeline` | RoomManagement, and the files of Reservations |
| `reserve-again-command` | The new operation, in the folders of Reservations |
| `booking-queries` | Availability |
| `example-independence` | Concepts, EventSourcing and the permissions in the host of IamConsole. The model of `Refunds` is corrected at the same time |
| `booking-ui-name-and-start` | The name of the screens and both setups of Aspire ([D-20](#d-20-a-module-from-the-table-to-the-screen)) |
| `reference-guides` | The walkthrough, the guides and the READMEs show the layout as it was built |

## D-19: Own rights stay in the modules

The three queries `my-rights` share about ten lines, which turn grants into "all hotels or these". It looks general, but it is right only for a permission with **one** dimension: with two, the values of
each one say nothing alone. A helper in NEvo would invite that mistake. A shared project of Booking would couple modules that are independent on purpose. `OwnProfile` returns the grants unchanged and is another
contract. After F8 each module keeps one query with a public contract of its own, and one line for the endpoint.

## D-20: A module from the table to the screen

The owner asked on 2027-01-01 for the rest of the picture: where the screens go, how they are hosted and connected, and how to do a module that only keeps data. Two things are changed for it, both decided
by the owner on that day: the screens get [a name like the projects](#one-name-for-the-screens), and both setups of Aspire start them. The rest puts together what D-11, the convention for addresses and the front-end architecture say, and names one way for plain data.

### Where the screens go

**One application has one front end, next to its hosts and not in a module:** `NEvo.<System>.Ui`, as in `examples/BookingSystem/NEvo.Booking.Ui`. The same built files are served by the monolith and by the web server in
front of the services.

| Backend | Front end |
|---|---|
| A module, `RoomManagement` | No folder of its own. A feature is what the user works with: `features/rooms` and `features/hotels` both use this module |
| `UseCases/RenameHotel.cs` | `features/hotels/name/`: the operation with its hook, its rules, its texts and their tests. The request is in `features/hotels/api.ts` |
| `UseCases/GetHotels.cs` | `features/hotels/read-model/`: types, request, query. Other features may read only this |
| `my-rights` of the module | what the screens show and offer. The backend decides all the same |
| code of a refusal | the text for it, in the operation that can get it |

Inside the front end the folders and the directions are those of the [front-end architecture](architecture.md#folders). The browser knows addresses and never a host: every request goes to
`/api/<module>/…` of its own origin, so nothing changes when a module becomes a service.

| Rejected | Why |
|---|---|
| A folder `Ui/` in each module | A screen often needs several modules: a room shows its present stay. The .NET build would need Node |
| One front end for each module | Sign-in, navigation, rights and the chosen hotel would exist three times |

A package that is published with screens of its own, such as `NEvo.Iam.AdminUi`, embeds its files. That is a product for other applications, not a module of one.

### One name for the screens

The projects are called `NEvo.Booking.*`, but the screens were in `web`, in a package `nevo-booking-web`, while their image, the class of the host and the setting already said `ui`. Now it is `Ui` everywhere:

| Part | Name |
|---|---|
| Folder with the sources, beside the projects | `NEvo.Booking.Ui` |
| Package of npm | `nevo-booking-ui` |
| Built files | `NEvo.Booking.Ui/dist`; in a published host the folder `ui` |
| Host | `BookingUi.cs`, `UseBookingUi()`, setting `Ui:Path` |
| Docker | stage `ui-build`, target and service `ui`, image `nevo-booking-ui`, `docker/ui.conf`, `docker/ui.inc` |
| Aspire | resource `Ui` |

`NEvo.Booking.Web` was rejected: `.Web` is the name of packages with endpoints of ASP.NET (`NEvo.Messaging.Web`, `NEvo.Iam.Web`). `web/iam` keeps its name: it is the source of packages of the framework
(`NEvo.Iam.AdminUi` and the login pages) and no application of an example.

The folder is renamed by `booking-ui-name-and-start`, after the last Task that changes screens. **Until then the folder is `web`**, and the other documents and Tasks that say so are right.

### How the screens are hosted

Four ways, each with a complete example here. The built files are the same in the first two: only `/config.json` and what answers `/api` differ.

| Way | When | Example | Address |
|---|---|---|---|
| A. By the host of the modules | a monolith | `NEvo.Booking.Monolith` | 7210 |
| B. By a web server in front of the services | several services | target `ui` of the `Dockerfile`, with Docker Compose and with Aspire | 7209 |
| C. From a package | screens that other applications take over | `NEvo.Iam.AdminUi` in `NEvo.IamConsole.Host` | 7443, `/admin` |
| D. By the development server | while you write screens | `npm run dev` | 7209 |

**A. By the host of the modules.** Three places, and the host stays an ordinary .NET application:

```xml
<!-- NEvo.Booking.Monolith.csproj: a published host takes the built files along -->
<Content Include="../NEvo.Booking.Ui/dist/**/*" Link="ui/%(RecursiveDir)%(Filename)%(Extension)" CopyToPublishDirectory="PreserveNewest" />
```

```json
// appsettings.Development.json: without publishing, read them where npm puts them
"Ui": { "Path": "../NEvo.Booking.Ui/dist" }
```

```csharp
// Program.cs: endpoints first, the screens last
app.MapRoomManagementEndpoints();
app.MapAvailabilityEndpoints();
app.MapReservationsEndpoints();
app.MapNevoIam("/api/iam");
app.UseBookingSwagger(redirectRoot: false);
app.UseBookingUi();
```

```bash
# in examples/BookingSystem/NEvo.Booking.Ui, then in the root of the repository
npm ci && npm run build
dotnet run --project examples/BookingSystem/NEvo.Booking.AppHost --launch-profile monolith     # http://localhost:7210
```

**B. By a web server in front of the services.** One address for the browser. The web server serves the files, makes `/config.json`, and sends each prefix to its service:

```nginx
location ~ ^/api/room-management(/|$) {
  set $upstream ${ROOM_MANAGEMENT_URL};
  proxy_pass $upstream;
}
```

```csharp
// NEvo.Booking.AppHost: the same image as in Docker Compose, as the admin console is started already
builder.AddDockerfile("Ui", "../../..", "examples/BookingSystem/Dockerfile", "ui")
    .WithHttpEndpoint(port: 7209, targetPort: 80)
    .WithEnvironment("IDENTITY_URL", "https://localhost:7204")
    .WithEnvironment("ROOM_MANAGEMENT_URL", roomManagement.GetEndpoint("http"))
    .WithEnvironment("AVAILABILITY_URL", availability.GetEndpoint("http"))
    .WithEnvironment("RESERVATIONS_URL", reservations.GetEndpoint("http"))
    .WithHttpHealthCheck("/config.json")
    .WaitFor(identity);
```

`docker compose up --build --wait` or the profile `microservices` of Aspire starts it. The rest under `/api` and everything under `/internal` is 404 there. These two snippets are the intended form; the Task
runs them and corrects them here if they have to differ.

**C. From a package.** The files are embedded in the assembly, so a host needs one line, `app.MapNevoIamAdminUi("/admin")`, and no Node. It is right for screens that are a product of their own. An application
does not need it for its own screens (D-11).

**D. By the development server.** Changes are seen at once. It takes the place of B at the same address, so stop the resource `Ui` in the dashboard of Aspire first. It talks to the services, not to the
monolith.

### How a module is connected

The host is the only place that knows all modules. A new module needs these lines there, and none in another module:

| # | In the monolith | Where |
|---|---|---|
| 1 | Reference to `<Module>` and `<Module>.Api` | the project file |
| 2 | `AddBookingDbContext<XDbContext>(XDbContext.Schema)`: the same connection and transaction, a schema and a history of migrations of its own. The migrations run before the host starts | `Program.cs`, data |
| 3 | `.TrackChangesIn<XDbContext>()` when its changes are audited | `Program.cs`, audit |
| 4 | `AddX()`, and its options from the configuration | `Program.cs`, modules |
| 5 | `AddXPermissions()`, and the permissions in the roles that need them | `MonolithAuthorization.cs` |
| 6 | `MapXEndpoints()`, at `/api/<module>`, **before** `UseBookingUi()` | `Program.cs` |

`AddBookingOperations()` is there once for the host. A module needs nothing for it: its commands implement `IRepeatableMessage` when they may be repeated.

**The screens** need one line in the whole host, `app.UseBookingUi()`, after all endpoints:

1. `npm ci` and `npm run build` in `NEvo.Booking.Ui` make its `dist`. In Development the host reads it from there (`Ui:Path`), in a published host from the folder `ui` beside it. Publishing copies it.
2. The order of an answer: an endpoint, a file, 404 for what is left under `/api`, `/internal`, `/iam`, `/health` and `/alive`, and for everything else the page. So an address of a panel can be opened
   directly, and a wrong address of the API is never answered with a page.
3. `/config.json` tells the browser where to sign in. The identity host has to know the address of the monolith for `/callback` and `/signed-out`.
4. Without a build the host starts, and `/` says how to make one. Reloading while you write works with `npm run dev` and the services; for the monolith build again.

**As a service of its own** the module gets a host with the same calls for this one module, and what only a split needs: inbox and outbox, `/internal/messages/dispatch`, and a permission for its callers. The
front end gets one rule for the prefix in `docker/ui.inc` and one in `vite.config.ts`. Module, endpoints and screens stay as they are.

It is done when: the addresses are in `HostAddressTests` for both deployments, `ModuleReferenceTests` and the check of the handlers see the module, a user without a right gets 403 and sees no action, and the
screen does the operation in the monolith from the built files.

### Plain data

A module is plain when it creates, reads, changes and deletes, and its rules look at one record or at whether others still use it. RoomManagement is the model, and its hotels are the shortest example.

**What stays away:** aggregates, domain events, typed ids, the packages of DDD, a repository. **What stays:** permission, version, audit, one file for each operation, `Either` to the border. They are not
there for the rules but for two people who work at the same time.

| Operation | File and address | What it has to do |
|---|---|---|
| List | `GetHotels.cs`, `GET /api/room-management/hotels` | through `authorizer.For<T>().Query(…)`, in a fixed order, with a limit, in the database. Each item has its version |
| Add | `AddHotel.cs`, `POST …/hotels` | the browser chooses the id. An id that is there is refused and never becomes a change |
| Change | `RenameHotel.cs`, `POST …/hotels/rename` | load by id and scope, `RequireVersion`, change, save, return the new version |
| Delete | `DeleteHotel.cs`, `POST …/hotels/delete` | the same, and refuse while something still uses it: `hotel.has-rooms` |
| Take out of use | `DeactivateRoom.cs`, `POST …/rooms/deactivate` | instead of deleting when other modules point to it. It publishes an integration event |

```csharp
[RequirePermission<ManageHotels>]
public sealed record RenameHotel(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] string Name,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedHotel>, IRepeatableMessage;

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
            .Bind(current => current.Rename(command.Name).MapLeft(RefusalTranslation.ToException))
            .BindAsync(async _ =>
            {
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, SavedHotel>(new SavedHotel(db.VersionOf(hotel)));
            });
    }
}
```

- The entity is a plain class in `Domain/` with a private setter and one method for each change. The method checks the values and answers with a refusal. ASP.NET checks only that the fields are there.
- **Version** wherever two people can edit the same record. **`OperationId`** wherever the screen offers "Try again". A command with neither need has neither, such as `RenameShop` in Concepts.
- One command says what the user does. There is no `UpdateHotel` with every field: a form with two fields that are saved together is one command, and "take out of use" is another.

| Rejected | Why |
|---|---|
| A generic handler or endpoint for create, read, update and delete | Permission, refusals, audit and events differ for each operation, so it would be a set of switches (R40) |
| A generic form or table in the front end | The owner decided against it with N9. What is really the same is there already: `useOperation`, the drafts and the list with a panel |
| `PUT`, `PATCH` and `DELETE` | The command endpoint of NEvo takes `POST`, and an operation with a name of its own says more than a method |

**In the front end** the same five are: `list/` with the rows, `details/` as the panel, `add/`, `change/` or `name/`, and `delete/` or `take-out-of-use/`. A draft has only what was typed, and the version
the user has seen. After a conflict it stays, next to the present values.

**When plain is no longer enough:** a refusal depends on the state the record is in, the same rule stands in two handlers, or a change must have a consequence in the same module. Then the entity
becomes an aggregate. Folders, files and addresses stay.

## Consequences

- Every caller of a changed endpoint sends the hotel, an identity and, for an existing entity, the version. The demo script gets a small helper.
- `operation.*` are new codes. They are documented once, for both modules.
- One migration for each module that removes its table, and a first one for the table of the host.
- F4 is breaking for a decorator of `ICommandDispatcher`, F10 for a host with its own `me`.
- F1 changes a default that is compiled into callers: an application gets it with its next build.

## Follow-up ideas, not part of this Specification

- `NEvo.Iam` could use the version of F6 instead of its own revision.
- The account of the first administrator: each host writes that setup itself today (`IdentitySetup`), because the bootstrap of IAM creates no account by design.
- The controlled secondary stack in [Nevo UI](nevo-ui-proposal.md).
