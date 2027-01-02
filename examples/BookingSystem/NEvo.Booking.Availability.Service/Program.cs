using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Availability.Service;
using NEvo.Booking.Availability.Service.Authorization;
using NEvo.Booking.ServiceHosting;

// Availability as a service of its own: the module of the monolith, with a database of its own. It hears of rooms through /dispatch.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// messaging
builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddEvents();
builder.Services.AddBookingServiceMessaging();

// data: one connection for every context
builder.Services.AddBookingDatabase();
builder.Services.AddBookingDbContext<AvailabilityDbContext>(AvailabilityDbContext.Schema);
builder.Services.AddBookingDbContext<MessagingDbContext>(MessagingDbContext.Schema);
builder.Services.AddBookingAudit("booking-availability", log => log.TrackChangesIn<AvailabilityDbContext>());

// modules
builder.Services.AddAvailability();

builder.Services.AddServiceAuthorization(builder.Configuration, builder.Environment);
builder.Services.AddBookingSwagger(builder.Configuration, "NEvo.Booking.Availability.Service");

var app = builder.Build();

app.MapDefaultEndpoints();
app.UseAuthentication();
app.UseAuthorization();

app.MapBookingServiceDispatch<CallAvailability>();
app.MapAvailabilityEndpoints();
app.UseBookingSwagger();

await app.MigrateBookingDatabaseAsync(); // before the host starts

app.Run();

// Lets WebApplicationFactory<Program> start this host in tests.
public partial class Program;
