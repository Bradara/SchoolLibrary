using System.Globalization;
using System.Linq.Expressions;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// When a topic or an item of a course is shown to those who read the course: its students, and everybody at a public
/// course. This is the only place with the rule, in SQL and in memory; who reads the course and who sees everything in
/// it is in <see cref="CourseRights"/>. What is given to groups is shown only to their students.
/// </summary>
/// <remarks>
/// Inside a query over another entity keep the expression in a variable first and apply it with
/// <c>AsQueryable()</c>: EF puts a variable in the query, but cannot translate the call itself.
/// </remarks>
public static class CourseVisibility
{
    /// <summary>The topics shown now to a user (null for a guest), in SQL.</summary>
    public static Expression<Func<CourseTopic, bool>> ShownTopic(string? userId)
    {
        var now = DateTime.UtcNow;
        return t => !t.IsHidden && (t.VisibleFrom == null || t.VisibleFrom <= now)
            && (!t.Groups.Any()
                || t.Groups.Any(g => g.Members.Any(m => m.UserId == userId && m.Status == CourseMemberStatus.Active)));
    }

    /// <summary>The items shown now to a user (null for a guest), in SQL: a shown item of a shown topic.</summary>
    public static Expression<Func<CourseItem, bool>> ShownItem(string? userId)
    {
        var now = DateTime.UtcNow;
        return i => !i.IsHidden && (i.VisibleFrom == null || i.VisibleFrom <= now)
            && (!i.Groups.Any()
                || i.Groups.Any(g => g.Members.Any(m => m.UserId == userId && m.Status == CourseMemberStatus.Active)))
            && !i.Topic.IsHidden && (i.Topic.VisibleFrom == null || i.Topic.VisibleFrom <= now)
            && (!i.Topic.Groups.Any()
                || i.Topic.Groups.Any(g => g.Members.Any(m => m.UserId == userId && m.Status == CourseMemberStatus.Active)));
    }

    /// <summary>
    /// The topics shown now to everybody or to some group, in SQL: for the course's teachers, who are in no group.
    /// </summary>
    public static Expression<Func<CourseTopic, bool>> PublishedTopic()
    {
        var now = DateTime.UtcNow;
        return t => !t.IsHidden && (t.VisibleFrom == null || t.VisibleFrom <= now);
    }

    /// <summary>
    /// Whether the topic is shown now to a student of the group (see <see cref="CourseChecks.GroupIdAsync"/>); null for a
    /// guest or a student in no group.
    /// </summary>
    public static bool IsShown(CourseTopic topic, int? groupId) => IsPublished(topic) && IsFor(topic.Groups, groupId);

    /// <summary>Whether the item is shown now to a student of the group; it comes with its topic.</summary>
    public static bool IsShown(CourseItem item, int? groupId) =>
        IsPublished(item) && IsFor(item.Groups, groupId) && IsFor(item.Topic.Groups, groupId);

    /// <summary>Whether the topic is shown now to everybody or to some group.</summary>
    public static bool IsPublished(CourseTopic topic) => !topic.IsHidden && Upcoming(topic.VisibleFrom) == null;

    /// <summary>Whether the item is shown now to everybody or to some group; it comes with its topic.</summary>
    public static bool IsPublished(CourseItem item) =>
        !item.IsHidden && Upcoming(item.VisibleFrom) == null && IsPublished(item.Topic);

    /// <summary>The topics whose name and date the students see before their time, in SQL; for which groups is not checked.</summary>
    public static Expression<Func<CourseTopic, bool>> LockedTopic()
    {
        var now = DateTime.UtcNow;
        return t => t.ShowLocked && !t.IsHidden && !t.IsAnnouncements && t.VisibleFrom > now;
    }

    /// <summary>
    /// Whether the students of the group see only the name and the date of the topic. Nothing in it is shown:
    /// <c>IsShown</c> is false until the time comes.
    /// </summary>
    public static bool IsLocked(CourseTopic topic, int? groupId) => IsLocked(topic) && IsFor(topic.Groups, groupId);

    /// <summary>Whether the topic waits for its time with its name shown, for everybody or for some group.</summary>
    public static bool IsLocked(CourseTopic topic) =>
        topic is { ShowLocked: true, IsHidden: false, IsAnnouncements: false } && Upcoming(topic.VisibleFrom) != null;

    /// <summary>
    /// The groups an item is for, of those its topic is for; null when it is for everybody, and none when the two have no
    /// group in common: then no student sees it. The item comes with its topic.
    /// </summary>
    public static IReadOnlyList<CourseGroup>? GroupsOf(CourseItem item) =>
        item.Groups.Count == 0 ? item.Topic.Groups.Count == 0 ? null : ByName(item.Topic.Groups)
        : ByName(item.Groups.Where(g => IsFor(item.Topic.Groups, g.Id)));

    /// <summary>
    /// The groups that something in several places of a course is for; null when it is for everybody. The places the
    /// students do not see yet matter only when they see none of them.
    /// </summary>
    public static IReadOnlyList<CourseGroup>? GroupsOf(IReadOnlyCollection<CourseItem> places)
    {
        var published = places.Where(IsPublished).ToList();
        var groups = (published.Count > 0 ? published : places).Select(GroupsOf).ToList();
        return groups.Count == 0 || groups.Contains(null) ? null : ByName(groups.SelectMany(g => g!).DistinctBy(g => g.Id));
    }

    /// <summary>Whether a student of the group (null: of none) is among those that <c>GroupsOf</c> gave.</summary>
    public static bool Includes(IReadOnlyList<CourseGroup>? groups, int? groupId) =>
        groups == null || groups.Any(g => g.Id == groupId);

    private static List<CourseGroup> ByName(IEnumerable<CourseGroup> groups) =>
        groups.OrderBy(g => g.Name, StringComparer.Create(new CultureInfo("bg-BG"), true)).ToList();

    private static bool IsFor(ICollection<CourseGroup> groups, int? groupId) =>
        groups.Count == 0 || groups.Any(g => g.Id == groupId);

    /// <summary>
    /// When the item will be shown, if only a time ahead (its own or its topic's, the later one) keeps it from the
    /// students; null when it is shown now or hidden. For which groups it is does not matter here.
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
