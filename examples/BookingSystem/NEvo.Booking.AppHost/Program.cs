using Aspire.Hosting.Dotnet;

// Starts the booking system in one of its two setups, chosen by the launch profile: `monolith` (all modules in one host, one
// database, embedded IAM) or `microservices` (one host and one database per module). Everything else is the same in both.
var builder = DistributedApplication.CreateBuilder(args);

var setup = builder.Configuration["Booking:Setup"] ?? "monolith";
if (setup is not ("monolith" or "microservices"))
    throw new InvalidOperationException($"'Booking:Setup' must be 'monolith' or 'microservices' (found '{setup}').");

// Where the services take the roles of users from, each the name of the launch profile it starts them with. The monolith has
// embedded IAM and does not read it.
var mode = builder.Configuration["Authorization:Mode"] ?? "local-roles";
if (mode is not ("local-roles" or "claims-roles"))
    throw new InvalidOperationException($"'Authorization:Mode' must be 'local-roles' or 'claims-roles' (found '{mode}').");

var sqlServerPassword = builder.AddResource(new ParameterResource("sqlServerPassword", _ => "b~Q3XEHg}BvdNt1c", false));
var sqlServer = builder.AddSqlServer("sql", sqlServerPassword, 65104)
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent)
    .PublishAsContainer();

// A test mailbox: it accepts every message and delivers none. Read them on http://localhost:7208.
var mail = builder.AddContainer("Mail", "axllent/mailpit", "v1.35.1")
    .WithHttpEndpoint(port: 7208, targetPort: 8025)
    .WithEndpoint(targetPort: 1025, name: "smtp")
    .WithHttpHealthCheck("/readyz");
var smtp = mail.GetEndpoint("smtp");

// identity
var identitySql = sqlServer.AddDatabase("IdentitySql");
var identity = builder.AddDotnetProject("Identity", "../NEvo.Booking.Identity.Api/NEvo.Booking.Identity.Api.csproj")
    // owned resources
    .WithReference(identitySql)
    .WithEnvironment("Example__Smtp__Host", smtp.Property(EndpointProperty.Host))
    .WithEnvironment("Example__Smtp__Port", smtp.Property(EndpointProperty.Port))
    .WithHttpHealthCheck("/health", endpointName: "https")
    .WaitFor(mail)
    .WaitFor(identitySql);

var identityHttps = identity.GetEndpoint("https");

// The admin console of the identity host: static files, built from web/iam.
builder.AddDockerfile("AdminConsole", "../../..", "examples/IamConsole/Dockerfile", "admin")
    .WithHttpEndpoint(port: 7207, targetPort: 80)
    .WithEnvironment("IAM_URL", "https://localhost:7204")
    .WithEnvironment("IAM_API_PATH", "/api/iam")
    .WithHttpHealthCheck("/")
    .WaitFor(identity);

if (setup == "monolith")
    AddMonolith();
else
    AddServices();

builder.Build().Run();

void AddMonolith()
{
    var database = sqlServer.AddDatabase("BookingSql");

    // The launch profile also names its IAM database, a SQLite file in the project folder, and the first administrator.
    builder.AddDotnetProject(
            "Monolith", "../NEvo.Booking.Monolith/NEvo.Booking.Monolith.csproj", options => options.LaunchProfileName = "embedded-iam")
        .WithReference(database)
        .WithEnvironment("Authentication__Schemes__NevoIdentity__Authority", identityHttps)
        .WithHttpHealthCheck("/health")
        .WaitFor(identity)
        .WaitFor(database);
}

void AddServices()
{
    var roomManagement = AddService("RoomManagement");
    var availability = AddService("Availability");
    var reservations = AddService("Reservations");

    // What each service asks of the others, or tells them. No service waits for another: events wait in the outbox, and
    // a request that needs a service that is down fails.
    CallsAs(roomManagement, "roommanagement");
    roomManagement.WithEnvironment("ServiceCalls__Addresses__availability", availability.GetEndpoint("http"));

    CallsAs(reservations, "reservations");
    reservations
        .WithEnvironment("ServiceCalls__Addresses__availability", availability.GetEndpoint("http"))
        .WithEnvironment("ServiceCalls__Addresses__rooms", roomManagement.GetEndpoint("http"));

    // The booking UI: static files, config.json and reverse proxy to the three services, using the same image as Docker Compose.
    builder.AddDockerfile("Ui", "../../..", "examples/BookingSystem/Dockerfile", "ui")
        .WithHttpEndpoint(port: 7209, targetPort: 80)
        .WithEnvironment("IDENTITY_URL", "https://localhost:7204")
        .WithEnvironment("ROOM_MANAGEMENT_URL", roomManagement.GetEndpoint("http"))
        .WithEnvironment("AVAILABILITY_URL", availability.GetEndpoint("http"))
        .WithEnvironment("RESERVATIONS_URL", reservations.GetEndpoint("http"))
        .WithHttpHealthCheck("/config.json")
        .WaitFor(identity);
}

// A module in a host of its own, with a database of its own.
IResourceBuilder<DotnetProjectResource> AddService(string module)
{
    var database = sqlServer.AddDatabase($"{module}Sql");
    return builder.AddDotnetProject(
            module, $"../NEvo.Booking.{module}.Service/NEvo.Booking.{module}.Service.csproj", options => options.LaunchProfileName = mode)
        .WithReference(database, connectionName: "BookingSql")
        .WithEnvironment("Authentication__Schemes__NevoIdentity__Authority", identityHttps)
        .WithHttpHealthCheck("/health")
        .WaitFor(identity)
        .WaitFor(database);
}

// A service calls others as itself, with a client secret that is generated once and kept in the user secrets of this project.
// The identity host registers the client with the same secret.
void CallsAs(IResourceBuilder<DotnetProjectResource> service, string clientId)
{
    var secret = builder.AddParameter(
        $"{clientId}-client-secret", new GenerateParameterDefault { MinLength = 40, Special = false }, secret: true, persist: true);
    identity.WithEnvironment($"Example__Setup__Clients__{clientId}__Secret", secret);
    service
        .WithEnvironment("ServiceCalls__TokenEndpoint", $"{identityHttps}/connect/token")
        .WithEnvironment("ServiceCalls__ClientSecret", secret);
}
