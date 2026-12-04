using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SchoolLibrary.Services.Markdown;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>
/// A question written in Markdown, in a Moodle XML file. Moodle's own Markdown format would break the
/// formulas (it reads "\(" as an escape and does not know "$…$"), so the text is written as the HTML the
/// site shows: formulas as <c>\( … \)</c> and <c>\[ … \]</c> for Moodle's MathJax filter, graphs and
/// drawings as SVG files (<c>@@PLUGINFILE@@/sl-figure-N.svg</c>), since Moodle's HTML cleaner drops inline SVG.
/// Diagrams (Mermaid) stay as their source text: Moodle cannot draw them.
/// <para>
/// The Markdown itself goes into an HTML comment at the end of the text, with a hash of the HTML. The
/// import of this site takes the Markdown back only when the HTML is unchanged; a question edited in
/// Moodle comes back as its (plain) text.
/// </para>
/// </summary>
public static partial class MoodleMarkdown
{
    /// <summary>The file name prefix of a drawn graph or drawing.</summary>
    public const string FigurePrefix = "sl-figure-";

    private const string CommentStart = "<!--sl-markdown:v1:";

    private static readonly IMarkdownRenderer Renderer = new MarkdigMarkdownRenderer();

    // The light theme's colors of the six series (as in site.css)
    private static readonly string[] SeriesColors = { "#2563eb", "#dc2626", "#15803d", "#c2410c", "#9333ea", "#0f766e" };

    /// <summary>A drawn figure written as a file next to the question text.</summary>
    public sealed record Figure(string FileName, byte[] Bytes);

    /// <summary>
    /// The HTML of a Markdown text for Moodle and its figure files. Each picture marker is replaced with what
    /// <paramref name="picture"/> returns (an empty string for a picture that is not written).
    /// </summary>
    public static (string Html, IReadOnlyList<Figure> Figures) ToHtml(string markdown, Func<int, string> picture)
    {
        var html = QuestionImageMarkers.ReplaceInHtml(Renderer.RenderToHtml(markdown), picture);
        var figures = new List<Figure>();
        html = FigureRegex().Replace(html, match =>
        {
            var svg = StandaloneSvg(match.Groups["svg"].Value, out var label);
            if (svg == null)
            {
                return match.Value;
            }

            var name = $"{FigurePrefix}{figures.Count + 1}.svg";
            figures.Add(new Figure(name, Encoding.UTF8.GetBytes(svg)));

            var result = new StringBuilder();
            if (match.Groups["caption"].Success)
            {
                result.Append("<p><strong>").Append(match.Groups["caption"].Value).Append("</strong></p>");
            }

            result.Append($"<p><img src=\"@@PLUGINFILE@@/{name}\" alt=\"{label}\"></p>");
            result.Append(Legend(match.Groups["legend"].Value));
            return result.ToString();
        });

        return (html, figures);
    }

    /// <summary>The comment that carries the Markdown of a question, for the HTML written with it.</summary>
    public static string SourceComment(string html, string markdown)
        => CommentStart + Hash(html) + ":" + Convert.ToBase64String(Encoding.UTF8.GetBytes(markdown)) + "-->";

