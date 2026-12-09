using System.Text;
using UglyToad.PdfPig;

namespace RunbookCopilot.Api.Ingestion;

/// <summary>
/// Extracts page-by-page text from PDF runbooks and formats them as section-headed Markdown.
/// </summary>
public sealed class PdfTextExtractor
{
    public string ExtractAsMarkdown(Stream pdfStream, string documentTitle)
    {
        ArgumentNullException.ThrowIfNull(pdfStream);

        using var document = PdfDocument.Open(pdfStream);
        var builder = new StringBuilder();
        builder.Append("# ").AppendLine(documentTitle);
        builder.AppendLine();

        foreach (var page in document.GetPages())
        {
            var text = page.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            builder.Append("## Page ").Append(page.Number).AppendLine();
            builder.AppendLine(text);
            builder.AppendLine();
        }

        return builder.ToString().Trim();
    }
}
