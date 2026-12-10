using Microsoft.IdentityModel.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi.Models;
using NEvo.Authorization.Permissions;
using NEvo.Authorization.Users;
using NEvo.ExampleApp.ServiceA.Api;
using NEvo.ExampleApp.ServiceA.Api.Database;
using NEvo.ExampleApp.ServiceA.Api.ExampleDomain;
using NEvo.ExampleApp.ServiceB.Api.ExampleDomain;
using NEvo.Messaging.Authorization;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Web.Authorization.Users;

const string AppName = "NEvo.ExampleApp.ServiceA.Api";

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// logging
builder.Services.AddLogging(logging =>
{
    logging.AddConsole();
});

// database
builder.AddSqlServerDbContext<ExampleDbContext>("ServiceASql", settings => settings.DisableRetry = true);
builder.Services.AddMigrationWorker<ExampleDbContext>();

// nEvo (TODO: presets)

builder.Services.AddMessages();
builder.Services.AddMessageProcessingMiddleware<LoggingMessageProcessingMiddleware>(MessageProcessingStage.Observability);
builder.Services.AddEvents();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddRestMessageDispatcher((opts) =>
{
    opts.Name = "ServiceB/RestMessageDispatcher";
    opts.BaseAddress = new Uri("http://ServiceB/api/messages/");
}, [typeof(ServiceBCommand)]);

builder.Services.AddServiceADomain();

// nEvo Inbox, maybe single method + config like UseEntityFramework<TContext>?
// example api: nEvoBuilder.UseInbox(options => options.UseEntityFramework<ExampleDbContext>());
builder.Services.AddMessageProcessingMiddleware<UserContextMiddleware<Guid, User<Guid>, RoleDataScope>>(MessageProcessingStage.Authorization);
builder.Services.AddMessageProcessingHandlerMiddleware<ValidatePermissionMiddleware<Guid, User<Guid>>>(MessageProcessingHandlerStage.Authorization);

// TODO(migrate-example-app): wire AddTransactionalMessaging() + AddEntityFrameworkMessageTransactions<ExampleDbContext>(); runs non-transactionally until then.
builder.Services.AddInbox(o => o.EnableHandlerLevel = true);
builder.Services.AddEntityFrameworkInbox<ExampleDbContext>();
builder.Services.AddEntityFrameworkOutbox<ExampleDbContext>();

// auth
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultScheme = "Bearer";
        options.DefaultChallengeScheme = "Bearer";
    })
    .AddJwtBearer("Bearer", options =>
    {
        options.Authority = builder.Configuration.GetValue<string>("IdentityUrl");
        options.RequireHttpsMetadata = true;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor(); // TODO: part of claims auth?
builder.Services.AddClaimsAuthorization<Guid, User<Guid>, DefaultClaimUserProvider<Guid>, RoleDataScope>();
builder.Services.AddSingleton<IPermissionMapper<RoleDataScope>, SayHelloPermissionMapper>();

// swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(setup =>
{
    setup.SwaggerDoc("v1", new() { Title = AppName, Version = "v1" });
    setup.AddSecurityDefinition(
        "oauth",
        new OpenApiSecurityScheme
        {
            Flows = new OpenApiOAuthFlows
            {
                Password = new OpenApiOAuthFlow
                {
                    Scopes = new Dictionary<string, string>
                    {
                        ["api"] = ""
                    },
                    TokenUrl = new Uri($"{builder.Configuration.GetValue<string>("IdentityUrl")}/connect/token"),
                },
            },
            In = ParameterLocation.Header,
            Name = HeaderNames.Authorization,
            Type = SecuritySchemeType.OAuth2
        }
    );
    setup.AddSecurityRequirement(
        new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "oauth" },
                },
                new[] { "api" }
            }
        }
    );
});

var app = builder.Build();

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();

// app routes
app.MapServiceARoutes();

// swagger
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "v1");
    options.RoutePrefix = string.Empty;
});

app.Run();