    /// <summary>
    /// The Markdown carried by a question text written by <see cref="ToHtml"/> and <see cref="SourceComment"/>,
    /// or null when there is none or the HTML has been changed since (edited in Moodle).
    /// </summary>
    public static string? ReadSource(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var match = CommentRegex().Match(text);
        if (!match.Success)
        {
            return null;
        }

        var html = text.Remove(match.Index, match.Length);
        if (!string.Equals(Hash(html), match.Groups["hash"].Value, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var markdown = Encoding.UTF8.GetString(Convert.FromBase64String(match.Groups["data"].Value)).Replace("\r\n", "\n");
            return markdown.Trim().Length == 0 ? null : markdown;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Whether a picture's address is a drawn figure (taken back from the Markdown, not as a picture).</summary>
    public static bool IsFigure(string src)
        => src.StartsWith("@@PLUGINFILE@@/" + FigurePrefix, StringComparison.Ordinal);

    // The hash of the HTML without the spaces Moodle may trim at its ends
    private static string Hash(string html)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(html.Trim())))[..32].ToLowerInvariant();

    // The inline SVG of a figure as a file: with its namespace, size and the site's light colors, since a
    // picture does not get the page's CSS
    private static string? StandaloneSvg(string svg, out string label)
    {
        label = string.Empty;
        var open = SvgOpenRegex().Match(svg);
        if (!open.Success)
        {
            return null;
        }

        var attributes = open.Groups["attributes"].Value;
        var viewBox = Attribute(attributes, "viewBox");
        var size = viewBox?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (size is not { Length: 4 })
        {
            return null;
        }

        label = Attribute(attributes, "aria-label") ?? string.Empty;
        var css = Attribute(attributes, "class") ?? string.Empty;

        var series = string.Concat(SeriesColors.Select((color, i) => $".s{i + 1}{{--c:{color}}}"));
        var style = "svg{font-family:Arial,Helvetica,sans-serif;font-size:12px}"
            + ".grid line{stroke:#dee2e6;stroke-width:1}.axes line{stroke:#6c757d;stroke-width:1.5}"
            + ".axes .frame{fill:none;stroke:#dee2e6}.ticks text,.point-label,.geo-label,.point{fill:#212529}"
            + ".point-label{font-weight:600}"
            + ".curve{fill:none;stroke:var(--c);stroke-width:2.5;stroke-linejoin:round;stroke-linecap:round}"
            + "line.curve{stroke-dasharray:6 4}"
            + ".geo-line{fill:none;stroke:var(--c);stroke-width:2;stroke-linejoin:round;stroke-linecap:round}"
            + ".geo-fill{fill:var(--c);fill-opacity:.1;stroke:none}"
            + ".geo-angle{fill:#c2410c;fill-opacity:.18;stroke:#c2410c;stroke-width:1.5}"
            + ".sl-geometry-svg .point-label,.geo-label{font-size:14px}.geo-label{font-style:italic}"
            + series;

        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>"
            + $"<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"{css}\" viewBox=\"{viewBox}\" width=\"{size[2]}\" height=\"{size[3]}\" role=\"img\" aria-label=\"{label}\">"
            + $"<style>{style}</style><rect x=\"{size[0]}\" y=\"{size[1]}\" width=\"100%\" height=\"100%\" fill=\"#fff\"/>"
            + svg[(open.Index + open.Length)..];
    }

    // The legend of a graph with each swatch as a colored line of text (Moodle keeps the "color" style)
    private static string Legend(string legend)
    {
        if (legend.Length == 0)
        {
            return string.Empty;
        }

        var items = LegendItemRegex().Matches(legend).Select(m =>
        {
            var index = int.Parse(m.Groups["series"].Value, CultureInfo.InvariantCulture) - 1;
            var color = SeriesColors[index % SeriesColors.Length];
            return $"<li><span style=\"color:{color}\" aria-hidden=\"true\">━━</span> {m.Groups["label"].Value}</li>";
        });
        return "<ul>" + string.Concat(items) + "</ul>";
    }

    private static string? Attribute(string attributes, string name)
    {
        var match = Regex.Match(attributes, $"\\b{Regex.Escape(name)}=\"(?<value>[^\"]*)\"");
        return match.Success ? match.Groups["value"].Value : null;
    }

    // A figure drawn by MarkdownGraphs: an optional title, the SVG and an optional legend
    [GeneratedRegex("<figure class=\"sl-graph[^\"]*\">(?:<figcaption class=\"sl-graph-title\">(?<caption>.*?)</figcaption>)?(?<svg><svg\\b.*?</svg>)(?<legend><ul class=\"sl-graph-legend\">.*?</ul>)?</figure>", RegexOptions.Singleline)]
    private static partial Regex FigureRegex();

    [GeneratedRegex("^<svg(?<attributes>[^>]*)>")]
    private static partial Regex SvgOpenRegex();

    [GeneratedRegex("<li class=\"s(?<series>\\d+)\"><span class=\"swatch\" aria-hidden=\"true\"></span>(?<label>.*?)</li>", RegexOptions.Singleline)]
    private static partial Regex LegendItemRegex();

    [GeneratedRegex(@"\s*<!--sl-markdown:v1:(?<hash>[0-9a-f]{32}):(?<data>[A-Za-z0-9+/=]*)-->\s*")]
    private static partial Regex CommentRegex();
}
