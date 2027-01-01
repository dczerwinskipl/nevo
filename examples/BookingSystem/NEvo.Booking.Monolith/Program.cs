using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Monolith;
using NEvo.Booking.Monolith.Iam;
using NEvo.Booking.Reservations;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Booking.RoomManagement;
using NEvo.Booking.RoomManagement.Persistence;

// All modules in one host: their data shares one database and one transaction, so there is no outbox and no inbox. Roles and
// grants are managed by embedded IAM, which has a database of its own.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// messaging
builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddEvents();
builder.Services.AddTransactionalMessaging();

// data: one connection for every context
builder.Services.AddBookingDatabase();
builder.Services.AddBookingDbContext<RoomManagementDbContext>(RoomManagementDbContext.Schema);
builder.Services.AddBookingDbContext<AvailabilityDbContext>(AvailabilityDbContext.Schema);
builder.Services.AddBookingDbContext<ReservationsDbContext>(ReservationsDbContext.Schema);
builder.Services.AddBookingOperations();
builder.Services.AddBookingAudit("booking-monolith", log => log
    .TrackChangesIn<RoomManagementDbContext>()
    .TrackChangesIn<AvailabilityDbContext>());

// modules
builder.Services.AddRoomManagement();
builder.Services.AddAvailability();
builder.Services.AddReservations();
builder.Services.Configure<ReservationOptions>(builder.Configuration.GetSection("Reservations"));

builder.Services.AddMonolithAuthorization(builder.Configuration);
builder.Services.AddBookingSwagger(builder.Configuration, "NEvo.Booking.Monolith");

var app = builder.Build();

app.MapDefaultEndpoints();
app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'self'";
    await next(context);
});
app.UseAuthentication();
app.UseAuthorization();

app.MapRoomManagementEndpoints();
app.MapAvailabilityEndpoints();
app.MapReservationsEndpoints();
app.MapNevoIam("/api/iam");
app.UseBookingSwagger(redirectRoot: false);
app.UseBookingUi();

await app.MigrateBookingDatabaseAsync(); // before the host starts
await app.MigrateIamAsync();

app.Run();

// Lets WebApplicationFactory<Program> start this host in tests.
public partial class Program;
