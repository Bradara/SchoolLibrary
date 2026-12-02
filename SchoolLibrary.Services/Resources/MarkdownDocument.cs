using System.Text;
using SchoolLibrary.Data.Models;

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
    /// The download name of the document, made from its title: characters a file name cannot hold become
    /// spaces, spaces are collapsed, and the name is short enough for <see cref="ResourceFile.FileNameMaxLength"/>.
    /// </summary>
    public static string FileNameFor(string? title)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }).ToHashSet();
        var name = new StringBuilder();

        foreach (var c in (title ?? string.Empty).Trim())
        {
            var keep = !invalid.Contains(c) && !char.IsControl(c);
            if (keep && !char.IsWhiteSpace(c))
            {
                name.Append(c);
            }
            else if (name.Length > 0 && name[^1] != ' ')
            {
                name.Append(' ');
            }
        }

        var text = name.ToString().Trim().TrimEnd('.');
        var max = ResourceFile.FileNameMaxLength - Extension.Length;
        if (text.Length > max)
        {
            text = text[..max].TrimEnd();
        }

        return (text.Length == 0 ? FallbackName : text) + Extension;
    }
}
