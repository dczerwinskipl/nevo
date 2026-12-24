using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NEvo.ExampleApp.Identity.Api;
using NEvo.Iam;
using NEvo.Iam.AdminUi;
using NEvo.Iam.Identity;
using NEvo.IamConsole.Host;
using OpenIddict.Validation.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

PublicAddress.Trust(configuration);
builder.UseCertificates();
builder.WebHost.ConfigureKestrel(kestrel => kestrel.ConfigureEndpointDefaults(endpoint => endpoint.RedirectPlainHttp(PublicAddress.Hosts(configuration))));

builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddTransactionalMessaging();
builder.Services.AddEntityFrameworkMessageTransactions();
builder.Services.AddNevoIam(configuration, iam => iam
    .UseDbContext(db => db.UseSqlite(configuration.GetConnectionString("Identity")))
    .AddExampleRoles());
builder.Services.AddNevoAuthorization(authorization => authorization
    .UseNevoIam()
    .AddPermissionsFrom(typeof(IamUser).Assembly)
    .AddPermissionsFrom(typeof(ExampleApplication).Assembly)
    .AddMessageAuthorization()
    .AddHttpIdentity());
builder.Services.AddNevoIamIdentity(configuration, iam => iam.ConfigureIdentity(identity =>
{
    configuration.GetSection("PasswordPolicy").Bind(identity.Password);
    configuration.GetSection("Lockout").Bind(identity.Lockout);
}));
builder.Services.AddOpenIddict().AddValidation(validation =>
{
    validation.UseLocalServer();
    validation.UseAspNetCore();
});
builder.Services.AddAuthorization(options => options.DefaultPolicy =
    new AuthorizationPolicyBuilder(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme).RequireAuthenticatedUser().Build());
builder.Services.AddPasswordMail(configuration, builder.Environment);
builder.Services.AddOptions<IdentitySetupOptions>().BindConfiguration(IdentitySetupOptions.SectionName);
builder.Services.AddHostedService<IdentitySetup>();
if (builder.Environment.IsDevelopment())
    builder.Services.AddHostedService<ExampleSetup>();

// Only a panel on another origin needs CORS.
var origins = configuration.GetSection("Example:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy.WithOrigins(origins).AllowAnyHeader().WithMethods("GET", "POST")));

var app = builder.Build();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapNevoIam();
app.MapNevoIamIdentity();
app.MapOwnProfile();
app.MapNevoIamLogin(); // their look: Iam:Identity:Login
app.MapNevoIamAdminUi("/admin"); // the console served by IAM itself, next to the one that runs on its own

// Where a sign-in without an application leads.
app.MapGet("/", (HttpContext context) => Results.Redirect(PublicAddress.ConsoleAt(context.Request.Host.Host)));

// The example has no migrations, a schema for an empty SQLite file.
await using (var scope = app.Services.CreateAsyncScope())
await using (var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync())
    await db.Database.EnsureCreatedAsync();

await app.RunAsync();
