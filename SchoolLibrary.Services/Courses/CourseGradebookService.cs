using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

public class CourseGradebookService : ICourseGradebookService
{
    private const string TeachersOnly = "Дневникът се вижда само от учителите на курса.";
    private static readonly StringComparer BulgarianNames = StringComparer.Create(new CultureInfo("bg-BG"), true);

    private readonly ApplicationDbContext _context;

    public CourseGradebookService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ServiceResult<CourseGradebook>> GetAsync(int courseId, ResourceViewer viewer)
    {
        var course = await _context.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == courseId);
        var role = course == null ? CourseViewerRole.None : await CourseChecks.RoleAsync(_context, course, viewer);
        if (!CourseRights.CanSeeCourse(role))
        {
            return ServiceResult<CourseGradebook>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        if (!CourseRights.SeesMembers(role))
        {
            return ServiceResult<CourseGradebook>.Failure(ServiceError.Forbidden, TeachersOnly);
        }

        // Every query below returns flat rows: nothing multiplies with the number of questions or texts
        var columns = await ColumnsAsync(courseId);
        var works = (await ExamWorksAsync(courseId)).Concat(await AssignmentWorksAsync(courseId)).ToList();
        var members = await _context.CourseMembers.AsNoTracking()
            .Where(m => m.CourseId == courseId && m.Role == CourseRole.Student && m.Status == CourseMemberStatus.Active)
            .Select(m => new Student(m.UserId, m.User.FirstName + " " + m.User.LastName))
            .ToListAsync();
        var memberIds = members.Select(m => m.UserId).ToHashSet();
        var leftIds = works.Where(w => w.State != GradebookState.InProgress && !memberIds.Contains(w.UserId))
            .Select(w => w.UserId).Distinct().ToList();
        var left = await _context.Users.AsNoTracking()
            .Where(u => leftIds.Contains(u.Id))
            .Select(u => new Student(u.Id, u.FirstName + " " + u.LastName))
            .ToListAsync();

        var now = DateTime.UtcNow;
        var held = works.Where(w => w.Kind == GradebookColumnKind.Exam && w.State != GradebookState.InProgress)
            .Select(w => w.ColumnId).ToHashSet();
        var byPlace = works.ToDictionary(w => (w.UserId, w.Kind, w.ColumnId));
        var rows = ByName(members).Select(s => Row(s, true)).Concat(ByName(left).Select(s => Row(s, false))).ToList();

        var results = columns.Select((c, index) =>
        {
            var cells = rows.Where(r => r.IsMember).Select(r => r.Cells[index]);
            return c.Column with
            {
                Average = Average(cells),
                Waiting = rows.Count(r => r.Cells[index].State == GradebookState.Waiting)
            };
        }).ToList();
        return ServiceResult<CourseGradebook>.Success(new CourseGradebook(course!, results, rows));

        GradebookRow Row(Student student, bool isMember)
        {
            var cells = columns.Select(c => Cell(c, byPlace.GetValueOrDefault((student.UserId, c.Column.Kind, c.Column.Id)))).ToList();
            return new GradebookRow(student.UserId, student.Name, isMember, cells, Average(cells));
        }

        GradebookCell Cell(Place place, Work? work)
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
    }

    // ---------- Helpers ----------

    private sealed record Student(string UserId, string Name);

    private sealed record Place(GradebookColumn Column, bool IsOpen, decimal MaxPoints);

    // MaxPoints only for an exam attempt: each one has its own questions
    private sealed record Work(string UserId, GradebookColumnKind Kind, int ColumnId, int Id, GradebookState State,
        decimal? Points, decimal? MaxPoints, bool IsLate);

    private static IEnumerable<Student> ByName(IEnumerable<Student> students) =>
        students.OrderBy(s => s.Name, BulgarianNames).ThenBy(s => s.UserId, StringComparer.Ordinal);

    private static decimal? Average(IEnumerable<GradebookCell> cells)
    {
        var marks = cells.Where(c => c.Mark != null).Select(c => c.Mark!.Value).ToList();
        return marks.Count == 0 ? null : Math.Round(marks.Average(), 2, MidpointRounding.AwayFromZero);
    }

    // In the order of the course; what is in no topic comes last
    private async Task<List<Place>> ColumnsAsync(int courseId)
    {
        var items = await _context.CourseItems.AsNoTracking()
            .Where(i => i.Topic.CourseId == courseId && (i.ExamAssignmentId != null || i.AssignmentId != null))
            .OrderByDescending(i => i.Topic.IsAnnouncements).ThenBy(i => i.Topic.Order).ThenBy(i => i.Order).ThenBy(i => i.Id)
            .Select(i => new { i.ExamAssignmentId, i.AssignmentId, i.Topic.Title, IsHidden = i.IsHidden || i.Topic.IsHidden })
            .ToListAsync();
        var exams = await _context.ExamAssignments.AsNoTracking()
            .Where(e => e.CourseId == courseId)
            .Include(e => e.Quiz)
            .ToListAsync();
        var assignments = await _context.Assignments.AsNoTracking()
            .Where(a => a.CourseId == courseId)
            .ToListAsync();

        var places = exams.Select(e =>
            {
                var at = items.Where(i => i.ExamAssignmentId == e.Id).ToList();
                return (Index: at.Count == 0 ? int.MaxValue : items.IndexOf(at[0]), Place: new Place(
                    new GradebookColumn(GradebookColumnKind.Exam, e.Id, e.Quiz.Title, at.FirstOrDefault()?.Title,
                        at.All(i => i.IsHidden), ExamGrading.For(e), null, e.ResultsReleased, null, 0), e.IsOpen, 0));
            })
            .Concat(assignments.Select(a =>
            {
                var at = items.Where(i => i.AssignmentId == a.Id).ToList();
                return (Index: at.Count == 0 ? int.MaxValue : items.IndexOf(at[0]), Place: new Place(
                    new GradebookColumn(GradebookColumnKind.Assignment, a.Id, a.Title, at.FirstOrDefault()?.Title,
                        at.All(i => i.IsHidden), ExamGrading.ForAssignment(a), a.DueOn, true, null, 0), a.IsOpen, a.MaxPoints));
            }));
        return places.OrderBy(p => p.Index).ThenBy(p => p.Place.Column.Kind).ThenBy(p => p.Place.Column.Id).Select(p => p.Place).ToList();
    }

    // The stored score has the points the teacher gave by hand
    private async Task<List<Work>> ExamWorksAsync(int courseId)
    {
        var attempts = await _context.QuizAttempts.AsNoTracking()
            .Where(a => a.ExamAssignment!.CourseId == courseId && a.UserId != null)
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
            return new Work(a.UserId!, GradebookColumnKind.Exam, a.ExamAssignmentId!.Value, a.Id, state,
                graded ? a.Score : null, graded ? a.MaxScore : null, a.LateBySeconds != null);
        }).ToList();
    }

    // The last work handed in counts; the first one tells whether it was late, a correction has no deadline
    private async Task<List<Work>> AssignmentWorksAsync(int courseId)
    {
        var submissions = await _context.AssignmentSubmissions.AsNoTracking()
            .Where(s => s.Assignment.CourseId == courseId && s.Status != SubmissionStatus.Draft)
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
            return new Work(last.UserId, GradebookColumnKind.Assignment, last.AssignmentId, last.Id, state,
                state == GradebookState.Graded ? last.Points : null, null, g.Any(s => s.LateBySeconds != null));
        }).ToList();
    }
}
