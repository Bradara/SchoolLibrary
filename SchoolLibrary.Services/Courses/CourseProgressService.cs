using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

public class CourseProgressService : ICourseProgressService
{
    private const string StudentsOnly = "Страницата е за учениците, записани в курса.";

    private readonly ApplicationDbContext _context;
    private readonly ICourseService _courses;
    private readonly IPracticeService _practice;

    public CourseProgressService(ApplicationDbContext context, ICourseService courses, IPracticeService practice)
    {
        _context = context;
        _courses = courses;
        _practice = practice;
    }

    public async Task<ServiceResult<CourseProgress>> GetAsync(int courseId, ResourceViewer viewer)
    {
        var course = await _courses.GetAsync(courseId, viewer);
        if (course == null)
        {
            return ServiceResult<CourseProgress>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        if (course.Role != CourseViewerRole.Student || viewer.UserId is not { } userId)
        {
            return ServiceResult<CourseProgress>.Failure(ServiceError.Forbidden, StudentsOnly);
        }

        // The course as this student sees it: a hidden topic or item is in it only through the student's own work
        var items = course.Topics.SelectMany(t => t.Items.Where(i => i.IsAvailable).Select(i => (Topic: t, Item: i))).ToList();
        var works = await WorksAsync(course, userId, items);

        var practices = items.Where(i => i.Item.Kind == CourseItemKind.Quiz).DistinctBy(i => i.Item.TargetId).ToList();
        var progress = await _practice.GetProgressAsync(userId, practices.Select(p => p.Item.TargetId).ToList());
        return ServiceResult<CourseProgress>.Success(new CourseProgress(course, works,
            practices.Select(p => new CourseProgressPractice(p.Item.TargetId, p.Item.Id, p.Item.Title, p.Topic.Title,
                progress.GetValueOrDefault(p.Item.TargetId) is { IsEmpty: false } own ? own : null)).ToList(),
            GradebookRow.AverageOf(works.Select(w => w.Cell))));
    }

    private async Task<List<CourseProgressWork>> WorksAsync(CourseView course, string userId,
        IReadOnlyList<(CourseTopicView Topic, CourseItemView Item)> items)
    {
        var places = await CourseWorks.PlacesAsync(_context, course.Id);
        var own = (await CourseWorks.WorksAsync(_context, course.Id, userId)).ToDictionary(w => (w.Kind, w.ColumnId));
        var held = await CourseWorks.HeldExamIdsAsync(_context, course.Id);
        var drafts = (await _context.AssignmentSubmissions.AsNoTracking()
            .Where(s => s.Assignment.CourseId == course.Id && s.UserId == userId && s.Status == SubmissionStatus.Draft)
            .Select(s => s.AssignmentId)
            .ToListAsync()).ToHashSet();
        var now = DateTime.UtcNow;

        var result = new List<CourseProgressWork>();
        foreach (var place in places)
        {
            var column = place.Column;
            var isExam = column.Kind == GradebookColumnKind.Exam;
            var itemKind = isExam ? CourseItemKind.Exam : CourseItemKind.Assignment;
            var (topic, item) = items.FirstOrDefault(i => i.Item.Kind == itemKind && i.Item.TargetId == column.Id);
            var work = own.GetValueOrDefault((column.Kind, column.Id));
            if (item == null && work == null)
            {
                continue;
            }

            var cell = CourseWorks.Cell(place, work, held, now);
            var awaitsRelease = isExam && !column.ResultsReleased && work != null && cell.State != GradebookState.InProgress;
            if (awaitsRelease)
            {
                cell = new GradebookCell(GradebookState.Waiting, cell.WorkId);
            }

            // An unfinished exam goes on although it was closed; a new one needs an open exam that is not hidden
            var canDo = place.Assignment is { } assignment
                ? work?.Status != SubmissionStatus.Submitted
                  && AssignmentAccess.Refusal(assignment, course.IsArchived, work?.Status, now) == null
                : cell.State == GradebookState.InProgress || (work == null && place.IsOpen && !course.IsArchived);
            // The topic is the one the student sees; the column may be in a hidden one too
            result.Add(new CourseProgressWork(column with { TopicTitle = topic?.Title, IsHidden = false, ShownFrom = null, Groups = null }, item?.Id,
                cell, awaitsRelease, !isExam && drafts.Contains(column.Id), canDo));
        }

        return result;
    }
}
