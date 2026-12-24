using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

public class CourseCompletionService : ICourseCompletionService
{
    private const string ItemNotFound = "Материалът не е намерен в курса.";

    private readonly ApplicationDbContext _context;
    private readonly ICourseService _courses;

    public CourseCompletionService(ApplicationDbContext context, ICourseService courses)
    {
        _context = context;
        _courses = courses;
    }

    public async Task<CourseCompletion?> GetAsync(CourseView course, string? userId)
    {
        if (userId == null || !HasCompletion(course))
        {
            return null;
        }

        var steps = course.Topics.SelectMany(t => t.Items.Where(i => i.IsAvailable).Select(i => new CourseStep(t, i))).ToList();
        var itemIds = steps.Select(s => s.Item.Id).ToList();
        var visits = await _context.CourseItemVisits.AsNoTracking()
            .Where(v => v.UserId == userId && itemIds.Contains(v.ItemId))
            .Select(v => new { v.ItemId, v.LastOpenedOn, v.IsDone })
            .ToListAsync();
        var marked = visits.Where(v => v.IsDone).Select(v => v.ItemId).ToHashSet();
        var solved = await SolvedAsync(steps, userId);
        var exams = await ExamsAsync(steps, userId);
        var assignments = await AssignmentsAsync(steps, userId, course.IsArchived);

        var done = steps.Where(s => s.Item.Kind switch
        {
            CourseItemKind.Resource => marked.Contains(s.Item.Id),
            CourseItemKind.Quiz => solved.Contains(s.Item.TargetId),
            CourseItemKind.Exam => exams.TryGetValue(s.Item.TargetId, out var submitted) && submitted,
            _ => assignments.Done.Contains(s.Item.TargetId)
        }).Select(s => s.Item.Id).ToHashSet();

        var counted = steps.Where(s => !s.Topic.IsAnnouncements && (done.Contains(s.Item.Id) || CanDo(s.Item))).ToList();
        var last = visits.MaxBy(v => v.LastOpenedOn)?.ItemId;
        var place = last == null ? 0 : steps.FindIndex(s => s.Item.Id == last);
        // From the item opened last on; then what was skipped before it
        var next = steps.Skip(place).Concat(steps.Take(place)).FirstOrDefault(s => counted.Contains(s) && !done.Contains(s.Item.Id));
        var now = DateTime.UtcNow;
        var due = counted.Where(s => s.Item.DueOn > now && !done.Contains(s.Item.Id)).MinBy(s => s.Item.DueOn);
        return new CourseCompletion(done, counted, next, due, visits.Count > 0 || done.Count > 0);

        bool CanDo(CourseItemView item) => item.Kind switch
        {
            // An exam begun goes on although it was closed
            CourseItemKind.Exam => item.IsCourseExam && (exams.ContainsKey(item.TargetId) || (!item.IsClosed && !course.IsArchived)),
            CourseItemKind.Assignment => assignments.Open.Contains(item.TargetId),
            _ => true
        };
    }

    public async Task<CourseCompletion?> OpenedAsync(CourseView course, int itemId, string? userId)
    {
        if (userId == null || !HasCompletion(course))
        {
            return null;
        }

        if (course.Topics.SelectMany(t => t.Items).FirstOrDefault(i => i.Id == itemId) is { IsAvailable: true } item)
        {
            await StoreAsync(item, userId, visit => visit.LastOpenedOn = DateTime.UtcNow);
        }

        return await GetAsync(course, userId);
    }

