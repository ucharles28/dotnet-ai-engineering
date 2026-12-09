using RunbookCopilot.Api.Domain;

namespace RunbookCopilot.Api.Ingestion;

/// <summary>
/// Extracts optional YAML frontmatter (<c>--- ... ---</c>) metadata from Markdown runbooks.
/// </summary>
public static class FrontmatterParser
{
    public static (RunbookMetadata Metadata, string Body) Parse(
        string rawMarkdown,
        string sourceFile,
        RunbookMetadata? overrides = null)
    {
        var normalized = rawMarkdown.Replace("\r\n", "\n").TrimStart('\uFEFF');
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var body = normalized;

        if (normalized.StartsWith("---\n", StringComparison.Ordinal))
        {
            var endIdx = normalized.IndexOf("\n---", 4, StringComparison.Ordinal);
            if (endIdx > 0)
            {
                var frontmatterBlock = normalized.Substring(4, endIdx - 4);
                foreach (var line in frontmatterBlock.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var colon = line.IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    var key = line[..colon].Trim();
                    var value = line[(colon + 1)..].Trim().Trim('"', '\'');
                    if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
                    {
                        fields[key] = value;
                    }
                }

                var bodyStart = endIdx + 4;
                if (bodyStart < normalized.Length && normalized[bodyStart] == '\n')
                {
                    bodyStart++;
                }

                body = normalized[bodyStart..].Trim();
            }
        }

        var defaultTitle = Path.GetFileNameWithoutExtension(sourceFile).Replace('-', ' ').Replace('_', ' ');
        var metadata = new RunbookMetadata(
            Title: FirstNonEmpty(overrides?.Title, fields.GetValueOrDefault("title"), defaultTitle),
            InstitutionType: FirstNonEmpty(overrides?.InstitutionType, fields.GetValueOrDefault("institutionType"), "General"),
            Channel: FirstNonEmpty(overrides?.Channel, fields.GetValueOrDefault("channel"), "All"),
            ErrorCode: FirstNonEmpty(overrides?.ErrorCode, fields.GetValueOrDefault("errorCode"), "NONE"),
            DocumentType: FirstNonEmpty(overrides?.DocumentType, fields.GetValueOrDefault("documentType"), "Runbook"));

        return (metadata, body);
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;
}
