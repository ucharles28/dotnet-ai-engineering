using RunbookCopilot.Api.Rag;

namespace RunbookCopilot.Tests;

public sealed class CitationVerifierTests
{
    [Fact]
    public void Verify_ReturnsGrounded_WhenAllCitedIndicesAreWithinRange()
    {
        var (insufficient, report) = CitationVerifier.Verify(
            "Run TSQ first [1] and never reverse on HTTP 504 [2].",
            sourceCount: 3);

        Assert.False(insufficient);
        Assert.True(report.IsGrounded);
        Assert.Equal([1, 2], report.ValidCitedIndices);
        Assert.Empty(report.InvalidCitedIndices);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void Verify_FlagsUngrounded_WhenAnswerCitesOutOfRangeSource()
    {
        var (insufficient, report) = CitationVerifier.Verify(
            "Follow procedure [1] and also check [5].",
            sourceCount: 2);

        Assert.False(insufficient);
        Assert.False(report.IsGrounded);
        Assert.Equal([1], report.ValidCitedIndices);
        Assert.Equal([5], report.InvalidCitedIndices);
        Assert.Contains(report.Warnings, w => w.Contains("[5]", StringComparison.Ordinal));
    }

    [Fact]
    public void Verify_FlagsUngrounded_WhenAnswerHasNoCitationsDespiteSources()
    {
        var (insufficient, report) = CitationVerifier.Verify(
            "Just reverse the transfer immediately.",
            sourceCount: 2);

        Assert.False(insufficient);
        Assert.False(report.IsGrounded);
        Assert.Empty(report.ValidCitedIndices);
        Assert.NotEmpty(report.Warnings);
    }

    [Fact]
    public void Verify_DetectsInsufficientEvidenceMarker()
    {
        var (insufficient, report) = CitationVerifier.Verify(
            "INSUFFICIENT_RUNBOOK_EVIDENCE: The runbooks do not cover Kubernetes autoscaling.",
            sourceCount: 2);

        Assert.True(insufficient);
        Assert.True(report.IsGrounded);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void Verify_ParsesCommaSeparatedCitations_WhenAllWithinRange()
    {
        var (insufficient, report) = CitationVerifier.Verify(
            "Check both runbooks [1, 2] and [3].",
            sourceCount: 3);

        Assert.False(insufficient);
        Assert.True(report.IsGrounded);
        Assert.Equal([1, 2, 3], report.ValidCitedIndices);
        Assert.Empty(report.InvalidCitedIndices);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void Verify_FlagsOutOfRangeIndexInsideCommaSeparatedCitation()
    {
        var (insufficient, report) = CitationVerifier.Verify(
            "Steps [1, 5] describe the procedure.",
            sourceCount: 2);

        Assert.False(insufficient);
        Assert.False(report.IsGrounded);
        Assert.Equal([1], report.ValidCitedIndices);
        Assert.Equal([5], report.InvalidCitedIndices);
        Assert.Contains(report.Warnings, w => w.Contains("[5]", StringComparison.Ordinal));
    }
}
