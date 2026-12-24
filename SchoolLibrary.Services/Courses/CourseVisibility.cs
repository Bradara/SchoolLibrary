using System.Linq.Expressions;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// When a topic or an item of a course is shown to those who read the course: its students, and everybody at a public
/// course. This is the only place with the rule, in SQL and in memory; who reads the course and who sees everything in
/// it is in <see cref="CourseRights"/>.
/// </summary>
/// <remarks>
/// Inside a query over another entity keep the expression in a variable first and apply it with
/// <c>AsQueryable()</c>: EF puts a variable in the query, but cannot translate the call itself.
/// </remarks>
public static class CourseVisibility
{
    /// <summary>The topics shown now, in SQL.</summary>
    public static Expression<Func<CourseTopic, bool>> ShownTopic()
    {
        var now = DateTime.UtcNow;
        return t => !t.IsHidden && (t.VisibleFrom == null || t.VisibleFrom <= now);
    }

    /// <summary>The items shown now, in SQL: a shown item of a shown topic.</summary>
    public static Expression<Func<CourseItem, bool>> ShownItem()
    {
        var now = DateTime.UtcNow;
        return i => !i.IsHidden && (i.VisibleFrom == null || i.VisibleFrom <= now)
            && !i.Topic.IsHidden && (i.Topic.VisibleFrom == null || i.Topic.VisibleFrom <= now);
    }

    /// <summary>Whether the topic is shown now.</summary>
    public static bool IsShown(CourseTopic topic) => !topic.IsHidden && Upcoming(topic.VisibleFrom) == null;

    /// <summary>Whether the item is shown now; it comes with its topic.</summary>
    public static bool IsShown(CourseItem item) =>
        !item.IsHidden && Upcoming(item.VisibleFrom) == null && IsShown(item.Topic);

    /// <summary>
    /// When the item will be shown, if only a time ahead (its own or its topic's, the later one) keeps it from the
    /// students; null when it is shown now or hidden.
    /// </summary>
    public static DateTime? ShownFrom(CourseItem item)
    {
        if (item.IsHidden || item.Topic.IsHidden)
        {
            return null;
        }

        var (own, topic) = (Upcoming(item.VisibleFrom), Upcoming(item.Topic.VisibleFrom));
        return own == null || topic > own ? topic : own;
    }

    /// <summary>The time of showing while it is still ahead; null once it has come, or without one.</summary>
    public static DateTime? Upcoming(DateTime? visibleFrom) => visibleFrom > DateTime.UtcNow ? visibleFrom : null;

    /// <summary>
    /// Whether a topic is hidden in a copy of its course. The time of showing is not copied, so what had one (even one
    /// that has come) waits hidden until the teacher shows it or chooses a new time.
    /// </summary>
    public static bool HiddenInCopy(CourseTopic topic) => topic.IsHidden || topic.VisibleFrom != null;

    /// <summary>The same for an item; its topic is judged on its own.</summary>
    public static bool HiddenInCopy(CourseItem item) => item.IsHidden || item.VisibleFrom != null;
}
