using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Assignments;

public class ReviewService : IReviewService
{
    private const string AssignmentNotFound = "Заданието не е намерено.";
    private const string WorkNotFound = "Няма предадено решение от този ученик.";
    private const string NoRights = "Решенията се оценяват от учителите на курса.";
    private const string Replaced = "Ученикът е предал ново решение междувременно. Прегледайте го, преди да запишете.";
    private static readonly StringComparer BulgarianNames = StringComparer.Create(new CultureInfo("bg-BG"), true);

    private readonly ApplicationDbContext _context;

    public ReviewService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ServiceResult<IReadOnlyList<StudentWorkRow>>> GetStudentsAsync(int assignmentId, ResourceViewer viewer)
    {
        var loaded = await LoadAsync(assignmentId, viewer);
        return loaded.Succeeded
            ? ServiceResult<IReadOnlyList<StudentWorkRow>>.Success(await RowsAsync(loaded.Value!.Assignment))
            : ServiceResult<IReadOnlyList<StudentWorkRow>>.Failure(loaded.Error, loaded.Message!);
    }

    public async Task<IReadOnlyDictionary<int, int>> GetWaitingAsync(IReadOnlyCollection<int> assignmentIds)
    {
        if (assignmentIds.Count == 0)
        {
            return new Dictionary<int, int>();
        }

        // Work that waits is always the student's last: a new one is handed in only instead of it or after its return
        return await _context.AssignmentSubmissions
            .Where(s => assignmentIds.Contains(s.AssignmentId) && s.Status == SubmissionStatus.Submitted)
            .GroupBy(s => s.AssignmentId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count);
    }

    public async Task<ServiceResult<ReviewView>> GetAsync(int assignmentId, string studentUserId, ResourceViewer viewer)
    {
        var loaded = await LoadAsync(assignmentId, viewer);
        if (!loaded.Succeeded)
        {
            return ServiceResult<ReviewView>.Failure(loaded.Error, loaded.Message!);
        }

        var (assignment, canReview) = loaded.Value!;
        var work = await HandedIn(assignmentId).AsNoTracking()
            .Where(s => s.UserId == studentUserId)
            .Include(s => s.Files.OrderBy(f => f.Order).ThenBy(f => f.Id))
            .OrderBy(s => s.Number)
            .ToListAsync();
        if (work.Count == 0)
        {
            return ServiceResult<ReviewView>.Failure(ServiceError.NotFound, WorkNotFound);
        }

        // The next one in the order of the list, from this student on and then from its beginning
        var rows = await RowsAsync(assignment);
        var index = rows.FindIndex(r => r.UserId == studentUserId);
        var next = rows.Skip(index + 1).Concat(rows.Take(index)).FirstOrDefault(IsWaiting);
        return ServiceResult<ReviewView>.Success(new ReviewView(
            assignment, studentUserId, rows[index].StudentName, work, canReview, next?.UserId, rows.Count(IsWaiting)));
    }

    public async Task<ServiceResult> GradeAsync(
        int assignmentId, string studentUserId, int submissionId, decimal? points, string? comment, ResourceViewer viewer)
    {
        return await ReviewAsync(assignmentId, studentUserId, submissionId, comment, viewer, (assignment, work, _) =>
        {
            if (points is not { } given)
            {
                return "Въведете точките.";
            }

            if (given < 0 || given > assignment.MaxPoints)
            {
                return $"Точките трябва да са от 0 до {assignment.MaxPoints}.";
            }

            work.Status = SubmissionStatus.Graded;
            work.Points = Math.Round(given, 2, MidpointRounding.AwayFromZero);
            return null;
        });
    }

    public async Task<ServiceResult> ReturnAsync(
        int assignmentId, string studentUserId, int submissionId, string? comment, ResourceViewer viewer)
    {
        return await ReviewAsync(assignmentId, studentUserId, submissionId, comment, viewer, (_, work, cleaned) =>
        {
            if (cleaned == null)
            {
                return "Напишете в коментара какво да се поправи.";
            }

            work.Status = SubmissionStatus.Returned;
            work.Points = null;
            return null;
        });
    }

    // ---------- Helpers ----------

    private sealed record Loaded(Assignment Assignment, bool CanReview);

    private static bool IsWaiting(StudentWorkRow row) => row.Last?.Status == SubmissionStatus.Submitted;

    private IQueryable<AssignmentSubmission> HandedIn(int assignmentId) =>
        _context.AssignmentSubmissions.Where(s => s.AssignmentId == assignmentId && s.Status != SubmissionStatus.Draft);

