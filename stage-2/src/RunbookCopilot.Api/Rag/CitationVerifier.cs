using System.Text.RegularExpressions;
using RunbookCopilot.Api.Domain;

namespace RunbookCopilot.Api.Rag;

/// <summary>
/// Deterministic anti-hallucination verifier checking inline <c>[n]</c> citations
/// against the retrieved runbook source list.
/// </summary>
public static partial class CitationVerifier
{
    public const string InsufficientEvidenceMarker = "INSUFFICIENT_RUNBOOK_EVIDENCE";

    public static (bool InsufficientEvidence, CitationVerificationReport Report) Verify(
        string answer,
        int sourceCount)
    {
        var text = answer ?? string.Empty;
        var insufficient = sourceCount == 0 ||
                           text.Contains(InsufficientEvidenceMarker, StringComparison.OrdinalIgnoreCase);

        var valid = new SortedSet<int>();
        var invalid = new SortedSet<int>();

        foreach (Match match in CitationIndexRegex().Matches(text))
        {
            var rawIndices = match.Groups[1].Value.Split(
                ',',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

            foreach (var rawIndex in rawIndices)
            {
                if (!int.TryParse(rawIndex, out var index))
                {
                    continue;
                }

                if (index >= 1 && index <= sourceCount)
                {
                    valid.Add(index);
                }
                else
                {
                    invalid.Add(index);
                }
            }
        }

        var warnings = new List<string>();
        var isGrounded = true;

        if (invalid.Count > 0)
        {
            isGrounded = false;
            warnings.Add($"Answer cited out-of-range source index(es): {string.Join(", ", invalid.Select(i => $"[{i}]"))}.");
        }

        if (!insufficient && sourceCount > 0 && valid.Count == 0)
        {
            isGrounded = false;
            warnings.Add("Answer did not include inline [n] citations to any retrieved runbook excerpt.");
        }

        var report = new CitationVerificationReport(
            IsGrounded: isGrounded,
            ValidCitedIndices: [.. valid],
            InvalidCitedIndices: [.. invalid],
            Warnings: warnings);

        return (insufficient, report);
    }

    [GeneratedRegex(@"\[(\d+(?:\s*,\s*\d+)*)\]", RegexOptions.Compiled)]
    private static partial Regex CitationIndexRegex();
}
