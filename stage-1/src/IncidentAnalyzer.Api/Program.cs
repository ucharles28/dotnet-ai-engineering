using IncidentAnalyzer.Api.AI;
using IncidentAnalyzer.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddIncidentAiServices(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapIncidentEndpoints();

app.Run();