    private async Task<ServiceResult<Loaded>> LoadAsync(int assignmentId, ResourceViewer viewer)
    {
        var assignment = await _context.Assignments.AsNoTracking()
            .Include(a => a.Course)
            .Include(a => a.Files.OrderBy(f => f.Id))
            .FirstOrDefaultAsync(a => a.Id == assignmentId);
        var role = assignment == null ? CourseViewerRole.None : await CourseChecks.RoleAsync(_context, assignment.Course, viewer);
        return CourseRights.SeesHidden(role)
            ? ServiceResult<Loaded>.Success(new Loaded(assignment!, CourseRights.CanEditContent(assignment!.Course, role)))
            : ServiceResult<Loaded>.Failure(ServiceError.NotFound, AssignmentNotFound);
    }

    private async Task<List<StudentWorkRow>> RowsAsync(Assignment assignment)
    {
        var students = await _context.CourseMembers.AsNoTracking()
            .Where(m => m.CourseId == assignment.CourseId && m.Role == CourseRole.Student && m.Status == CourseMemberStatus.Active)
            .Select(m => new { m.UserId, m.User.FirstName, m.User.LastName, m.GroupId })
            .ToListAsync();
        var groups = CourseVisibility.GroupsOf(await _context.CourseItems.AsNoTracking()
            .Where(i => i.AssignmentId == assignment.Id).Include(i => i.Topic).ToListAsync());
        var work = await HandedIn(assignment.Id).AsNoTracking()
            .Select(s => new
            {
                s.User.FirstName,
                s.User.LastName,
                Work = new AssignmentSubmission
                {
                    Id = s.Id,
                    AssignmentId = s.AssignmentId,
                    UserId = s.UserId,
                    Number = s.Number,
                    Status = s.Status,
                    SubmittedOn = s.SubmittedOn,
                    LateBySeconds = s.LateBySeconds,
                    Points = s.Points
                }
            })
            .ToListAsync();
        var last = work.GroupBy(s => s.Work.UserId).ToDictionary(g => g.Key, g => g.MaxBy(s => s.Work.Number)!);
        var members = students.Select(s => s.UserId).ToHashSet();
        // Whoever it is not for has nothing to hand in; work from before the groups were changed stays in the list
        return students
            .Where(s => last.ContainsKey(s.UserId) || CourseVisibility.Includes(groups, s.GroupId))
            .Select(s => new StudentWorkRow(s.UserId, $"{s.FirstName} {s.LastName}", true, last.GetValueOrDefault(s.UserId)?.Work))
            .Concat(last.Values.Where(s => !members.Contains(s.Work.UserId))
                .Select(s => new StudentWorkRow(s.Work.UserId, $"{s.FirstName} {s.LastName}", false, s.Work)))
            .OrderBy(r => r.StudentName, BulgarianNames)
            .ThenBy(r => r.UserId, StringComparer.Ordinal)
            .ToList();
    }

    // apply changes the work and returns null, or says what is wrong with the input
    private async Task<ServiceResult> ReviewAsync(int assignmentId, string studentUserId, int submissionId, string? comment,
        ResourceViewer viewer, Func<Assignment, AssignmentSubmission, string?, string?> apply)
    {
        var loaded = await LoadAsync(assignmentId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var (assignment, canReview) = loaded.Value!;
        if (!canReview)
        {
            return assignment.Course.ArchivedOn != null
                ? ServiceResult.Failure(ServiceError.Conflict, CourseChecks.Archived)
                : ServiceResult.Failure(ServiceError.Forbidden, NoRights);
        }

        var last = await HandedIn(assignmentId)
            .Where(s => s.UserId == studentUserId)
            .OrderByDescending(s => s.Number)
            .FirstOrDefaultAsync();
        if (last == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, WorkNotFound);
        }

        if (last.Id != submissionId)
        {
            return ServiceResult.Failure(ServiceError.Conflict, Replaced);
        }

        var cleaned = string.IsNullOrWhiteSpace(comment) ? null : comment.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (cleaned?.Length > AssignmentSubmission.MaxCommentLength)
        {
            return ServiceResult.Failure(ServiceError.Invalid, $"Коментарът може да е до {AssignmentSubmission.MaxCommentLength} знака.");
        }

        if (apply(assignment, last, cleaned) is { } error)
        {
            return ServiceResult.Failure(ServiceError.Invalid, error);
        }

        last.Comment = cleaned;
        last.ReviewedOn = DateTime.UtcNow;
        last.ReviewedById = viewer.UserId;
        try
        {
            await _context.SaveChangesAsync();
            return ServiceResult.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Replaced by the student, or reviewed by another teacher, at this very moment
            _context.ChangeTracker.Clear();
            return ServiceResult.Failure(ServiceError.Conflict, "Решението беше променено междувременно. Прегледайте го, преди да запишете.");
        }
    }
}
