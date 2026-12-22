using System.Net;
using System.Text.RegularExpressions;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.MdPreview;

/// <summary>What the page shows for a document: the HTML and what to check before uploading it.</summary>
public sealed record PreviewResult(
    string Html,
    int Length,
    int MaxLength,
    int GraphErrors,
    IReadOnlyList<string> LocalImages,
    IReadOnlyList<string> MissingImages,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Renders a document with the site's renderer and lists what would differ on the site: pictures that are
/// only on this computer, a text over the site's limit, graphs and drawings with errors. Formulas and
/// diagrams are checked in the browser (KaTeX, Mermaid), as on the site.
/// </summary>
public static partial class DocumentPreview
{
    public static PreviewResult Render(IMarkdownRenderer renderer, string markdown, string folder)
    {
        var html = renderer.RenderToHtml(markdown);
        var local = new List<string>();
        var missing = new List<string>();
        var warnings = new List<string>();

        foreach (Match match in ImageSource().Matches(html))
        {
            var src = WebUtility.HtmlDecode(match.Groups["src"].Value);
            if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (src.StartsWith('/'))
            {
                var id = src.StartsWith("/Resources/Image/", StringComparison.Ordinal) ? src["/Resources/Image/".Length..] : null;
                if (id == null || !LocalFiles.IsSiteImageId(id))
                {
                    warnings.Add($"Адресът „{src}“ не води до картинка, качена в SchoolLibrary.");
                }

                continue;
            }

            var path = LocalFiles.Resolve(folder, src);
            if (path == null || LocalFiles.ImageType(path) == null)
            {
                warnings.Add($"Картинката „{src}“ трябва да е в папката на документа (png, jpg, gif, webp или svg).");
            }
            else if (!File.Exists(path))
            {
                missing.Add(src);
            }
            else if (!local.Contains(src))
            {
                local.Add(src);
            }
        }

        if (markdown.Length > MarkdownDocument.MaxLength)
        {
            warnings.Add($"Текстът е {markdown.Length:N0} знака — сайтът приема до {MarkdownDocument.MaxLength:N0}.");
        }

        return new PreviewResult(
            html,
            markdown.Length,
            MarkdownDocument.MaxLength,
            CountOf(html, "class=\"sl-graph-error\""),
            local,
            missing,
            warnings);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    [GeneratedRegex("<img\\b[^>]*?\\ssrc=\"(?<src>[^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex ImageSource();
}
