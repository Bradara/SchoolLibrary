namespace SchoolLibrary.Services.Markdown;

/// <summary>
/// Tells which browser-side features a rendered (and sanitized) Markdown document needs, so a page
/// loads the extra scripts only when the document uses them.
/// </summary>
public static class MarkdownFeatures
{
    /// <summary>The class Markdig puts on a formula (inline span or display div).</summary>
    public const string MathClass = "math";

    /// <summary>
    /// True when the HTML contains a formula that Markdig marked for rendering. The check looks for the
    /// element, not the bare text: inside code the "&lt;" of a tag is always encoded.
    /// </summary>
    public static bool HasMath(string? html) =>
        html != null
        && (html.Contains("<span class=\"math\">", StringComparison.Ordinal)
            || html.Contains("<div class=\"math\">", StringComparison.Ordinal));
}
