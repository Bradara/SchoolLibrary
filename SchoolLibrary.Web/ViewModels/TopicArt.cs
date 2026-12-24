using SchoolLibrary.Services.Courses;

namespace SchoolLibrary.ViewModels;

/// <summary>
/// The white pattern over the color of a topic, drawn from its title: the same topic always looks the same, and two
/// topics in a row have different patterns. The drawing is 400 by 160.
/// </summary>
public sealed record TopicArt(int Pattern, string Title)
{
    public const int Patterns = 5;

    /// <summary>How near two points of the network are when a line joins them.</summary>
    private const int LineLength = 115;

    public static TopicArt For(CourseTopicView topic) => new(topic.Number % Patterns, topic.Title);

    /// <summary>The pattern of a whole course: any of them, but always the same one.</summary>
    public static TopicArt ForCourse(string title) => new(ItemThumb.Vary(title, 0, 0, Patterns - 1), title);

    public int Vary(int part, int min, int max) => ItemThumb.Vary(Title, part, min, max);

    /// <summary>The points of the network pattern.</summary>
    public IReadOnlyList<(int X, int Y)> Points() =>
        Enumerable.Range(0, 16).Select(i => (Vary(i * 2, 0, 400), Vary(i * 2 + 1, 0, 160))).ToList();

    /// <summary>The lines between the near points.</summary>
    public static IEnumerable<((int X, int Y) From, (int X, int Y) To)> Lines(IReadOnlyList<(int X, int Y)> points) =>
        from i in Enumerable.Range(0, points.Count)
        from j in Enumerable.Range(i + 1, points.Count - i - 1)
        let dx = points[i].X - points[j].X
        let dy = points[i].Y - points[j].Y
        where dx * dx + dy * dy < LineLength * LineLength
        select (points[i], points[j]);
}
