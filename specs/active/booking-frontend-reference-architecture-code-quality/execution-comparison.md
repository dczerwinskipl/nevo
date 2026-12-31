# How an operation is carried out: the alternatives

The comparison that [R47 and AC49](overview.md#requirements) ask for. It answers Q10, Q11, Q13 and Q16. The chosen design is in
[Design & contracts](backend.md#how-an-operation-is-carried-out), the types in the [API draft](api-draft.md), the decisions in [Decisions](decisions.md).

Marked **tried**: seen in a throwaway copy of the repository, in which alternative B was built for all operations of Reservations, rooms and hotels, in both
deployments and on SQL Server. Everything else follows from reading the code of NEvo.

## The alternatives

| | Mechanism | Result |
|---|---|---|
| **A** | Only what NEvo has today. The application writes two middlewares and registers them at public stages of the pipeline | Not viable: it cannot hold [N10](behaviour.md#n10-what-the-audit-records), and a handler still cannot return its version |
| **B** | NEvo gets the middlewares, commands with a result, and a version of an entity. The application gives a table | **Recommended** |
| **C** | A runner in front of the pipeline, as today, moved into NEvo as a kind of endpoint | Rejected: it is the cause of A1 to A4 in another place |
| **D** | The handler calls `operations.OnceAsync(command, work)` itself | Rejected: see below |

**Common to all of them** is what the owner approved on 2026-12-31: every command names its hotel, so the permission is judged from the command alone; the operation is remembered in the
transaction of its change, so a first try that failed for now leaves nothing.

**C.** In front of the pipeline nobody has authorized, audited or translated an error yet. So the runner has to do all three a second time, wherever its code is.
A command that arrives in another way, from a job or another module, would not be protected.

**D.** It is the most explicit one, but it does not work without help. The audit writes "succeeded" for a replay, because the handler ran. A refusal rolls the
transaction back, so it can be remembered only afterwards, when the handler is no longer running. And each handler can forget the call.

## The consumer, alternative A

What an application writes once, today with public types only:

```csharp
public sealed class RememberedOperation                       // a table in the application's DbContext
{
    public required string Caller { get; init; }
    public required Guid OperationId { get; init; }
    public required string Fingerprint { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public string? Code { get; set; }
    public string? Detail { get; set; }
    public Guid? Version { get; set; }
}

public sealed class OperationResult { public Guid? Version { get; set; } }      // scoped: ICommandHandler returns Unit

// After the permission (200), inside the transaction of the message: claims the row, or answers from it.
public sealed class RememberOperation(OperationsDbContext db, OperationResult made, ICurrentIdentity caller, TimeProvider clock)
    : IMessageProcessingHandlerMiddleware
{
    public Task<Either<Exception, object>> ExecuteAsync(
        IMessageHandler messageHandler, IMessage message, IMessageContext context,
        Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken);   // about 80 lines
}

// Around the transaction: writes the refusal after the rollback, in a new scope.
public sealed class RememberRefusal(IServiceScopeFactory scopes, TimeProvider clock) : IMessageProcessingMiddleware
{
    public Task<Either<Exception, object>> ExecuteAsync(
        IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken);   // about 50 lines
}

services.AddMessageProcessingMiddleware<RememberRefusal>(350);
services.AddMessageProcessingHandlerMiddleware<RememberOperation>(250);
services.AddScoped<OperationResult>();
```

The change of a room, with its endpoint:

```csharp
[RequirePermission<ManageRooms>]
public sealed record ChangeRoom(Guid HotelId, Guid RoomId, string Name, int Capacity, Guid Version, Guid OperationId) : Command, IUserOperation;

[Audited("rooms.change")]
public sealed class ChangeRoomHandler(RoomManagementDbContext db, IAuditLog audit, OperationResult made) : ICommandHandler<ChangeRoom>
{
    public async Task<Either<Exception, Unit>> HandleAsync(ChangeRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        var room = await db.Rooms.SingleOrDefaultAsync(x => x.HotelId == command.HotelId && x.Id == command.RoomId, cancellationToken);
        if (room is null)
            return new RoomNotFoundException(command.RoomId);
        if (room.Version != command.Version)
            return new MessageRefusedException("concurrency-conflict", "Somebody changed it.");
        return await room.Change(command.Name, command.Capacity).MapLeft(RefusalTranslation.ToException).BindAsync(async _ =>
        {
            audit.Record(new AuditEvent("room.changed", Target: $"room:{room.Id}"));
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateConcurrencyException) { return new MessageRefusedException("concurrency-conflict", "Somebody changed it."); }
            made.Version = room.Version;                       // forgotten: the answer has no version, and nothing notices it
            return Right<Exception, Unit>(unit);
        });
    }
}

// The translation of errors in NEvo is internal, so the application has its own (A9).
app.MapPost("/api/room-management/rooms/change", async (
    ChangeRoom command, ICommandDispatcher commands, OperationResult made, CancellationToken cancellationToken) =>
    (await commands.DispatchAsync(command, cancellationToken)).Match(_ => Results.Ok(new { made.Version }), BookingProblems.From)).RequireAuthorization();
```

`AddHotel` and `DeleteHotel` look the same: the creation without the comparison, the deletion without `made.Version`.

## The consumer, alternative B

Everything of an application, complete. The host:

```csharp
public sealed class OperationsDbContext(DbContextOptions<OperationsDbContext> options) : DbContext(options), IOperationDbContext
{
    public DbSet<OperationRow> Operations => Set<OperationRow>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyOperationConfiguration("operations");
}

services.AddBookingDbContext<OperationsDbContext>("operations");       // exists: connection, transaction and migration of a context
services.AddOperations();
services.AddEntityFrameworkOperations<OperationsDbContext>();
```

The module:

```csharp
// Permissions.cs: the hotel of a command is the hotel it names
bindings.For<ChangeRoom>().Dimension(HotelScope.Hotel, command => command.HotelId);
bindings.For<AddHotel>().Dimension(HotelScope.Hotel, command => command.HotelId);
bindings.For<DeleteHotel>().Dimension(HotelScope.Hotel, command => command.HotelId);

// RoomManagementDbContext
modelBuilder.Entity<Room>(room => { /* columns */ room.HasVersion(); });
modelBuilder.Entity<Hotel>(hotel => { /* columns */ hotel.HasVersion(); });

// Endpoints
app.MapCommandEndpoint<ChangeRoom, SavedRoom>("/api/room-management/rooms/change").RequireAuthorization();
app.MapCommandEndpoint<AddHotel, SavedHotel>("/api/room-management/hotels").RequireAuthorization();
app.MapCommandEndpoint<DeleteHotel>("/api/room-management/hotels/delete").RequireAuthorization();
```

A change with a version:

```csharp
public sealed record SavedRoom(Guid Version);

[RequirePermission<ManageRooms>]
public sealed record ChangeRoom(Guid HotelId, Guid RoomId, string Name, int Capacity, Guid Version, Guid OperationId)
    : Command<SavedRoom>, IRepeatableMessage;

[Audited("rooms.change")]
public sealed class ChangeRoomHandler(RoomManagementDbContext db, IAuditLog audit) : ICommandHandler<ChangeRoom, SavedRoom>
{
    public Task<Either<Exception, SavedRoom>> HandleAsync(ChangeRoom command, IMessageContext context, CancellationToken cancellationToken) =>
        db.FindRoomAsync(command.HotelId, command.RoomId, cancellationToken)
            .BindAsync(room => db.RequireVersion(room, command.Version))
            .BindAsync(room => room.Change(command.Name, command.Capacity)
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(async _ =>
                {
                    audit.Record(new AuditEvent("room.changed", Target: $"room:{room.Id}"));
                    await db.SaveChangesAsync(cancellationToken);
                    return Right<Exception, SavedRoom>(new SavedRoom(db.VersionOf(room)));
                }));
}

internal static class RoomLookup
{
    // The hotel of the command is only a claim of the caller. That the room is in it is asked here, with every read for a change.
    public static async Task<Either<Exception, Room>> FindRoomAsync(
        this RoomManagementDbContext db, Guid hotelId, Guid roomId, CancellationToken cancellationToken) =>
        await db.Rooms.SingleOrDefaultAsync(room => room.HotelId == hotelId && room.Id == roomId, cancellationToken) is { } room
            ? room
            : new RoomNotFoundException(roomId);
}
```

A creation:

```csharp
[RequirePermission<ManageHotels>]
public sealed record AddHotel(Guid HotelId, string Name, Guid OperationId) : Command<SavedHotel>, IRepeatableMessage;

[Audited("hotels.add")]
public sealed class AddHotelHandler(RoomManagementDbContext db, IAuditLog audit) : ICommandHandler<AddHotel, SavedHotel>
{
    public async Task<Either<Exception, SavedHotel>> HandleAsync(AddHotel command, IMessageContext context, CancellationToken cancellationToken)
    {
        if (await db.Hotels.AnyAsync(hotel => hotel.Id == command.HotelId, cancellationToken))
        {
            return Refusals.HotelAlreadyAdded.ToException();
        }

        return await Hotel.Add(command.HotelId, command.Name)
            .MapLeft(RefusalTranslation.ToException)
            .BindAsync(async hotel =>
            {
                db.Hotels.Add(hotel);
                audit.Record(new AuditEvent("hotel.added", Target: $"hotel:{hotel.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, SavedHotel>(new SavedHotel(db.VersionOf(hotel)));
            });
    }
}
```

A deletion has no result, so it is an ordinary command that can be repeated:

```csharp
[RequirePermission<ManageHotels>]
public sealed record DeleteHotel(Guid HotelId, Guid Version, Guid OperationId) : Command, IRepeatableMessage;

[Audited("hotels.delete")]
public sealed class DeleteHotelHandler(RoomManagementDbContext db, IAuditLog audit) : ICommandHandler<DeleteHotel>
{
    public Task<Either<Exception, Unit>> HandleAsync(DeleteHotel command, IMessageContext context, CancellationToken cancellationToken) =>
        db.FindHotelAsync(command.HotelId, cancellationToken)
            .BindAsync(hotel => db.RequireVersion(hotel, command.Version))
            .BindAsync(async hotel =>
            {
                if (await db.Rooms.AnyAsync(room => room.HotelId == hotel.Id, cancellationToken))
                {
                    return Refusals.HotelHasRooms.ToException();
                }

                db.Hotels.Remove(hotel);
                audit.Record(new AuditEvent("hotel.deleted", Target: $"hotel:{hotel.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, Unit>(unit);
            });
}
```

A test, with helpers that exist in `tests/NEvo.Booking.Tests`:

```csharp
[Fact]
public async Task ChangeRoom_SentTwice_IsDoneOnceAndAnsweredTheSame()
{
    // Arrange
    await using var system = new MonolithSystem(Users.All);
    var manager = system.RoomManagement(Users.ManagerOfA);
    var roomId = await manager.RegisteredAsync(Hotels.A, "101");
    var seen = (await manager.RoomsAsync()).Items.Single().Version;
    var change = new { hotelId = Hotels.A, roomId, name = "Oak", capacity = 3, version = seen, operationId = Guid.CreateVersion7(system.Clock.GetUtcNow()) };

    // Act
    var first = await manager.PostAsJsonAsync("/api/room-management/rooms/change", change);
    var second = await manager.PostAsJsonAsync("/api/room-management/rooms/change", change);

    // Assert
    first.StatusCode.Should().Be(HttpStatusCode.OK);
    (await second.Content.ReadAsStringAsync()).Should().Be(await first.Content.ReadAsStringAsync());
    (await system.RoomManagementAuditAsync()).Count(record => record.Operation == "rooms.change").Should().Be(1);
}
```

## The paths

"T" is the one transaction of the message; "N" is a short one of its own. Permission, audit and claim are steps of the pipeline in B. In A the claim is a step that the application wrote.

| Path | A | B |
|---|---|---|
| First request, done | Permission. T: claim, handler, audit "succeeded", version from the ambient object, commit | Permission. T: claim, handler, audit "succeeded", result into the row, commit. **Tried** |
| First, refused by a rule or an outdated version | T is rolled back. Audit "failed" in N. The refusal is remembered in N | The same. **Tried** |
| First, without the right | 403 before the claim. Audit "denied" in N. Nothing is remembered | The same. **Tried** |
| Replay, done | Permission again, then the row: 200 with the version. No record of the audit | Permission again, then the row: the result as it was. No record. **Tried** |
| Replay, refused | Permission again, then the row: the refusal. **The audit writes a second "failed"**: only NEvo itself can tell it that this was a replay | Permission again, then the row: the refusal. No record. **Tried** |
| Replay after a deletion | The hotel is in the command, so the permission needs no entity. Then the row | The same. **Tried** |
| Replay after the right was taken away | 403, "denied". The row is not read | The same. **Tried** |
| Two copies at two hosts | The second one waits in the database for the row of the first one, then reads it. After a rollback it goes on by itself | The same. **Tried** with and without `READ_COMMITTED_SNAPSHOT` |
| Host stops before or during the commit | The database ends T: nothing remains, the next try does the work | The same. **Tried** by ending the connection |
| Host stops after the commit, or the answer of the commit is lost | The next try finds the row | The same. **Tried**: 500 first, then 200 with the first result, one "succeeded" |
| Asks another module, in one host | In T. Everything is rolled back together | The same. **Tried** |
| Asks another module, over the network | The hold remains and ends by itself. The next try makes a hold of its own ([D-5](decisions.md#d-5-a-hold-for-each-try)) | The same. **Tried**, late messages of the first try included |

## The points of attention

| # | A | B |
|---|---|---|
| 1 Authorization before disclosure | Holds while every command has a binding for its hotel. A forgotten one is not noticed, because the check inside the pipeline is internal: the replay would be answered with "has the right somewhere" | The step refuses to work when the permission was not judged on the message itself. The first request of a wrongly bound command fails with a sentence that says what is missing |
| 2 Replay after a deletion | From the command | From the command |
| 3 Permission taken away | Judged at each request | Judged at each request |
| 4 Records and transactions | One transaction for an operation that is done, one more for a refusal | The same |
| 5 Several hosts | The key of the row | The key of the row |
| 6 Audit | **Wrong for a replayed refusal** | Every row of [N10](behaviour.md#n10-what-the-audit-records) |
| 7 Inbox | Not used: it knows an id, but no caller, contents, refusal, result or age, and it leaves out what stays in the process | Not used, for the same reasons. It stays what it is: protection against a message delivered twice |
| 8 Result and concurrency | An ambient object for the result (A7 stays). The two kinds of concurrency are told apart by hand in each handler (A8 stays) | The result is the return value. An outdated version and a lost race are two types of NEvo |
| 9 Compatibility | Nothing changes | One new member of `ICommandDispatcher`; everything else is added ([list](api-draft.md#compatibility)) |

## What changes in NEvo, and why the parts of today are not enough

| Need | Why not with what exists |
|---|---|
| A command that returns a value | `ICommandHandler<T>` and `ICommandDispatcher` return `Unit`. A query can return a value, but it has no transaction of its own for a write, and its name says the opposite |
| Remembered operations | The inbox differs in meaning (point 7). Putting caller, contents, refusals, results and expiry into it would change it for every present user |
| The signal to the audit | `NEvo.Messaging.Audit` takes a message for a repetition only when no handler ran **and** there was no error. A remembered refusal is an error |
| A version for the user | A lost race is supported, a version sent by a client is not: each handler has to compare it, and a retry would repeat a refusal that must not be repeated |

All four came up in the same example, but none of them knows a hotel, a room or a user interface. `NEvo.Iam` keeps a revision of its own and could use the version later; that is not
proposed here.

## What becomes simpler, and what does not

Compared with the code of today:

- **Gone:** `NEvo.Booking.Operations` and `NEvo.Booking.Operations.Api`, `ReservationAccess`, `RoomManagementAccess`, `ReservationPersistence`, `CurrentOperation`, the audit by hand,
  eight `catch` blocks, one table and one cleaning service for each module, the version in three domain classes and in every `Change` method, and the derived id of a hold.
- An endpoint is one line. A handler has the same shape as any other handler of NEvo.
- **Not simpler:** the rules of N2 are still there, now in NEvo, about 200 lines with tests of their own. A reader of the example meets them as documentation, not as code.
- **New to learn:** `Command<TResult>`, `IRepeatableMessage`, `HasVersion`. A command that needs none of them looks as before.
- **More to send:** every command has `hotelId`.
- **A cost of the shadow version:** a list that shows versions reads them with `EF.Property<Guid>(entity, "Version")` in its projection.

## What was tried

In the copy, on SQL Server unless said otherwise:

| Tried | Result |
|---|---|
| Duplicate requests at two hosts, and connections ended from outside, for every operation, in both deployments | One effect each. A killed connection is repaired inside the same request, because the host tries again |
| A second copy that surely arrives while the first one runs, done and refused | It waits and gives the same answer |
| The answer of the commit is lost before and after the commit | The repetition finds the truth. The audit has one "succeeded", with an "outcome unknown" next to it when the commit did not happen |
| One request of each kind, looking at the audit | Exactly the rows of N10. Three of nine requests are remembered: one done, two refused |
| Same identity, other days, after a first try that left a hold (services) | **Failed** with a hold id derived from the operation: the new days were reported as held and were free. Passes with a hold for each try |
| Late `ReleaseHold`, late `HoldRoom` and `ReleaseHold` again, all of the first try, after the second one is done (services) | **Failed** with the derived id: the late release freed the days of the stored reservation. Passes with a hold for each try, for reserving and for changing dates |
| The same in the monolith | Passes. Everything of the first try was rolled back |
| Two requests with one identity and different days, at the same moment at two hosts, both deployments, the first one done or failing after its hold | Never two effects. After success the second one is `operation.reused`, after a failure it is done with its own days |
| The tests of Booking that do not need SQL Server | All pass, except those that expect one of the answers the owner has changed |
| 1,020 tests of the eight packages of NEvo that changed | All pass |
| 775 tests of IAM, its web and identity packages, DDD, event sourcing, the audit store, Concepts and the EventSourcing example | All pass |

Not tried: the cleaning of old rows, and migrations. The Tasks test them.
