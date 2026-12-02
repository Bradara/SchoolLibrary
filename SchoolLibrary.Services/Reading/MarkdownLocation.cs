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

    /// <summary>The longest text kept before and after a highlighted passage.</summary>
    public const int MaxContextLength = 64;

    private const string QuotePrefix = "mdtext(";

    /// <summary>
    /// The place of a highlighted passage: "mdtext(12|text before|text after)" — the block it was in (a hint)
    /// and up to <see cref="MaxContextLength"/> characters around the passage, which itself is kept as the
    /// highlight's text. The reader finds the passage again by this quote, also after the document was
    /// edited. The context is one line without "|" (the reader writes it so).
    /// </summary>
    public static bool IsValidQuote(string? location)
    {
        if (location == null
            || location.Length > Data.Models.ReadingPosition.CfiMaxLength
            || !location.StartsWith(QuotePrefix, StringComparison.Ordinal)
            || !location.EndsWith(')'))
        {
            return false;
        }

        var parts = location[QuotePrefix.Length..^1].Split('|');
        return parts.Length == 3
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var block)
            && block <= MaxBlock
            && parts[0] == block.ToString(CultureInfo.InvariantCulture)
            && IsContext(parts[1])
            && IsContext(parts[2]);
    }

    private static bool IsContext(string text) =>
        text.Length <= MaxContextLength && !text.Any(char.IsControl);
}
