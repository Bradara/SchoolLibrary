using System.Globalization;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Resources;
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
/// The picture of a course item or a resource card: the one the teacher chose, the cover of a book or a PDF, or else a drawing for the kind
/// in the color of the topic or of the subject. The drawing is made by the site itself (an SVG in the page): the visitor's browser
/// never asks another site for it.
/// </summary>
/// <param name="CoverVersion">The version of the picture or cover of resource <paramref name="TargetId"/>, or null for a drawing.</param>
/// <param name="Credit">The author and license to show next to the picture; null when it needs none.</param>
public sealed record ItemThumb(ThumbDrawing Drawing, string Color, string Title, int TargetId, string? CoverVersion = null, PictureCredit? Credit = null)
{
    // The subject colors in an order where neighbors differ clearly; without the gray, which is for the announcements
    private static readonly string[] TopicColors =
    {
        "#0f9d8a", "#2f6fed", "#9c36b5", "#e8590c", "#2f9e44", "#d6336c", "#0891b2", "#b7791f", "#6741d9", "#e03131", "#5c940d"
    };

    public static ItemThumb For(CourseItemView item, CourseTopicView topic) =>
        new(DrawingOf(item), TopicColor(topic), item.Title, item.TargetId, item.IsAvailable ? item.CoverVersion : null,
            item.IsAvailable ? item.PictureCredit : null);

    /// <summary>For a place too small for the credit: the drawing instead of a picture that needs one.</summary>
    public ItemThumb WithoutCredit => Credit == null ? this : this with { CoverVersion = null, Credit = null };

    /// <summary>
    /// The picture of a resource card. Resources of one subject and kind stand next to each other in the catalog, so
    /// the drawing turns the color of the subject a little by the title: the cards are not all alike.
    /// </summary>
    public static ItemThumb For(Resource resource, string subjectColor) =>
        new(DrawingOf(ResourceMedia.Detect(resource)), TurnHue(subjectColor, Vary(resource.Title, 9, -45, 45)),
            resource.Title, resource.Id, ResourceCovers.VersionOf(resource), resource.PictureCredit);

    /// <summary>The color "#rrggbb" with its hue turned by some degrees; the lightness and the saturation stay.</summary>
    public static string TurnHue(string color, int degrees)
    {
        var rgb = new[] { 1, 3, 5 }
            .Select(i => int.Parse(color.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0).ToArray();
        double max = rgb.Max(), min = rgb.Min(), chroma = max - min;
        if (chroma == 0)
        {
            return color;
        }

        var hue = max == rgb[0] ? (rgb[1] - rgb[2]) / chroma
            : max == rgb[1] ? (rgb[2] - rgb[0]) / chroma + 2
            : (rgb[0] - rgb[1]) / chroma + 4;
        hue = ((hue * 60 + degrees) % 360 + 360) % 360 / 60;

        // Each channel follows the same curve around the color wheel, a third of the wheel apart
        string Channel(int shift)
        {
            var k = (shift + hue) % 6;
            var value = max - chroma * Math.Clamp(Math.Min(k, 4 - k), 0, 1);
            return ((int)Math.Round(value * 255)).ToString("x2", CultureInfo.InvariantCulture);
        }

        return "#" + Channel(5) + Channel(3) + Channel(1);
    }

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
            _ => DrawingOf(item.Media)
        };
    }

    private static ThumbDrawing DrawingOf(ResourceMediaType? media) => media switch
    {
        ResourceMediaType.Video => ThumbDrawing.Video,
        ResourceMediaType.Interactive => ThumbDrawing.Interactive,
        ResourceMediaType.Pdf => ThumbDrawing.Pdf,
        ResourceMediaType.Epub => ThumbDrawing.Book,
        ResourceMediaType.Markdown => ThumbDrawing.Text,
        ResourceMediaType.Document => ThumbDrawing.Document,
        _ => ThumbDrawing.Page
    };
}
