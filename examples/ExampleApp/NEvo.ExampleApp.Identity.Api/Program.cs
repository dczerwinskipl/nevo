using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit.Internal;
using NEvo.ExampleApp.Identity.Api;
using NEvo.Iam;
using NEvo.Iam.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// nEvo: messaging with transactions, which the IAM operations run on
builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddQueries();
builder.Services.AddTransactionalMessaging();
builder.Services.AddEntityFrameworkMessageTransactions();

// IAM and the identity provider share one database (IamDbContext)
builder.Services.AddNevoIam(builder.Configuration, iam => iam.UseDbContext(
    options => IdentityDatabase.Configure(options, builder.Configuration.GetConnectionString("IdentitySql"))));
builder.Services.AddNevoAuthorization(authorization => authorization.UseNevoIam().AddMessageAuthorization());

// Development uses development certificates; elsewhere configure Iam:Identity:SigningCertificate and EncryptionCertificate.
builder.Services.AddNevoIamIdentity(builder.Configuration);

// Password reset messages: this example only logs them, and only in Development.
if (builder.Environment.IsDevelopment())
    builder.Services.AddSingleton<IEmailSender<IamUser>, DevelopmentPasswordResetSender>();

builder.Services.AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name);

var app = builder.Build();

app.MapDefaultEndpoints();
app.UseHttpsRedirection();
app.UseAuthentication();

app.MapNevoIamIdentity();
app.MapIdentityLoginUi();

// The schema must be complete before the IAM hosted services start. A production deployment migrates in a deployment step.
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<IamDbContext>().Database.MigrateAsync();
}

await app.RunAsync();

public partial class Program;
