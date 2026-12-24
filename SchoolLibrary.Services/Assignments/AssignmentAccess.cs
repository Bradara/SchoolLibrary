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
    /// visible topic (both for everybody or for the student's group), or once they handed in work (their work does not disappear when the item is hidden).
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

        return await context.CourseItems.Where(CourseVisibility.ShownItem(viewer.UserId)).AnyAsync(i => i.AssignmentId == assignment.Id)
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

    /// <summary>
    /// Why the student cannot work on the assignment now, or null. The teacher asked for returned work to be
    /// corrected, so the deadline does not stop that.
    /// </summary>
    /// <param name="last">The status of the last work handed in; null before the first.</param>
    public static string? Refusal(Assignment assignment, bool isArchived, SubmissionStatus? last, DateTime now)
    {
        if (isArchived)
        {
            return "Курсът е архивиран и не приема решения.";
        }

        if (!assignment.IsOpen)
        {
            return "Заданието е затворено и не приема решения.";
        }

        var isPast = assignment.DueOn < now;
        return last switch
        {
            SubmissionStatus.Graded => "Решението вече е оценено.",
            SubmissionStatus.Submitted when isPast => "Срокът мина и предаденото решение вече не може да се смени.",
            null when isPast && !assignment.AllowLate => "Срокът за предаване мина.",
            _ => null
        };
    }
}
