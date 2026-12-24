using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>
/// Who may practise a quiz: a published practice of the catalog is open to everyone; a course's own practice
/// follows the course, as its resources do (see <see cref="ResourceVisibility.VisibleTo"/>).
/// </summary>
public static class PracticeAccess
{
    /// <summary>The published practices the viewer may open, in SQL.</summary>
    public static IQueryable<Quiz> PractisableBy(this IQueryable<Quiz> query, ResourceViewer? viewer)
    {
        viewer ??= ResourceViewer.Anonymous;
        query = query.Where(q => q.Mode == QuizMode.Practice && q.IsPublished);
        if (viewer.IsAdministrator)
        {
            return query;
        }

        var userId = viewer.UserId;
        var shown = CourseVisibility.ShownItem(userId);
        if (userId == null)
        {
            return query.Where(q => q.CourseId == null
                || (!q.Course!.IsHiddenByAdmin && q.Course.Access == CourseAccess.Public
                    && q.Course.Topics.SelectMany(t => t.Items).AsQueryable().Where(shown).Any(i =>
                        i.QuizId == q.Id || (i.Resource != null && i.Resource.Steps.Any(s => s.QuizId == q.Id)))));
        }

        return query.Where(q => q.CourseId == null
            || q.OwnerId == userId
            || q.Course!.OwnerId == userId
            || q.Course.Members.Any(m => m.UserId == userId && m.Role == CourseRole.Teacher)
            || (!q.Course.IsHiddenByAdmin
                && (q.Course.Access == CourseAccess.Public
                    || q.Course.Members.Any(m => m.UserId == userId && m.Status == CourseMemberStatus.Active))
                && q.Course.Topics.SelectMany(t => t.Items).AsQueryable().Where(shown).Any(i =>
                    i.QuizId == q.Id || (i.Resource != null && i.Resource.Steps.Any(s => s.QuizId == q.Id)))));
    }

    /// <summary>The viewer of a signed-in user known only by id (the practice runs are per user).</summary>
    public static ResourceViewer ForUser(string? userId) =>
        userId == null ? ResourceViewer.Anonymous : new ResourceViewer(userId, ResourceAudience.Guests, false);
}
