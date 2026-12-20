using LedgerDiagnostics.McpServer.Configuration;
using LedgerDiagnostics.McpServer.Data;
using LedgerDiagnostics.McpServer.Tools;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<LedgerDiagnosticsOptions>(
    builder.Configuration.GetSection(LedgerDiagnosticsOptions.SectionName));

builder.Services.AddSingleton<ILedgerDiagnosticsRepository>(sp =>
{
    var options = sp.GetRequiredService<IOptions<LedgerDiagnosticsOptions>>();
    return options.Value.StorageBackend.Equals("Postgres", StringComparison.OrdinalIgnoreCase)
        ? new PostgresLedgerRepository(options)
        : new InMemoryLedgerRepository();
});

builder.Services.AddSingleton<IRetryConfirmationGate, McpRetryConfirmationGate>();
builder.Services.AddOpenApi();
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new()
        {
            Name = "core-banking-ledger-diagnostics",
            Version = "1.0.0"
        };
    })
    .WithHttpTransport()
    .WithToolsFromAssembly()
    .WithResourcesFromAssembly()
    .WithPromptsFromAssembly();

var app = builder.Build();

var repository = app.Services.GetRequiredService<ILedgerDiagnosticsRepository>();
await repository.EnsureInitializedAsync();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", async (ILedgerDiagnosticsRepository repo, CancellationToken cancellationToken) =>
{
    var stats = await repo.GetStatsAsync(cancellationToken);
    return TypedResults.Ok(new
    {
        status = "healthy",
        serverName = "core-banking-ledger-diagnostics",
        mcpEndpoint = "/mcp",
        storageBackend = repo.BackendName,
        stats,
        timestampUtc = DateTimeOffset.UtcNow
    });
})
.WithName("LedgerMcpHealthCheck");

app.MapMcp("/mcp");

app.Run();
