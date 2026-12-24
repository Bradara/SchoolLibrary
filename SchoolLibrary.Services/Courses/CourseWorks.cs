using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// An exam or assignment of a course, with what decides a cell; <paramref name="Assignment"/> is null for an exam,
/// <paramref name="Groups"/> when it is for everybody.
/// </summary>
internal sealed record CoursePlace(
    GradebookColumn Column, bool IsOpen, decimal MaxPoints, Assignment? Assignment, IReadOnlyList<CourseGroup>? Groups);

/// <summary>
/// The work one student handed in (or an exam being taken). <paramref name="MaxPoints"/> is only for an exam attempt:
/// each one has its own questions. <paramref name="Status"/> is only for an assignment.
/// </summary>
internal sealed record CourseWork(string UserId, GradebookColumnKind Kind, int ColumnId, int Id, GradebookState State,
    decimal? Points, decimal? MaxPoints, bool IsLate, SubmissionStatus? Status);

/// <summary>
/// The exams and assignments of a course and the students' work in them: read the same way for the teacher's gradebook
/// and for the student's own page. Every query returns flat rows, nothing multiplies with the number of questions.
/// </summary>
internal static class CourseWorks
{
    /// <summary>All the work handed in, or only one student's. A draft of an assignment is not in it.</summary>
    public static async Task<List<CourseWork>> WorksAsync(ApplicationDbContext context, int courseId, string? userId = null) =>
        [.. await ExamWorksAsync(context, courseId, userId), .. await AssignmentWorksAsync(context, courseId, userId)];

    /// <summary>The exams of the course that somebody has handed in.</summary>
    public static async Task<HashSet<int>> HeldExamIdsAsync(ApplicationDbContext context, int courseId) =>
        (await context.QuizAttempts.AsNoTracking()
            .Where(a => a.ExamAssignment!.CourseId == courseId && a.UserId != null && a.SubmittedOn != null)
            .Select(a => a.ExamAssignmentId!.Value)
            .Distinct()
            .ToListAsync()).ToHashSet();

    /// <summary>One student and one column. <paramref name="held"/>: the exams that somebody has handed in.</summary>
    public static GradebookCell Cell(CoursePlace place, CourseWork? work, IReadOnlySet<int> held, DateTime now)
    {
        if (work == null)
        {
            // A closed exam that nobody has taken has not been held yet
            var missed = place.Column.Kind == GradebookColumnKind.Exam
                ? !place.IsOpen && held.Contains(place.Column.Id)
                : place.Column.DueOn < now;
            return new GradebookCell(missed ? GradebookState.Missing : GradebookState.NotStarted);
        }

        if (work.State != GradebookState.Graded)
        {
            return new GradebookCell(work.State, work.Id, IsLate: work.IsLate);
        }

        var max = work.MaxPoints ?? place.MaxPoints;
        return new GradebookCell(GradebookState.Graded, work.Id, work.Points, max,
            max > 0 ? place.Column.Grading?.Mark(work.Points ?? 0, max) : null, work.IsLate);
    }

