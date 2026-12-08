namespace IncidentAnalyzer.Api.Domain;

/// <summary>
/// Outcome of running deterministic fintech guardrails over an LLM-extracted <see cref="IncidentRecord"/>.
/// </summary>
public sealed record IncidentValidationResult(
    bool IsValid,
    IncidentRecord NormalizedIncident,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Applies deterministic validation and safety normalization rules on top of structured LLM outputs.
/// </summary>
public static class IncidentValidator
{
    private const int MinSummaryLength = 10;
    private const double LowConfidenceThreshold = 0.65;

    public static IncidentValidationResult Validate(IncidentRecord incident)
    {
        ArgumentNullException.ThrowIfNull(incident);

        var errors = new List<string>();
        var warnings = new List<string>();

        var rootCause = incident.RootCauseSummary?.Trim() ?? string.Empty;
        if (rootCause.Length < MinSummaryLength)
        {
            errors.Add($"RootCauseSummary must be at least {MinSummaryLength} characters.");
        }

        var suggestedAction = incident.SuggestedAction?.Trim() ?? string.Empty;
        if (suggestedAction.Length < MinSummaryLength)
        {
            errors.Add($"SuggestedAction must be at least {MinSummaryLength} characters.");
        }

        if (double.IsNaN(incident.Confidence) || incident.Confidence < 0.0 || incident.Confidence > 1.0)
        {
            errors.Add("Confidence must be between 0.0 and 1.0.");
        }

        var impact = incident.CustomerAndLedgerImpact?.Trim();
        if (string.IsNullOrWhiteSpace(impact))
        {
            impact = "Not explicitly stated in log.";
            warnings.Add("CustomerAndLedgerImpact was blank; normalized to default notice.");
        }

        var normalizedIds = (incident.ReferencedTransactionIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var requiresHumanReview = incident.RequiresHumanReview;

        if (incident.Severity is Severity.High or Severity.Critical && !requiresHumanReview)
        {
            requiresHumanReview = true;
            warnings.Add("Enforced RequiresHumanReview=true for High/Critical severity incident.");
        }

        if (!double.IsNaN(incident.Confidence) && incident.Confidence < LowConfidenceThreshold && !requiresHumanReview)
        {
            requiresHumanReview = true;
            warnings.Add("Low extraction confidence (< 0.65); flagged for human review.");
        }
        else if (!double.IsNaN(incident.Confidence) && incident.Confidence < LowConfidenceThreshold)
        {
            warnings.Add("Low extraction confidence (< 0.65); flagged for human review.");
        }

        if (incident.ErrorCategory == ErrorCategory.Unknown)
        {
            requiresHumanReview = true;
            warnings.Add("ErrorCategory is Unknown; flagged for human review.");
        }

        var normalized = incident with
        {
            RootCauseSummary = rootCause,
            CustomerAndLedgerImpact = impact,
            SuggestedAction = suggestedAction,
            RequiresHumanReview = requiresHumanReview,
            ReferencedTransactionIds = normalizedIds
        };

        return new IncidentValidationResult(
            IsValid: errors.Count == 0,
            NormalizedIncident: normalized,
            Errors: errors,
            Warnings: warnings);
    }
}
