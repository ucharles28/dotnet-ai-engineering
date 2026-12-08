namespace IncidentAnalyzer.Api.Domain;

/// <summary>
/// Request payload containing raw payment/transfer failure log text and optional operational context.
/// </summary>
public sealed record AnalyzeLogRequest(
    string RawLog,
    string? SourceChannel = null,
    string? CorrelationId = null);

/// <summary>
/// Incremental token chunk emitted over Server-Sent Events during streaming analysis.
/// </summary>
public sealed record StreamTokenEvent(string Delta, int Sequence);

/// <summary>
/// Final SSE summary event emitted once streaming finishes, including latency and token usage.
/// </summary>
public sealed record StreamCompletedEvent(
    string Provider,
    string ModelId,
    long ElapsedMs,
    long? InputTokens,
    long? OutputTokens);
