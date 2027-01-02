using NEvo.Booking.RoomManagement;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Booking.RoomManagement.Service;
using NEvo.Booking.RoomManagement.Service.Authorization;
using NEvo.Booking.ServiceHosting;

// RoomManagement as a service of its own: the module of the monolith, with a database of its own. Its events leave through the outbox.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// messaging
builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddEvents();
builder.Services.AddBookingServiceMessaging();

// what other services get from this one
builder.Services.AddBookingServiceEventReceiver(
    builder.Configuration, "availability", typeof(RoomRegistered), typeof(RoomDeactivated));

// data: one connection for every context
builder.Services.AddBookingDatabase();
builder.Services.AddBookingDbContext<RoomManagementDbContext>(RoomManagementDbContext.Schema);
builder.Services.AddBookingDbContext<MessagingDbContext>(MessagingDbContext.Schema);
builder.Services.AddBookingOperations();
builder.Services.AddBookingAudit("booking-roommanagement", log => log.TrackChangesIn<RoomManagementDbContext>());

// modules
builder.Services.AddRoomManagement();

builder.Services.AddServiceAuthorization(builder.Configuration, builder.Environment);
builder.Services.AddBookingSwagger(builder.Configuration, "NEvo.Booking.RoomManagement.Service");

var app = builder.Build();

app.MapDefaultEndpoints();
app.UseAuthentication();
app.UseAuthorization();

app.MapBookingServiceDispatch<CallRoomManagement>(o => o.AcceptQuery<GetRoomNames, IReadOnlyList<RoomName>>());
app.MapRoomManagementEndpoints();
app.UseBookingSwagger();

await app.MigrateBookingDatabaseAsync(); // before the host starts

app.Run();

// Lets WebApplicationFactory<Program> start this host in tests.
public partial class Program;
