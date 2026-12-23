using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Assignments;

/// <summary>Who reads an assignment, in one place.</summary>
internal static class AssignmentAccess
{
    /// <summary>
    /// The course's teachers and administrators always; an active student while it sits in a visible item of a
    /// visible topic, or once they handed in work (their work does not disappear when the item is hidden).
    /// Never guests, visitors or those waiting for approval. The assignment comes with its course.
    /// </summary>
    public static async Task<bool> CanReadAsync(ApplicationDbContext context, Assignment assignment, ResourceViewer viewer)
    {
        var role = await CourseChecks.RoleAsync(context, assignment.Course, viewer);
        if (CourseRights.SeesHidden(role))
        {
            return true;
        }

        if (role != CourseViewerRole.Student)
        {
            return false;
        }

        return await context.CourseItems.AnyAsync(i => i.AssignmentId == assignment.Id && !i.IsHidden && !i.Topic.IsHidden)
            || await context.AssignmentSubmissions.AnyAsync(s => s.AssignmentId == assignment.Id
                && s.UserId == viewer.UserId && s.Status != SubmissionStatus.Draft);
    }

    /// <summary>
    /// How long after the deadline the work was handed in, in seconds; null when on time or without a deadline.
    /// Only the first try can be late: the later ones were asked for by the teacher, who returned the work.
    /// </summary>
    public static int? LateBySeconds(DateTime? dueOn, DateTime submittedOn, int number)
    {
        if (dueOn is not { } due || number > 1 || submittedOn <= due)
        {
            return null;
        }

        var seconds = Math.Ceiling((submittedOn - due).TotalSeconds);
        return seconds >= int.MaxValue ? int.MaxValue : (int)seconds;
    }
}
