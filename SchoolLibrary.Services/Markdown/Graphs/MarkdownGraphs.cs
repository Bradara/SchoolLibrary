using System.Net;
using System.Text.RegularExpressions;

namespace SchoolLibrary.Services.Markdown.Graphs;

/// <summary>
/// Replaces the ```graph blocks of sanitized Markdown HTML with drawn graphs. It runs after the
/// sanitizer: the block's text reaches it HTML-encoded, and the SVG put in its place is written
/// entirely by <see cref="GraphSvgWriter"/> (numbers and encoded text), so nothing from the document
/// becomes markup.
/// </summary>
public static partial class MarkdownGraphs
{
    public const string BlockClass = "language-graph";
    public const int MaxGraphs = 20;

    [GeneratedRegex("<pre><code class=\"language-graph\">(?<source>.*?)</code></pre>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Block();

    public static string ReplaceBlocks(string html)
    {
        if (!html.Contains("class=\"language-graph\"", StringComparison.Ordinal))
        {
            return html;
        }

        var count = 0;
        return Block().Replace(html, match =>
        {
            var source = WebUtility.HtmlDecode(match.Groups["source"].Value).TrimEnd('\n');

            if (++count > MaxGraphs)
            {
                return GraphSvgWriter.WriteError(source, $"един документ може да има най-много {MaxGraphs} графики.");
            }

            try
            {
                return GraphSvgWriter.Write(GraphSpec.Parse(source), count);
            }
            catch (GraphException e)
            {
                return GraphSvgWriter.WriteError(source, e.Message);
            }
        });
    }
}
