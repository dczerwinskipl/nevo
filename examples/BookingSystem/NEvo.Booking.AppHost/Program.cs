var builder = DistributedApplication.CreateBuilder(args);
var sqlServerPassword = builder.AddResource(new ParameterResource("sqlServerPassword", _ => "b~Q3XEHg}BvdNt1c", false));
var sqlServer = builder.AddSqlServer("sql", sqlServerPassword, 65104)
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent)
    .PublishAsContainer();

// The authorization mode of ServiceA: one launch profile of this host per mode, each the name of the ServiceA launch profile it starts.
var mode = builder.Configuration["Authorization:Mode"] ?? "local-roles";

// ServiceA calls ServiceB with this client secret; generated once and kept in the user secrets of this project.
var serviceAClientSecret = builder.AddParameter(
    "servicea-client-secret", new GenerateParameterDefault { MinLength = 40, Special = false }, secret: true, persist: true);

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
    .WithEnvironment("Example__Setup__Clients__servicea__Secret", serviceAClientSecret)
    .WithEnvironment("Example__Smtp__Host", smtp.Property(EndpointProperty.Host))
    .WithEnvironment("Example__Smtp__Port", smtp.Property(EndpointProperty.Port))
    .WaitFor(mail)
    .WaitFor(identitySql);

var identityHttps = identity.GetEndpoint("https");

// The admin console of the identity host: static files, built from web/iam.
builder.AddDockerfile("AdminConsole", "../../..", "examples/IamConsole/Dockerfile", "admin")
    .WithHttpEndpoint(port: 7207, targetPort: 80)
    .WithEnvironment("IAM_URL", "https://localhost:7204")
    .WaitFor(identity);

// Service B
var serviceBSql = sqlServer.AddDatabase("ServiceBSql");
var serviceB = builder.AddDotnetProject("ServiceB", "../../ExampleApp/NEvo.ExampleApp.ServiceB.Api/NEvo.ExampleApp.ServiceB.Api.csproj")
    // owned resources
    .WithReference(serviceBSql)
    // trusted issuer
    .WithEnvironment("Authentication__Schemes__Bearer__Authority", identityHttps)
    .WaitFor(identity)
    .WaitFor(serviceBSql);

// Service A
var serviceASql = sqlServer.AddDatabase("ServiceASql");
var serviceA = builder.AddDotnetProject(
    "ServiceA", "../../ExampleApp/NEvo.ExampleApp.ServiceA.Api/NEvo.ExampleApp.ServiceA.Api.csproj", options => options.LaunchProfileName = mode)
    // owned resources (embedded-iam also keeps its IAM database, a SQLite file, in the project folder)
    .WithReference(serviceASql)
    // client credentials for ServiceB
    .WithEnvironment("ServiceB__TokenEndpoint", $"{identityHttps}/connect/token")
    .WithEnvironment("ServiceB__ClientSecret", serviceAClientSecret)
    // deps
    .WithReference(serviceB)
    .WaitFor(serviceB)
    .WaitFor(serviceASql);

if (mode == "embedded-iam")
    serviceA.WithEnvironment("Authentication__Schemes__NevoIdentity__Authority", identityHttps);

builder.Build().Run();
