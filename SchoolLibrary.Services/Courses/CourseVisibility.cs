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
    /// <summary>The topics shown, in SQL.</summary>
    public static Expression<Func<CourseTopic, bool>> ShownTopic() => t => !t.IsHidden;

    /// <summary>The items shown, in SQL: a shown item of a shown topic.</summary>
    public static Expression<Func<CourseItem, bool>> ShownItem() => i => !i.IsHidden && !i.Topic.IsHidden;

    /// <summary>Whether the topic is shown.</summary>
    public static bool IsShown(CourseTopic topic) => !topic.IsHidden;

    /// <summary>Whether the item is shown; it comes with its topic.</summary>
    public static bool IsShown(CourseItem item) => !item.IsHidden && IsShown(item.Topic);
}
