using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Reservations;
using NEvo.Booking.Reservations.Contracts;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Booking.Reservations.Service;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.ServiceHosting;

// Reservations as a service of its own: the module of the monolith, with a database of its own. It asks the other services over
// REST, and its events leave through the outbox. No service calls it, so it has no /dispatch.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// messaging
builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddEvents();
builder.Services.AddBookingServiceMessaging();

// what this service asks of the others, and what it tells them
builder.Services.AddBookingServiceDispatcher(
    builder.Configuration, "availability", typeof(HoldRoom), typeof(ConfirmClaim), typeof(ReleaseHold));
builder.Services.AddBookingServiceDispatcher(builder.Configuration, "rooms", typeof(GetRoomNames));
builder.Services.AddBookingServiceEventReceiver(
    builder.Configuration, "availability", typeof(ReservationCancelled), typeof(PeriodGivenUp));
// The transaction is open while Availability is asked, so a call may take this long at most, the repetitions of ServiceDefaults
// included. A resilience handler added to this client would replace the limit with none.
builder.Services.AddHttpClient("availability", client => client.Timeout = TimeSpan.FromSeconds(5));
// The names of rooms are for display only: a list does not wait long for them.
builder.Services.AddHttpClient("rooms", client => client.Timeout = TimeSpan.FromSeconds(2));

// data: one connection for every context
builder.Services.AddBookingDatabase();
builder.Services.AddBookingDbContext<ReservationsDbContext>(ReservationsDbContext.Schema);
builder.Services.AddBookingDbContext<MessagingDbContext>(MessagingDbContext.Schema);
builder.Services.AddBookingOperations();

// modules
builder.Services.AddReservations();
builder.Services.Configure<ReservationOptions>(builder.Configuration.GetSection("Reservations"));

builder.Services.AddServiceAuthorization(builder.Configuration, builder.Environment);
builder.Services.AddBookingSwagger(builder.Configuration, "NEvo.Booking.Reservations.Service");

var app = builder.Build();

app.MapDefaultEndpoints();
app.UseAuthentication();
app.UseAuthorization();

app.MapReservationsEndpoints();
app.UseBookingSwagger();

await app.MigrateBookingDatabaseAsync(); // before the host starts

app.Run();

// Lets WebApplicationFactory<Program> start this host in tests.
public partial class Program;