    /// <summary>In the order of the course; what is in no topic comes last.</summary>
    public static async Task<List<CoursePlace>> PlacesAsync(ApplicationDbContext context, int courseId)
    {
        var items = await context.CourseItems.AsNoTracking()
            .Where(i => i.Topic.CourseId == courseId && (i.ExamAssignmentId != null || i.AssignmentId != null))
            .OrderByDescending(i => i.Topic.IsAnnouncements).ThenBy(i => i.Topic.Order).ThenBy(i => i.Order).ThenBy(i => i.Id)
            .Include(i => i.Topic)
            .ToListAsync();
        var exams = await context.ExamAssignments.AsNoTracking()
            .Where(e => e.CourseId == courseId)
            .Include(e => e.Quiz)
            .ToListAsync();
        var assignments = await context.Assignments.AsNoTracking()
            .Where(a => a.CourseId == courseId)
            .ToListAsync();

        var places = exams.Select(e =>
            {
                var at = items.Where(i => i.ExamAssignmentId == e.Id).ToList();
                var groups = CourseVisibility.GroupsOf(at);
                return (Index: at.Count == 0 ? int.MaxValue : items.IndexOf(at[0]), Place: new CoursePlace(
                    new GradebookColumn(GradebookColumnKind.Exam, e.Id, e.Quiz.Title, at.FirstOrDefault()?.Topic.Title,
                        !at.Any(CourseVisibility.IsPublished), ExamGrading.For(e), null, e.ResultsReleased, null, 0, ShownFrom(at), Names(groups)), e.IsOpen, 0, null, groups));
            })
            .Concat(assignments.Select(a =>
            {
                var at = items.Where(i => i.AssignmentId == a.Id).ToList();
                var groups = CourseVisibility.GroupsOf(at);
                return (Index: at.Count == 0 ? int.MaxValue : items.IndexOf(at[0]), Place: new CoursePlace(
                    new GradebookColumn(GradebookColumnKind.Assignment, a.Id, a.Title, at.FirstOrDefault()?.Topic.Title,
                        !at.Any(CourseVisibility.IsPublished), ExamGrading.ForAssignment(a), a.DueOn, true, null, 0, ShownFrom(at), Names(groups)), a.IsOpen, a.MaxPoints, a, groups));
            }));
        return places.OrderBy(p => p.Index).ThenBy(p => p.Place.Column.Kind).ThenBy(p => p.Place.Column.Id).Select(p => p.Place).ToList();
    }

    private static List<string>? Names(IReadOnlyList<CourseGroup>? groups) => groups?.Select(g => g.Name).ToList();

    // The first time one of its places in the course is shown; null when one is shown already
    private static DateTime? ShownFrom(IReadOnlyCollection<CourseItem> items) =>
        items.Any(CourseVisibility.IsPublished) ? null : items.Min(CourseVisibility.ShownFrom);

    // The stored score has the points the teacher gave by hand
    private static async Task<List<CourseWork>> ExamWorksAsync(ApplicationDbContext context, int courseId, string? userId)
    {
        var attempts = await context.QuizAttempts.AsNoTracking()
            .Where(a => a.ExamAssignment!.CourseId == courseId && a.UserId != null && (userId == null || a.UserId == userId))
            .Select(a => new
            {
                a.Id,
                a.UserId,
                a.ExamAssignmentId,
                a.SubmittedOn,
                a.Score,
                a.MaxScore,
                a.LateBySeconds,
                Checking = a.Answers.Any(answer => answer.CodeCheckPending)
            })
            .ToListAsync();
        return attempts.Select(a =>
        {
            var state = a.SubmittedOn == null ? GradebookState.InProgress
                : a.Checking ? GradebookState.Checking
                : GradebookState.Graded;
            var graded = state == GradebookState.Graded;
            return new CourseWork(a.UserId!, GradebookColumnKind.Exam, a.ExamAssignmentId!.Value, a.Id, state,
                graded ? a.Score : null, graded ? a.MaxScore : null, a.LateBySeconds != null, null);
        }).ToList();
    }

    // The last work handed in counts; the first one tells whether it was late, a correction has no deadline
    private static async Task<List<CourseWork>> AssignmentWorksAsync(ApplicationDbContext context, int courseId, string? userId)
    {
        var submissions = await context.AssignmentSubmissions.AsNoTracking()
            .Where(s => s.Assignment.CourseId == courseId && s.Status != SubmissionStatus.Draft && (userId == null || s.UserId == userId))
            .Select(s => new { s.Id, s.UserId, s.AssignmentId, s.Number, s.Status, s.Points, s.LateBySeconds })
            .ToListAsync();
        return submissions.GroupBy(s => (s.UserId, s.AssignmentId)).Select(g =>
        {
            var last = g.MaxBy(s => s.Number)!;
            var state = last.Status switch
            {
                SubmissionStatus.Graded => GradebookState.Graded,
                SubmissionStatus.Returned => GradebookState.Returned,
                _ => GradebookState.Waiting
            };
            return new CourseWork(last.UserId, GradebookColumnKind.Assignment, last.AssignmentId, last.Id, state,
                state == GradebookState.Graded ? last.Points : null, null, g.Any(s => s.LateBySeconds != null), last.Status);
        }).ToList();
    }
}
