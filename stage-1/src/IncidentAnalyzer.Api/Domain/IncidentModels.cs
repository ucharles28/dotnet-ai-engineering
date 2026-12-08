using System.ComponentModel;
using System.Text.Json.Serialization;

namespace IncidentAnalyzer.Api.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ErrorCategory
{
    UpstreamTimeout,
    IdempotencyConflict,
    SwitchDecline,
    InsufficientFunds,
    LedgerImbalance,
    AuthenticationFailure,
    ValidationError,
    Unknown
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Severity
{
    Low,
    Medium,
    High,
    Critical
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AffectedChannel
{
    NipOutward,
    NipInward,
    MobileBanking,
    PosAcquiring,
    Atm,
    CardSwitch,
    WebPortal,
    CoreLedger,
    Unknown
}

[Description("Strongly typed fintech payment or transfer incident extracted from operational failure logs.")]
public sealed record IncidentRecord(
    [property: Description("Primary failure classification grounded in the log evidence.")]
    ErrorCategory ErrorCategory,

    [property: Description("Operational urgency: Low, Medium, High, or Critical.")]
    Severity Severity,

    [property: Description("Payment rail or channel affected by the failure.")]
    AffectedChannel AffectedChannel,

    [property: Description("Concise technical summary of the root cause observed in the log.")]
    string RootCauseSummary,

    [property: Description("Customer-facing effect and ledger/reconciliation risk.")]
    string CustomerAndLedgerImpact,

    [property: Description("Safe, idempotent operational action to investigate or remediate.")]
    string SuggestedAction,

    [property: Description("True when settlement state is ambiguous, severity is High/Critical, or human sign-off is required before state mutation.")]
    bool RequiresHumanReview,

    [property: Description("Model confidence score between 0.0 and 1.0 based on clarity of log evidence.")]
    double Confidence,

    [property: Description("Transaction, hold, or reference IDs explicitly present in the log text.")]
    IReadOnlyList<string> ReferencedTransactionIds);

/// <summary>
/// Telemetry metadata returned alongside structured incident extraction results.
/// </summary>
public sealed record AnalysisMetadata(
    string Provider,
    string ModelId,
    long ElapsedMs,
    long? InputTokens,
    long? OutputTokens,
    string? FinishReason);

/// <summary>
/// HTTP response payload for a validated structured incident analysis.
/// </summary>
public sealed record AnalyzeIncidentResponse(
    IncidentRecord Incident,
    IReadOnlyList<string> ValidationWarnings,
    AnalysisMetadata Metadata);
