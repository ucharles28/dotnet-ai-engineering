using System.Text.Json.Serialization;
using RunbookCopilot.Api.AI;
using RunbookCopilot.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddOpenApi();
builder.Services.AddRunbookCopilotServices(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapDocumentEndpoints();
app.MapSearchEndpoints();

app.Run();
