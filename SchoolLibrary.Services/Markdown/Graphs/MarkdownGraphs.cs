using System.Net;
using System.Text.RegularExpressions;

namespace SchoolLibrary.Services.Markdown.Graphs;

/// <summary>
/// Replaces the ```graph blocks (graphs of functions) and the ```geometry blocks (geometric drawings) of
/// sanitized Markdown HTML with drawn figures. It runs after the sanitizer: the block's text reaches it
/// HTML-encoded, and the SVG put in its place is written entirely by <see cref="GraphSvgWriter"/> and
/// <see cref="GeometrySvgWriter"/> (numbers and encoded text), so nothing from the document becomes markup.
/// </summary>
public static partial class MarkdownGraphs
{
    public const string BlockClass = "language-graph";
    public const string GeometryBlockClass = "language-geometry";

    /// <summary>The most graphs and drawings in one document, counted together.</summary>
    public const int MaxGraphs = 20;

    [GeneratedRegex("<pre><code class=\"language-(?<kind>graph|geometry)\">(?<source>.*?)</code></pre>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Block();

    public static string ReplaceBlocks(string html)
    {
        if (!html.Contains("class=\"language-graph\"", StringComparison.Ordinal)
            && !html.Contains("class=\"language-geometry\"", StringComparison.Ordinal))
        {
            return html;
        }

        var count = 0;
        return Block().Replace(html, match =>
        {
            var source = WebUtility.HtmlDecode(match.Groups["source"].Value).TrimEnd('\n');
            var geometry = match.Groups["kind"].Value == "geometry";

            if (++count > MaxGraphs)
            {
                var reason = $"един документ може да има най-много {MaxGraphs} графики и чертежа.";
                return geometry ? GeometrySvgWriter.WriteError(source, reason) : GraphSvgWriter.WriteError(source, reason);
            }

            try
            {
                return geometry
                    ? GeometrySvgWriter.Write(GeometrySpec.Parse(source), count)
                    : GraphSvgWriter.Write(GraphSpec.Parse(source), count);
            }
            catch (GraphException e)
            {
                return geometry ? GeometrySvgWriter.WriteError(source, e.Message) : GraphSvgWriter.WriteError(source, e.Message);
            }
        });
    }
}
