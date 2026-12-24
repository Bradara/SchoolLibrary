using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>An item with its topic.</summary>
public sealed record CourseStep(CourseTopicView Topic, CourseItemView Item);

/// <summary>How far one student is in a course. Only for that student: their teachers have the gradebook.</summary>
/// <param name="DoneItems">The items that are done, also those that do not count.</param>
/// <param name="Counted">
/// What counts for the percent, in the order of the course: everything the student can still do or has done. Without the
/// announcements, the class exams (nobody knows whose their attempts are) and what is closed or late and was not done.
/// </param>
/// <param name="Next">Where to go on; null when everything is done.</param>
/// <param name="Due">The assignment with the nearest deadline ahead that is not done, or null.</param>
/// <param name="IsStarted">Whether the student has opened or done anything in the course.</param>
public sealed record CourseCompletion(
    IReadOnlySet<int> DoneItems, IReadOnlyList<CourseStep> Counted, CourseStep? Next, CourseStep? Due, bool IsStarted)
{
    public int Total => Counted.Count;

    public int Done { get; } = Counted.Count(s => DoneItems.Contains(s.Item.Id));

    /// <summary>Rounded down, so that 100 always means everything.</summary>
    public int Percent => Total == 0 ? 0 : Done * 100 / Total;

    public bool IsDone(CourseItemView item) => DoneItems.Contains(item.Id);

    /// <summary>How many of the counted items of a topic are done, and of how many.</summary>
    public (int Done, int Total) Of(CourseTopicView topic)
    {
        var items = Counted.Where(s => s.Topic.Id == topic.Id).ToList();
        return (items.Count(s => IsDone(s.Item)), items.Count);
    }

    /// <summary>Whether everything that counts in the topic is done (and something does).</summary>
    public bool IsDone(CourseTopicView topic) => Of(topic) is { Total: > 0 } of && of.Done == of.Total;
}

/// <summary>What a student has been through in a course and where they go on.</summary>
public interface ICourseCompletionService
{
    /// <summary>
    /// For the course as <see cref="ICourseService.GetAsync"/> gave it to this user; null for anybody but an active
    /// student (guests, teachers and a preview have none).
    /// </summary>
    Task<CourseCompletion?> GetAsync(CourseView course, string? userId);

    /// <summary>
    /// Remembers that the student opened an item, marks a material the first time, and returns the same as
    /// <see cref="GetAsync"/>. For anybody else nothing is stored.
    /// </summary>
    Task<CourseCompletion?> OpenedAsync(CourseView course, int itemId, string? userId);

    /// <summary>The student takes off or puts back the mark of a material they see in the course.</summary>
    Task<ServiceResult> SetDoneAsync(int courseId, int itemId, bool done, ResourceViewer viewer);
}
