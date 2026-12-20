namespace LedgerDiagnostics.McpServer.Configuration;

public sealed class LedgerDiagnosticsOptions
{
    public const string SectionName = "LedgerDiagnostics";

    public string StorageBackend { get; set; } = "InMemory";

    public string PostgresConnectionString { get; set; } =
        "Host=localhost;Port=5432;Database=runbook_copilot;Username=postgres;Password=postgres";

    public string SchemaName { get; set; } = "ledger_ops";

    public bool AutoMigrateAndSeed { get; set; } = true;
}