    public async Task<ServiceResult> SetDoneAsync(int courseId, int itemId, bool done, ResourceViewer viewer)
    {
        var course = await _courses.GetAsync(courseId, viewer);
        if (course == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        if (viewer.UserId is not { } userId || !HasCompletion(course))
        {
            return ServiceResult.Failure(ServiceError.Forbidden, "Отметките са за учениците, записани в курса.");
        }

        var item = course.Topics.SelectMany(t => t.Items).FirstOrDefault(i => i.Id == itemId);
        if (item is not { IsAvailable: true, Kind: CourseItemKind.Resource })
        {
            return ServiceResult.Failure(ServiceError.NotFound, ItemNotFound);
        }

        await StoreAsync(item, userId, visit => visit.IsDone = done);
        return ServiceResult.Success();
    }

    private static bool HasCompletion(CourseView course) =>
        course is { Role: CourseViewerRole.Student, IsPreview: false, ContentVisible: true };

    private async Task StoreAsync(CourseItemView item, string userId, Action<CourseItemVisit> change)
    {
        var visit = await _context.CourseItemVisits.FirstOrDefaultAsync(v => v.ItemId == item.Id && v.UserId == userId);
        if (visit == null)
        {
            visit = new CourseItemVisit
            {
                ItemId = item.Id, UserId = userId, LastOpenedOn = DateTime.UtcNow, IsDone = item.Kind == CourseItemKind.Resource
            };
            _context.CourseItemVisits.Add(visit);
        }

        change(visit);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // The same page opened twice at once, or the item removed meanwhile: the page itself is what matters
            _context.Entry(visit).State = EntityState.Detached;
        }
    }

    // The practices handed in at least once
    private async Task<HashSet<int>> SolvedAsync(List<CourseStep> steps, string userId)
    {
        var ids = TargetsOf(steps, CourseItemKind.Quiz);
        return ids.Count == 0
            ? []
            : (await _context.PracticeSessions.AsNoTracking()
                .Where(s => s.UserId == userId && s.SubmittedOn != null && ids.Contains(s.QuizId))
                .Select(s => s.QuizId).Distinct().ToListAsync()).ToHashSet();
    }

    // The exams begun, and whether they are handed in
    private async Task<Dictionary<int, bool>> ExamsAsync(List<CourseStep> steps, string userId)
    {
        var ids = TargetsOf(steps, CourseItemKind.Exam);
        return ids.Count == 0
            ? []
            : (await _context.QuizAttempts.AsNoTracking()
                .Where(a => a.UserId == userId && a.ExamAssignmentId != null && ids.Contains(a.ExamAssignmentId.Value))
                .Select(a => new { Id = a.ExamAssignmentId!.Value, IsSubmitted = a.SubmittedOn != null }).ToListAsync())
            .GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.Any(a => a.IsSubmitted));
    }

    // The assignments handed in (a returned one waits for its correction) and those that still take work
    private async Task<(HashSet<int> Done, HashSet<int> Open)> AssignmentsAsync(List<CourseStep> steps, string userId, bool isArchived)
    {
        var ids = TargetsOf(steps, CourseItemKind.Assignment);
        if (ids.Count == 0)
        {
            return ([], []);
        }

        var last = (await _context.AssignmentSubmissions.AsNoTracking()
                .Where(s => s.UserId == userId && ids.Contains(s.AssignmentId) && s.Status != SubmissionStatus.Draft)
                .Select(s => new { s.AssignmentId, s.Number, s.Status }).ToListAsync())
            .GroupBy(s => s.AssignmentId).ToDictionary(g => g.Key, g => g.MaxBy(s => s.Number)!.Status);
        var rules = await _context.Assignments.AsNoTracking().Where(a => ids.Contains(a.Id))
            .Select(a => new Assignment { Id = a.Id, IsOpen = a.IsOpen, DueOn = a.DueOn, AllowLate = a.AllowLate }).ToListAsync();
        var now = DateTime.UtcNow;
        return (
            last.Where(s => s.Value is SubmissionStatus.Submitted or SubmissionStatus.Graded).Select(s => s.Key).ToHashSet(),
            rules.Where(a => AssignmentAccess.Refusal(a, isArchived, last.TryGetValue(a.Id, out var status) ? status : null, now) == null)
                .Select(a => a.Id).ToHashSet());
    }

    private static List<int> TargetsOf(List<CourseStep> steps, CourseItemKind kind) =>
        steps.Where(s => s.Item.Kind == kind).Select(s => s.Item.TargetId).Distinct().ToList();
}
