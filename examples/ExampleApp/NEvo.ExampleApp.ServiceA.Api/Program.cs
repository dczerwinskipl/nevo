using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;
using NEvo.ExampleApp.ServiceA.Api;
using NEvo.ExampleApp.ServiceA.Api.Database;
using NEvo.ExampleApp.ServiceA.Api.Iam;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

const string AppName = "NEvo.ExampleApp.ServiceA.Api";

var builder = WebApplication.CreateBuilder(args);
var embeddedIam = builder.Configuration[InvoicingServiceCollectionExtensions.ModeKey] == InvoicingServiceCollectionExtensions.EmbeddedIamMode;

builder.AddServiceDefaults();

// logging
builder.Services.AddLogging(logging =>
{
    logging.AddConsole();
});

// database
builder.AddSqlServerDbContext<ExampleDbContext>("ServiceASql");
builder.Services.AddMigrationWorker<ExampleDbContext>();

// nEvo (TODO: presets)

builder.Services.AddMessages();
builder.Services.AddMessageProcessingMiddleware<LoggingMessageProcessingMiddleware>(MessageProcessingStage.Observability);
builder.Services.AddEvents();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddServiceBDispatcher(builder.Configuration);

builder.Services.AddInvoicingDomain();
builder.Services.AddInvoicingAuthorization(builder.Configuration, builder.Environment);

// nEvo Inbox, maybe single method + config like UseEntityFramework<TContext>?
// example api: nEvoBuilder.UseInbox(options => options.UseEntityFramework<ExampleDbContext>());

builder.Services.AddTransactionalMessaging();
builder.Services.AddEntityFrameworkMessageTransactions<ExampleDbContext>();
builder.Services.AddInbox(o => o.EnableHandlerLevel = true);
if (embeddedIam)
    builder.Services.AddBusinessInbox();   // IAM commands commit in their own database
builder.Services.AddEntityFrameworkInbox<ExampleDbContext>();
builder.Services.AddEntityFrameworkOutbox<ExampleDbContext>();

// swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(setup =>
{
    setup.SwaggerDoc("v1", new() { Title = AppName, Version = "v1" });
    setup.AddSecurityDefinition(
        "Bearer",
        new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Name = HeaderNames.Authorization
        }
    );
    setup.AddSecurityRequirement(document =>
        new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecuritySchemeReference("Bearer", document),
                []
            }
        }
    );
});

// embedded IAM only: sign in to the identity host from the Swagger UI (authorization code with PKCE)
if (embeddedIam)
    builder.Services.AddIdentitySignIn(builder.Configuration);

var app = builder.Build();

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();

// app routes
app.MapServiceARoutes();
if (embeddedIam)
    app.MapNevoIam();

// swagger
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "v1");
    options.RoutePrefix = string.Empty;
    if (embeddedIam)
    {
        options.OAuthClientId("web");
        options.OAuthUsePkce();
    }
});

if (embeddedIam)
    await app.MigrateIamAsync();   // before the host starts

app.Run();

// Lets WebApplicationFactory<Program> start this host in tests.
public partial class Program;
