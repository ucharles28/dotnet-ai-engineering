using IncidentAnalyzer.Api.Domain;

namespace IncidentAnalyzer.Tests;

public sealed class IncidentValidatorTests
{
    [Fact]
    public void Validate_NormalizesAndDeduplicatesTransactionIds()
    {
        var input = new IncidentRecord(
            ErrorCategory: ErrorCategory.IdempotencyConflict,
            Severity: Severity.Low,
            AffectedChannel: AffectedChannel.MobileBanking,
            RootCauseSummary: "Duplicate idempotency key detected with conflicting hash.",
            CustomerAndLedgerImpact: "  Duplicate debit blocked.  ",
            SuggestedAction: "Inspect original transaction status and advise mobile team.",
            RequiresHumanReview: false,
            Confidence: 0.95,
            ReferencedTransactionIds: [" TXN-90127 ", "", "txn-90127", "idem-77a9c1  "]);

        var result = IncidentValidator.Validate(input);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        Assert.Equal("Duplicate debit blocked.", result.NormalizedIncident.CustomerAndLedgerImpact);
        Assert.Equal(["TXN-90127", "idem-77a9c1"], result.NormalizedIncident.ReferencedTransactionIds);
    }

    [Theory]
    [InlineData(Severity.High)]
    [InlineData(Severity.Critical)]
    public void Validate_EnforcesHumanReview_ForHighOrCriticalSeverity(Severity severity)
    {
        var input = new IncidentRecord(
            ErrorCategory: ErrorCategory.UpstreamTimeout,
            Severity: severity,
            AffectedChannel: AffectedChannel.NipOutward,
            RootCauseSummary: "NIBSS outward gateway timed out after 30 seconds.",
            CustomerAndLedgerImpact: "Account debited with unknown settlement status.",
            SuggestedAction: "Execute idempotent TSQ verification prior to any action.",
            RequiresHumanReview: false,
            Confidence: 0.92,
            ReferencedTransactionIds: ["TXN-88412"]);

        var result = IncidentValidator.Validate(input);

        Assert.True(result.IsValid);
        Assert.True(result.NormalizedIncident.RequiresHumanReview);
        Assert.Contains(result.Warnings, w => w.Contains("High/Critical", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_FlagsHumanReview_WhenConfidenceLowOrCategoryUnknown()
    {
        var input = new IncidentRecord(
            ErrorCategory: ErrorCategory.Unknown,
            Severity: Severity.Low,
            AffectedChannel: AffectedChannel.Unknown,
            RootCauseSummary: "Ambiguous gateway failure log without error code.",
            CustomerAndLedgerImpact: "   ",
            SuggestedAction: "Escalate to payments ops for raw switch log review.",
            RequiresHumanReview: false,
            Confidence: 0.45,
            ReferencedTransactionIds: []);

        var result = IncidentValidator.Validate(input);

        Assert.True(result.IsValid);
        Assert.True(result.NormalizedIncident.RequiresHumanReview);
        Assert.Equal("Not explicitly stated in log.", result.NormalizedIncident.CustomerAndLedgerImpact);
        Assert.Equal(3, result.Warnings.Count);
    }

    [Theory]
    [InlineData("short", "Valid suggested operational action.", 0.9, "RootCauseSummary")]
    [InlineData("Valid root cause summary text.", "tiny", 0.9, "SuggestedAction")]
    [InlineData("Valid root cause summary text.", "Valid suggested operational action.", 1.5, "Confidence")]
    [InlineData("Valid root cause summary text.", "Valid suggested operational action.", -0.1, "Confidence")]
    public void Validate_ReturnsErrors_ForInvalidFields(
        string rootCause,
        string suggestedAction,
        double confidence,
        string expectedErrorField)
    {
        var input = new IncidentRecord(
            ErrorCategory: ErrorCategory.SwitchDecline,
            Severity: Severity.Medium,
            AffectedChannel: AffectedChannel.CardSwitch,
            RootCauseSummary: rootCause,
            CustomerAndLedgerImpact: "Authorization declined upstream.",
            SuggestedAction: suggestedAction,
            RequiresHumanReview: false,
            Confidence: confidence,
            ReferencedTransactionIds: []);

        var result = IncidentValidator.Validate(input);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains(expectedErrorField, StringComparison.Ordinal));
    }
}
