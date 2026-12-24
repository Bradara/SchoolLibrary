using SchoolLibrary.Data.Common;
using SchoolLibrary.Services.Courses;

namespace SchoolLibrary.ViewModels;

/// <summary>What the drawn picture of a course item shows.</summary>
public enum ThumbDrawing
{
    Page,
    Video,
    Interactive,
    Pdf,
    Book,
    Text,
    Document,
    Practice,
    Exam,
    Assignment,

    /// <summary>The item points to something the viewer may no longer open.</summary>
    Unavailable
}

/// <summary>
/// The small picture of a course item: the real cover of a book or a PDF, or else a drawing for the kind of the item
/// in the color of its topic. The drawing is made by the site itself (an SVG in the page): the visitor's browser
/// never asks another site for it.
/// </summary>
/// <param name="CoverVersion">The version of the cover of resource <paramref name="TargetId"/>, or null for a drawing.</param>
public sealed record ItemThumb(ThumbDrawing Drawing, string Color, string Title, int TargetId, string? CoverVersion = null)
{
    // The subject colors in an order where neighbors differ clearly; without the gray, which is for the announcements
    private static readonly string[] TopicColors =
    {
        "#0f9d8a", "#2f6fed", "#9c36b5", "#e8590c", "#2f9e44", "#d6336c", "#0891b2", "#b7791f", "#6741d9", "#e03131", "#5c940d"
    };

    public static ItemThumb For(CourseItemView item, CourseTopicView topic) =>
        new(DrawingOf(item), TopicColor(topic), item.Title, item.TargetId, item.IsAvailable ? item.CoverVersion : null);

    /// <summary>The color of a topic by its number: two topics in a row never share one.</summary>
    public static string TopicColor(CourseTopicView topic) => topic.IsAnnouncements || topic.Number < 1
        ? SubjectAppearance.DefaultColor
        : TopicColors[(topic.Number - 1) % TopicColors.Length];

    /// <summary>
    /// A number from <paramref name="min"/> to <paramref name="max"/> that depends only on the title and on
    /// <paramref name="part"/>: the drawings of two items differ a little, and one item always looks the same.
    /// Whole numbers, so the server's culture cannot put a decimal comma in the SVG.
    /// </summary>
    public int Vary(int part, int min, int max) => Vary(Title, part, min, max);

    /// <inheritdoc cref="Vary(int, int, int)"/>
    internal static int Vary(string title, int part, int min, int max)
    {
        // FNV-1a: string.GetHashCode gives another number after every restart
        var hash = 2166136261u;
        foreach (var ch in title)
        {
            hash = unchecked((hash ^ ch) * 16777619u);
        }

        hash = unchecked((hash ^ (uint)part) * 16777619u);
        hash ^= hash >> 15;
        return min + (int)(hash % (uint)(max - min + 1));
    }

    private static ThumbDrawing DrawingOf(CourseItemView item)
    {
        if (!item.IsAvailable)
        {
            return ThumbDrawing.Unavailable;
        }

        return item.Kind switch
        {
            CourseItemKind.Quiz => ThumbDrawing.Practice,
            CourseItemKind.Exam => ThumbDrawing.Exam,
            CourseItemKind.Assignment => ThumbDrawing.Assignment,
            _ => item.Media switch
            {
                ResourceMediaType.Video => ThumbDrawing.Video,
                ResourceMediaType.Interactive => ThumbDrawing.Interactive,
                ResourceMediaType.Pdf => ThumbDrawing.Pdf,
                ResourceMediaType.Epub => ThumbDrawing.Book,
                ResourceMediaType.Markdown => ThumbDrawing.Text,
                ResourceMediaType.Document => ThumbDrawing.Document,
                _ => ThumbDrawing.Page
            }
        };
    }
}
