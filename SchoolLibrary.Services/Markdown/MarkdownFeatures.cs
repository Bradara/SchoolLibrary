namespace SchoolLibrary.Services.Markdown;

/// <summary>
/// Tells which browser-side features a rendered (and sanitized) Markdown document needs, so a page
/// loads the extra scripts only when the document uses them.
/// </summary>
public static class MarkdownFeatures
{
    /// <summary>The class Markdig puts on a formula (inline span or display div).</summary>
    public const string MathClass = "math";

    /// <summary>The class Markdig puts on a ```mermaid block (a pre element).</summary>
    public const string DiagramClass = "mermaid";

    /// <summary>
    /// True when the HTML contains a formula that Markdig marked for rendering. The check looks for the
    /// element, not the bare text: inside code the "&lt;" of a tag is always encoded.
    /// </summary>
    public static bool HasMath(string? html) =>
        html != null
        && (html.Contains("<span class=\"math\">", StringComparison.Ordinal)
            || html.Contains("<div class=\"math\">", StringComparison.Ordinal));

    /// <summary>True when the HTML contains a Mermaid diagram block.</summary>
    public static bool HasDiagrams(string? html) =>
        html != null && html.Contains("<pre class=\"mermaid\">", StringComparison.Ordinal);
}
