using System.Text.RegularExpressions;
using Markdig;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>
/// A question text on one line of plain text, for places that cannot show it rendered: a drop-down,
/// the list of a quiz's questions. Picture markers become "[изображение]"; a Markdown text loses its
/// formatting marks, and a diagram, graph or drawing is named instead of showing its source.
/// </summary>
public static partial class QuestionSummary
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .Build();

    public static string Of(Question question) => Of(question.Text, question.TextFormat);

    public static string Of(string? text, TextFormat format)
    {
        var plain = QuestionImageMarkers.ToPlainText(text);
        if (format == TextFormat.Markdown && plain.Length > 0)
        {
            plain = Markdig.Markdown.ToPlainText(FigureRegex().Replace(plain, m => "\n\n" + Name(m.Groups["kind"].Value) + "\n\n"), Pipeline);
        }

        return SpacesRegex().Replace(plain, " ").Trim();
    }

    private static string Name(string kind) => kind.ToLowerInvariant() switch
    {
        "mermaid" => "[диаграма]",
        "graph" => "[графика]",
        _ => "[чертеж]"
    };

    // A fenced block of a diagram, a graph or a drawing, up to its closing fence (or the end of the text)
    [GeneratedRegex(@"(?ms)^[ \t]*(?<fence>`{3,}|~{3,})[ \t]*(?<kind>mermaid|graph|geometry)\b.*?(^[ \t]*\k<fence>[ \t]*$|\z)", RegexOptions.IgnoreCase)]
    private static partial Regex FigureRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRegex();
}
