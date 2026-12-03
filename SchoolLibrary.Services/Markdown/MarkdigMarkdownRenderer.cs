using Ganss.Xss;
using Markdig;
using Markdig.Extensions.GenericAttributes;
using SchoolLibrary.Services.Markdown.Graphs;

namespace SchoolLibrary.Services.Markdown;

/// <summary>
/// Renders Markdown with Markdig and then sanitizes the result. Raw HTML in the source is disabled
/// (rendered as text), and the sanitizer is a second line of defence that also drops unsafe link
/// schemes such as "javascript:".
/// </summary>
public class MarkdigMarkdownRenderer : IMarkdownRenderer
{
    private readonly MarkdownPipeline _pipeline;
    private readonly HtmlSanitizer _sanitizer;

    public MarkdigMarkdownRenderer()
    {
        var builder = new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .Use<DisplayMathExtension>()  // $$…$$ inside a paragraph stays a display formula
            .UseYamlFrontMatter()  // a "---" metadata header (e.g. source) is parsed, not shown as text
            .DisableHtml();

        // Generic attributes ("text {style=… target=…}") would let a document set any attribute on its
        // elements; the text in braces stays as text instead
        builder.Extensions.RemoveAll(extension => extension is GenericAttributesExtension);
        _pipeline = builder.Build();

        // The defaults allow common formatting tags and only the http(s) and mailto schemes
        _sanitizer = new HtmlSanitizer();

        // Styles only align table columns (Markdig writes text-align for ":--:"); anything else
        // (position, size, z-index, background pictures from other sites) is dropped, so a document cannot
        // cover the page with its own content or make the reader's browser call another server
        _sanitizer.AllowedCssProperties.Clear();
        _sanitizer.AllowedCssProperties.Add("text-align");

        // Allow embedded images (data:image/...), so a self-contained Markdown file shows its pictures.
        // "data" is added to the allowed schemes, then narrowed below to image payloads only: a
        // data:text/html URL (a phishing/XSS vector in a link) is still dropped.
        _sanitizer.AllowedSchemes.Add("data");
        _sanitizer.FilterUrl += (_, e) =>
        {
            if (e.OriginalUrl is { } url
                && url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                e.SanitizedUrl = null;
            }
        };

        // Markdig marks formulas with class="math" (drawn with KaTeX), ```mermaid blocks with
        // class="mermaid" (drawn with Mermaid), ```graph blocks with class="language-graph" and ```geometry
        // blocks with class="language-geometry" (both drawn here, after sanitizing). "class" is allowed only with these values, so a document cannot
        // borrow the site's own CSS classes.
        _sanitizer.AllowedAttributes.Add("class");
        _sanitizer.AllowedClasses.Add(MarkdownFeatures.MathClass);
        _sanitizer.AllowedClasses.Add(MarkdownFeatures.DiagramClass);
        _sanitizer.AllowedClasses.Add(MarkdownGraphs.BlockClass);
        _sanitizer.AllowedClasses.Add(MarkdownGraphs.GeometryBlockClass);

        // Code blocks in a known language (```csharp, ```python, …) keep their class until they are
        // colored on the server, after sanitizing
        foreach (var codeClass in MarkdownCode.BlockClasses)
        {
            _sanitizer.AllowedClasses.Add(codeClass);
        }
    }

    public string RenderToHtml(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        var html = Markdig.Markdown.ToHtml(markdown, _pipeline);
        // The graphs and drawings are drawn and the code is colored after the sanitizer: that markup is
        // written by our own code
        return MarkdownCode.Highlight(MarkdownGraphs.ReplaceBlocks(_sanitizer.Sanitize(html)));
    }
}
