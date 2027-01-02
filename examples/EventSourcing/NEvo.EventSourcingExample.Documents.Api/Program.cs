using NEvo.EventSourcingExample.Documents.Api;
using NEvo.EventSourcingExample.Documents.Api.Domain;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();

builder.Services.AddLogging(logging =>
{
    logging.AddConsole();
});

builder.Services.AddMessages();
builder.Services.AddMessageProcessingMiddleware<LoggingMessageProcessingMiddleware>(MessageProcessingStage.Observability);
builder.Services.AddEvents();
builder.Services.AddCommands();
builder.Services.AddQueries();

builder.Services.AddEventSourcing(options => options.UseAggregateMethodFallback = true, typeof(Document));
builder.Services.AddDocuments();
builder.Services.AddDocumentsAuthorization(builder.Configuration, builder.Environment);

var app = builder.Build();

// No health check is registered, so 200 from either address only means that the process answers.
app.MapHealthChecks("/health");
app.MapHealthChecks("/alive");

app.UseAuthentication();
app.UseAuthorization();

app.MapDocuments();

app.Run();
