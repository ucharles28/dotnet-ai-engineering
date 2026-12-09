namespace IncidentAnalyzer.Api.Domain;

/// <summary>
/// Audit record of a read-only diagnostic tool invocation executed during an incident investigation.
/// </summary>
public sealed record ToolCallAuditEntry(
    string ToolName,
    IReadOnlyDictionary<string, string> Arguments,
    string Outcome,
    long ElapsedMs);

/// <summary>
/// HTTP response payload for a tool-backed incident investigation.
/// </summary>
public sealed record InvestigateIncidentResponse(
    IncidentRecord Incident,
    string InvestigationSummary,
    IReadOnlyList<ToolCallAuditEntry> ToolCalls,
    IReadOnlyList<string> ValidationWarnings,
    AnalysisMetadata Metadata);
