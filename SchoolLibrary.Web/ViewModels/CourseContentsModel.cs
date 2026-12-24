using SchoolLibrary.Services.Courses;

namespace SchoolLibrary.ViewModels;

/// <summary>
/// The contents of a course beside the page (_CourseContents, shown by the layout): every topic folds out to its items.
/// The course comes as its viewer sees it, so the menu never names what is hidden from them.
/// </summary>
/// <param name="TopicId">The topic that is open, or null on the course page.</param>
/// <param name="ItemId">The item that is open, or null on the page of a topic.</param>
/// <param name="Completion">What the student has done, for the check marks; null for everybody else.</param>
/// <param name="Edits">Beside the editing page of a topic: the topics lead to their editing pages.</param>
public sealed record CourseContentsModel(CourseView Course, int? TopicId = null, int? ItemId = null, bool Edits = false, CourseCompletion? Completion = null)
{
    /// <summary>Where a view leaves its contents for the layout.</summary>
    public const string ViewDataKey = "CourseContents";

    /// <summary>The contents for a page of the course; null when there is nothing to choose from.</summary>
    public static CourseContentsModel? For(CourseView course, int? topicId = null, int? itemId = null, CourseCompletion? completion = null) =>
        course.ContentVisible && course.Topics.Any(t => !t.IsAnnouncements || t.Items.Count > 0)
            ? new CourseContentsModel(course, topicId, itemId, Completion: completion)
            : null;

    public static CourseContentsModel? For(CoursePathBarModel? path) =>
        path == null ? null : For(path.Course, path.Topic.Id, path.Item.Id, path.Completion);

    public bool IsCurrent(CourseTopicView topic) => topic.Id == TopicId;

    public bool IsCurrent(CourseItemView item) => item.Id == ItemId;

    /// <summary>Not for the students now, or closed: shown paler.</summary>
    public static bool IsMuted(CourseItemView item) =>
        !item.IsAvailable || item.IsNotShown || item.IsClosed || item.NotForStudents;

    /// <summary>What the icon and the pale color mean, in words.</summary>
    public static string Hint(CourseItemView item) =>
        !item.IsAvailable
            ? "Вече не е достъпен"
            : item.Label
                + (item.ClassName != null ? " · " + item.ClassName : "")
                + (item.IsClosed ? " · приключил" : "")
                + State(item.IsHidden, item.ShownFrom, item.Groups);

    public static string? Hint(CourseTopicView topic)
    {
        var state = State(topic.IsHidden, topic.ShownFrom, topic.Groups) + (topic.IsLocked ? " · заключена" : "");
        return state.Length == 0 ? null : state[3..];
    }

    private static string State(bool hidden, DateTime? shownFrom, IReadOnlyList<CourseGroupView> groups) =>
        (hidden ? " · скрито за учениците" : "")
        + (shownFrom is { } from ? " · показва се от " + AssignmentLabels.Time(from) : "")
        + (groups.Count > 0 ? " · само за " + string.Join(", ", groups.Select(g => g.Name)) : "");
}
