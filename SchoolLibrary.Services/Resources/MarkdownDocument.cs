using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Resources;

/// <summary>Rules for a Markdown document written in the site's editor (saved as an uploaded .md file).</summary>
public static class MarkdownDocument
{
    /// <summary>The longest document the editor accepts, in characters (about 400 KB of Cyrillic text).</summary>
    public const int MaxLength = 200_000;

    private const string Extension = ".md";
    private const string FallbackName = "документ";

    /// <summary>Line endings as LF, so the same text always gives the same file (and the same hash).</summary>
    public static string Normalize(string? markdown) =>
        (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>
    /// The download name of the document, made from its title and short enough for
    /// <see cref="ResourceFile.FileNameMaxLength"/>.
    /// </summary>
    public static string FileNameFor(string? title)
    {
        var name = FileNames.Clean(title, ResourceFile.FileNameMaxLength - Extension.Length);
        return (name.Length == 0 ? FallbackName : name) + Extension;
    }
}
