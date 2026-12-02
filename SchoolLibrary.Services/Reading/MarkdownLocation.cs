using System.Globalization;
using System.Text.RegularExpressions;

namespace SchoolLibrary.Services.Reading;

/// <summary>
/// A place in a Markdown document, kept in the same column as an EPUB or PDF location: "mdblock(12)" is the
/// thirteenth block of the document (a paragraph, heading, list, table, formula, …, counted from 0). After the
/// text is edited the number may point a little off, which is enough to continue reading.
/// </summary>
public static partial class MarkdownLocation
{
    /// <summary>More blocks than a document of 200 000 characters can have; a bigger number is refused.</summary>
    public const int MaxBlock = 99_999;

    [GeneratedRegex(@"^mdblock\((0|[1-9][0-9]{0,4})\)$", RegexOptions.CultureInvariant)]
    private static partial Regex LocationPattern();

    /// <summary>Whether a stored file is a Markdown document ("text/markdown; charset=utf-8").</summary>
    public static bool IsMarkdown(string? contentType) =>
        contentType != null && contentType.StartsWith("text/markdown", StringComparison.OrdinalIgnoreCase);

    /// <summary>The location of the block, for example "mdblock(12)".</summary>
    public static string Format(int block) => "mdblock(" + block.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>The block number of a location such as "mdblock(12)", or null when it is not one.</summary>
    public static int? BlockOf(string? location)
    {
        if (string.IsNullOrEmpty(location))
        {
            return null;
        }

        var match = LocationPattern().Match(location);
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    public static bool IsValid(string? location) => BlockOf(location) != null;
}
