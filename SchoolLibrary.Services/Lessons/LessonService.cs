using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Lessons;

public class LessonService : ILessonService
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;
    public const int MaxSearchLength = 100;

    private const string LessonNotFound = "Урокът не е намерен.";
    private const string StepNotFound = "Стъпката не е намерена.";
    private const string NoRights = "Нямате право да променяте този урок.";

    private readonly ApplicationDbContext _context;

    public LessonService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<LessonPath?> GetPathAsync(int lessonId, ResourceViewer viewer)
    {
        var lesson = await _context.Resources
            .AsNoTracking()
            .VisibleTo(viewer)
            .FirstOrDefaultAsync(r => r.Id == lessonId && r.Kind == ResourceKind.Lesson);
        if (lesson == null)
        {
            return null;
        }

        var canEdit = ResourcePermissions.CanEdit(lesson, viewer.UserId, viewer.IsAdministrator);

        var items = await _context.LessonItems
            .AsNoTracking()
            .Where(i => i.LessonId == lessonId)
            .Include(i => i.Resource).ThenInclude(r => r!.File)
            .Include(i => i.Quiz)
            .Include(i => i.ExamAssignment).ThenInclude(e => e!.Quiz)
                        .OrderBy(i => i.Order).ThenBy(i => i.Id)
            .ToListAsync();

        // Decided in SQL: a course's own resource or practice follows its course (members, hidden items)
        var resourceIds = items.Where(i => i.ResourceId != null).Select(i => i.ResourceId!.Value).ToList();
        var visibleResources = (await _context.Resources.VisibleTo(viewer)
            .Where(r => resourceIds.Contains(r.Id)).Select(r => r.Id).ToListAsync()).ToHashSet();
        var quizIds = items.Where(i => i.QuizId != null).Select(i => i.QuizId!.Value).ToList();
        var practisable = (await _context.Quizzes.PractisableBy(viewer)
            .Where(q => quizIds.Contains(q.Id)).Select(q => q.Id).ToListAsync()).ToHashSet();

        var steps = new List<LessonStep>();
        foreach (var item in items)
        {
            var step = ToStep(item, steps.Count + 2, canEdit, visibleResources, practisable);
            if (step != null)
            {
                steps.Add(step);
            }
        }

        var lessonLook = ResourceMedia.For(lesson);
        return new LessonPath(lesson.Id, lesson.Title, lessonLook.Icon, canEdit, steps);
    }

    // A step as the viewer sees it, or null when it is hidden from them. The teacher sees every step.
    private static LessonStep? ToStep(LessonItem item, int number, bool canEdit,
        IReadOnlySet<int> visibleResources, IReadOnlySet<int> practisable)
    {
        if (item.Resource is { } resource)
        {
            if (!visibleResources.Contains(resource.Id))
            {
                return canEdit
                    ? new LessonStep(item.Id, number, LessonStepKind.Resource, resource.Id, "Недостъпен ресурс",
                        "bi-slash-circle", "Недостъпен", item.Note, IsAvailable: false)
                    : null;
            }

            var media = ResourceMedia.For(resource);
            return new LessonStep(item.Id, number, LessonStepKind.Resource, resource.Id, resource.Title,
                media.Icon, media.Label, item.Note,
                // A course's own resource is shown to the course's students whatever its audience
                HiddenFromStudents: resource.CourseId == null && !resource.Audience.HasFlag(ResourceAudience.Students));
        }

        if (item.Quiz is { } quiz)
        {
            var visible = practisable.Contains(quiz.Id);
            if (!visible && !canEdit)
            {
                return null;
            }

            return new LessonStep(item.Id, number, LessonStepKind.Quiz, quiz.Id, quiz.Title,
                LessonStepLooks.QuizIcon, LessonStepLooks.QuizLabel, item.Note, HiddenFromStudents: !visible);
        }

        if (item.ExamAssignment is { } exam)
        {
            // The code is never part of the step: students enter it on the exam page (a course exam has none)
            return new LessonStep(item.Id, number, LessonStepKind.Exam, exam.Id, exam.Quiz.Title,
                LessonStepLooks.ExamIcon, LessonStepLooks.ExamLabel, item.Note,
                IsClosed: !exam.IsOpen, ClassName: exam.SchoolClass?.Name, IsCourseExam: exam.IsCourseExam);
        }

        return null;
    }

    public async Task<ServiceResult<PagedResult<LessonCandidate>>> GetCandidatesAsync(
        int lessonId, ResourceViewer viewer, LessonCandidateSource source, string? search, bool sameSubject, int page, int pageSize = DefaultPageSize)
    {
        var lesson = await LoadLessonAsync(lessonId, viewer, includeCategories: true);
        if (!lesson.Succeeded)
        {
            return ServiceResult<PagedResult<LessonCandidate>>.Failure(lesson.Error, lesson.Message!);
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var term = Normalize(search);
        var userId = viewer.UserId;

        var added = await _context.LessonItems
            .AsNoTracking()
            .Where(i => i.LessonId == lessonId)
            .Select(i => new { i.ResourceId, i.QuizId, i.ExamAssignmentId })
            .ToListAsync();

        int total;
        List<LessonCandidate> items;

        switch (source)
        {
            case LessonCandidateSource.Free:
            case LessonCandidateSource.Uploads:
            {
                var kind = source == LessonCandidateSource.Free ? ResourceKind.External : ResourceKind.Upload;
                // The catalog, and a lesson made in a course also that course's own content (never another course's)
                var courseId = lesson.Value!.CourseId;
                var query = _context.Resources.AsNoTracking().VisibleTo(viewer)
                    .Where(r => r.Kind == kind && (r.CourseId == null || r.CourseId == courseId));
                var subjectIds = lesson.Value!.Categories.Select(c => c.Id).ToList();
                if (sameSubject && subjectIds.Count > 0)
                {
                    query = query.Where(r => r.Categories.Any(c => subjectIds.Contains(c.Id)));
                }

                if (term != null)
                {
                    query = query.Where(r => r.Title.ToLower().Contains(term) || r.Author.ToLower().Contains(term));
                }

                total = await query.CountAsync();
                var resources = await query
                    .Include(r => r.File)
                    .OrderByDescending(r => r.CreatedOn).ThenByDescending(r => r.Id)
                    .Skip((page - 1) * pageSize).Take(pageSize)
                    .ToListAsync();
                var addedIds = added.Where(a => a.ResourceId != null).Select(a => a.ResourceId!.Value).ToHashSet();
                items = resources.Select(r =>
                {
                    var media = ResourceMedia.For(r);
                    var detail = string.IsNullOrWhiteSpace(r.Author) ? media.Label : $"{media.Label} · {r.Author}";
                    return new LessonCandidate(LessonStepKind.Resource, r.Id, r.Title, detail, media.Icon, addedIds.Contains(r.Id));
                }).ToList();
                break;
            }

            case LessonCandidateSource.Quizzes:
            {
                var courseId = lesson.Value!.CourseId;
                var query = _context.Quizzes.AsNoTracking()
                    .Where(q => userId != null && q.Mode == QuizMode.Practice
                        && ((q.CourseId == null && q.OwnerId == userId) || (courseId != null && q.CourseId == courseId)));
                if (term != null)
                {
                    query = query.Where(q => q.Title.ToLower().Contains(term));
                }

                total = await query.CountAsync();
                var quizzes = await query
                    .OrderByDescending(q => q.CreatedOn).ThenByDescending(q => q.Id)
                    .Skip((page - 1) * pageSize).Take(pageSize)
                    .ToListAsync();
                var addedIds = added.Where(a => a.QuizId != null).Select(a => a.QuizId!.Value).ToHashSet();
                items = quizzes.Select(q => new LessonCandidate(LessonStepKind.Quiz, q.Id, q.Title,
                    q.IsPublished ? "Публикувано" : "Непубликувано — учениците няма да го виждат",
                    LessonStepLooks.QuizIcon, addedIds.Contains(q.Id))).ToList();
                break;
            }

            case LessonCandidateSource.Exams:
            {
                var query = _context.ExamAssignments.AsNoTracking()
                    .PlaceableBy(userId, lesson.Value!.CourseId);
                if (term != null)
                {
                    query = query.Matching(term);
                }

                total = await query.CountAsync();
                var exams = await query
                    .Include(e => e.Quiz)
                    .OrderByDescending(e => e.CreatedOn).ThenByDescending(e => e.Id)
                    .Skip((page - 1) * pageSize).Take(pageSize)
                    .ToListAsync();
                var addedIds = added.Where(a => a.ExamAssignmentId != null).Select(a => a.ExamAssignmentId!.Value).ToHashSet();
                items = exams.Select(e => new LessonCandidate(LessonStepKind.Exam, e.Id, e.Quiz.Title,
                    $"{(e.IsCourseExam ? "Изпит в курса" : e.TargetName)} · {(e.IsOpen ? "отворен" : "затворен")}",
                    LessonStepLooks.ExamIcon, addedIds.Contains(e.Id))).ToList();
                break;
            }

            default:
                return ServiceResult<PagedResult<LessonCandidate>>.Failure(ServiceError.Invalid, "Непознат вид съдържание.");
        }

        return ServiceResult<PagedResult<LessonCandidate>>.Success(new PagedResult<LessonCandidate>(items, total, page, pageSize));
    }

    public async Task<ServiceResult<int>> AddAsync(int lessonId, ResourceViewer viewer, IEnumerable<LessonTarget> targets)
    {
        var lesson = await LoadLessonAsync(lessonId, viewer, includeCategories: false);
        if (!lesson.Succeeded)
        {
            return ServiceResult<int>.Failure(lesson.Error, lesson.Message!);
        }

        var wanted = (targets ?? Enumerable.Empty<LessonTarget>()).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете какво да добавите.");
        }

        var existing = await _context.LessonItems.Where(i => i.LessonId == lessonId).ToListAsync();
        var fresh = wanted.Where(t => !existing.Any(i => Points(i, t))).ToList();
        if (fresh.Count == 0)
        {
            return ServiceResult<int>.Success(0);
        }

        if (existing.Count + fresh.Count > LessonItem.MaxPerLesson)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid,
                $"Урокът може да има до {LessonItem.MaxPerLesson} стъпки (сега са {existing.Count}).");
        }

        var userId = viewer.UserId;
        var resourceIds = fresh.Where(t => t.Kind == LessonStepKind.Resource).Select(t => t.Id).ToList();
        var quizIds = fresh.Where(t => t.Kind == LessonStepKind.Quiz).Select(t => t.Id).ToList();
        var examIds = fresh.Where(t => t.Kind == LessonStepKind.Exam).Select(t => t.Id).ToList();

        // Only resources the teacher can see (not lessons, not this lesson), their own practice quizzes and exams;
        // a course's own content only in a lesson of the same course
        var courseId = lesson.Value!.CourseId;
        var allowedResources = await _context.Resources.VisibleTo(viewer)
            .Where(r => resourceIds.Contains(r.Id) && r.Kind != ResourceKind.Lesson && (r.CourseId == null || r.CourseId == courseId))
            .Select(r => r.Id).ToListAsync();
        var allowedQuizzes = await _context.Quizzes
            .Where(q => quizIds.Contains(q.Id) && userId != null && q.Mode == QuizMode.Practice
                && ((q.CourseId == null && q.OwnerId == userId) || (courseId != null && q.CourseId == courseId)))
            .Select(q => q.Id).ToListAsync();
        var allowedExams = await _context.ExamAssignments
            .Where(e => examIds.Contains(e.Id))
            .PlaceableBy(userId, courseId)
            .Select(e => e.Id).ToListAsync();

        if (allowedResources.Count != resourceIds.Count
            || allowedQuizzes.Count != quizIds.Count
            || allowedExams.Count != examIds.Count)
        {
            return ServiceResult<int>.Failure(ServiceError.NotFound, "Част от избраното не е намерено или не може да се добави.");
        }

        var order = existing.Count == 0 ? 0 : existing.Max(i => i.Order);
        foreach (var target in fresh)
        {
            _context.LessonItems.Add(new LessonItem
            {
                LessonId = lessonId,
                Order = ++order,
                ResourceId = target.Kind == LessonStepKind.Resource ? target.Id : null,
                QuizId = target.Kind == LessonStepKind.Quiz ? target.Id : null,
                ExamAssignmentId = target.Kind == LessonStepKind.Exam ? target.Id : null
            });
        }

        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(fresh.Count);
    }

    public async Task<ServiceResult> RemoveAsync(int itemId, ResourceViewer viewer)
    {
        var item = await LoadItemAsync(itemId, viewer);
        if (!item.Succeeded)
        {
            return item;
        }

        _context.LessonItems.Remove(item.Value!);
        var rest = await _context.LessonItems
            .Where(i => i.LessonId == item.Value!.LessonId && i.Id != itemId)
            .OrderBy(i => i.Order).ThenBy(i => i.Id)
            .ToListAsync();
        for (var n = 0; n < rest.Count; n++)
        {
            rest[n].Order = n + 1;
        }

        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> MoveAsync(int itemId, ResourceViewer viewer, int direction)
    {
        var item = await LoadItemAsync(itemId, viewer);
        if (!item.Succeeded)
        {
            return item;
        }

        var all = await _context.LessonItems
            .Where(i => i.LessonId == item.Value!.LessonId)
            .OrderBy(i => i.Order).ThenBy(i => i.Id)
            .ToListAsync();
        var index = all.FindIndex(i => i.Id == itemId);
        var other = index + Math.Sign(direction);
        if (direction == 0 || other < 0 || other >= all.Count)
        {
            return ServiceResult.Success();
        }

        (all[index], all[other]) = (all[other], all[index]);
        for (var n = 0; n < all.Count; n++)
        {
            all[n].Order = n + 1;
        }

        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetNoteAsync(int itemId, ResourceViewer viewer, string? note)
    {
        var item = await LoadItemAsync(itemId, viewer);
        if (!item.Succeeded)
        {
            return item;
        }

        var clean = ReaderText.OneLine(note, LessonItem.MaxNoteLength + 1);
        if (clean.Length > LessonItem.MaxNoteLength)
        {
            return ServiceResult.Failure(ServiceError.Invalid, $"Указанието може да е до {LessonItem.MaxNoteLength} знака.");
        }

        item.Value!.Note = clean.Length == 0 ? null : clean;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    // The lesson, if it exists, is a lesson, and the viewer may edit it
    private async Task<ServiceResult<Resource>> LoadLessonAsync(int lessonId, ResourceViewer viewer, bool includeCategories)
    {
        var query = _context.Resources.AsQueryable();
        if (includeCategories)
        {
            query = query.Include(r => r.Categories);
        }

        var lesson = await query.FirstOrDefaultAsync(r => r.Id == lessonId && r.Kind == ResourceKind.Lesson);
        if (lesson == null)
        {
            return ServiceResult<Resource>.Failure(ServiceError.NotFound, LessonNotFound);
        }

        return ResourcePermissions.CanEdit(lesson, viewer.UserId, viewer.IsAdministrator)
            ? ServiceResult<Resource>.Success(lesson)
            : ServiceResult<Resource>.Failure(ServiceError.Forbidden, NoRights);
    }

    private async Task<ServiceResult<LessonItem>> LoadItemAsync(int itemId, ResourceViewer viewer)
    {
        var item = await _context.LessonItems.Include(i => i.Lesson).FirstOrDefaultAsync(i => i.Id == itemId);
        if (item == null)
        {
            return ServiceResult<LessonItem>.Failure(ServiceError.NotFound, StepNotFound);
        }

        return ResourcePermissions.CanEdit(item.Lesson, viewer.UserId, viewer.IsAdministrator)
            ? ServiceResult<LessonItem>.Success(item)
            : ServiceResult<LessonItem>.Failure(ServiceError.Forbidden, NoRights);
    }

    private static bool Points(LessonItem item, LessonTarget target) => target.Kind switch
    {
        LessonStepKind.Resource => item.ResourceId == target.Id,
        LessonStepKind.Quiz => item.QuizId == target.Id,
        LessonStepKind.Exam => item.ExamAssignmentId == target.Id,
        _ => false
    };

    private static string? Normalize(string? search)
    {
        var term = ReaderText.OneLine(search, MaxSearchLength);
        return term.Length == 0 ? null : term.ToLower();
    }
}
