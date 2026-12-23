using Microsoft.EntityFrameworkCore;
using NEvo.ExampleApp.Identity.Api;
using NEvo.Iam;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddExampleIdentity(options => IdentityDatabase.Configure(options, builder.Configuration.GetConnectionString("IdentitySql")));

var app = builder.Build();

app.MapDefaultEndpoints();
app.UseExampleIdentity();

// The schema must be complete before the IAM hosted services start. A production deployment migrates in a deployment step.
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<IamDbContext>().Database.MigrateAsync();
}

await app.RunAsync();

public partial class Program;
