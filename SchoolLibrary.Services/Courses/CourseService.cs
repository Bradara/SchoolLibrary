using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// Courses, topics and items. A course the viewer may not see is reported as not found, so its existence is
/// not revealed; one they see but may not change is forbidden; an archived course refuses every change.
/// </summary>
public class CourseService : ICourseService
{
    public const int MaxTopics = 100;

    /// <summary>The message of a course the viewer may not see (also for one that does not exist).</summary>
    public const string CourseNotFound = CourseChecks.CourseNotFound;
    private const string TopicNotFound = "Темата не е намерена.";
    private const string ItemNotFound = "Елементът не е намерен.";

    private readonly ApplicationDbContext _context;

    private readonly IFileStorage? _storage;

    public CourseService(ApplicationDbContext context, IFileStorage? storage = null)
    {
        _context = context;
        _storage = storage;
    }

    // ---------- Reading ----------

    /// <summary>
    /// The viewer of a preview "as a student": signed in, with a student's audience and no resources of their own,
    /// so a catalog resource shows only when a student would see it.
    /// </summary>
    public static readonly ResourceViewer PreviewStudent =
        new("preview:student", ResourceAudience.Guests | ResourceAudience.Students, false);

    public const int CandidatePageSize = 10;

    public async Task<CourseView?> GetAsync(int courseId, ResourceViewer viewer, CoursePreview? preview = null)
    {
        var course = await _context.Courses
            .AsNoTracking()
            .Include(c => c.Owner)
            .Include(c => c.License)
            .Include(c => c.BasedOnCourse)
            .Include(c => c.BasedOnOwner)
            .Include(c => c.Categories)
            .Include(c => c.GradeLevels)
            .FirstOrDefaultAsync(c => c.Id == courseId);
        if (course == null)
        {
            return null;
        }

        var role = CourseRights.RoleOf(course, viewer, await MembershipAsync(courseId, viewer.UserId));
        if (!CourseRights.CanSeeCourse(role))
        {
            return null;
        }

        var realRole = role;
        var groups = CourseRights.SeesHidden(role) ? await GroupsAsync(courseId) : Array.Empty<CourseGroupView>();
        var isPreview = preview != null && CourseRights.SeesHidden(role);
        var previewGroup = isPreview ? groups.FirstOrDefault(g => g.Id == preview!.GroupId) : null;
        var itemViewer = viewer;
        if (isPreview)
        {
            role = CourseViewerRole.Student;
            itemViewer = PreviewStudent;
        }

        var contentVisible = CourseRights.CanSeeContent(course, role);
        var (topics, locked) = contentVisible ? await LoadTopicsAsync(course, itemViewer, role,
            isPreview ? previewGroup?.Id : await CourseChecks.GroupIdAsync(_context, courseId, viewer.UserId)) : ([], []);
        var pending = CourseRights.ManagesStudents(realRole) && !isPreview
            ? await _context.CourseMembers.CountAsync(m => m.CourseId == courseId && m.Status == CourseMemberStatus.Pending)
            : 0;

        return new CourseView(
            course.Id,
            course.Title,
            course.Description,
            course.Access,
            role,
            course.Owner?.FullName,
            course.License?.Name,
            course.Categories.Select(c => c.Name).OrderBy(n => n, StringComparer.Create(BulgarianCulture, false)).ToList(),
            course.GradeLevels.OrderBy(g => g.Number).Select(g => g.Name).ToList(),
            course.ArchivedOn != null,
            course.IsHiddenByAdmin,
            contentVisible,
            CourseRights.CanEditContent(course, role),
            CourseRights.CanEditSettings(course, role),
            CourseRights.CanManage(role),
            CourseRights.CanJoinFreely(course, role),
            topics,
            isPreview,
            pending,
            await OriginAsync(course, viewer),
            !isPreview && CourseRights.CanCopy(course, role, viewer),
            groups,
            previewGroup,
            course.Categories.OrderBy(c => c.Name, StringComparer.Create(BulgarianCulture, false)).FirstOrDefault()?.Color)
        {
            LockedTopics = locked
        };
    }

    private async Task<IReadOnlyList<CourseGroupView>> GroupsAsync(int courseId) =>
        (await _context.CourseGroups.AsNoTracking()
            .Where(g => g.CourseId == courseId)
            .Select(g => new CourseGroupView(g.Id, g.Name, g.Members.Count))
            .ToListAsync())
        .OrderBy(g => g.Name, StringComparer.Create(BulgarianCulture, true)).ToList();

    private static IReadOnlyList<CourseGroupView> GroupsView(IEnumerable<CourseGroup> groups) =>
        groups.OrderBy(g => g.Name, StringComparer.Create(BulgarianCulture, true)).Select(g => new CourseGroupView(g.Id, g.Name)).ToList();

    private async Task<CourseOrigin?> OriginAsync(Course course, ResourceViewer viewer)
    {
        if (course.BasedOnTitle == null)
        {
            return null;
        }

        // The original may have become private since: then its name is shown without a link
        var opens = course.BasedOnCourse != null
            && CourseRights.CanSeeCourse(await CourseChecks.RoleAsync(_context, course.BasedOnCourse, viewer));
        return new CourseOrigin(course.BasedOnTitle, course.BasedOnOwner?.FullName, opens ? course.BasedOnCourseId : null);
    }

    private static readonly System.Globalization.CultureInfo BulgarianCulture = new("bg-BG");

    // The topics as the viewer sees them and, for a student, those of which only the name is shown
    private async Task<(IReadOnlyList<CourseTopicView> Topics, IReadOnlyList<CourseTopicView> Locked)> LoadTopicsAsync(
        Course course, ResourceViewer viewer, CourseViewerRole role, int? groupId)
    {
        var seesHidden = CourseRights.SeesHidden(role);
        var query = _context.CourseTopics.AsNoTracking().Where(t => t.CourseId == course.Id);
        var topics = await (seesHidden ? query : query.Where(CourseVisibility.PublishedTopic()))
            .Include(t => t.Items).ThenInclude(i => i.Resource).ThenInclude(r => r!.File)
            .Include(t => t.Items).ThenInclude(i => i.Quiz)
            .Include(t => t.Items).ThenInclude(i => i.ExamAssignment).ThenInclude(e => e!.Quiz)
            .Include(t => t.Items).ThenInclude(i => i.ExamAssignment).ThenInclude(e => e!.SchoolClass)
            .Include(t => t.Items).ThenInclude(i => i.Assignment)
            .OrderByDescending(t => t.IsAnnouncements).ThenBy(t => t.Order).ThenBy(t => t.Id)
            .ToListAsync();

        // Without the items: what is locked is not even read
        var waiting = seesHidden ? [] : await query.Where(CourseVisibility.LockedTopic()).ToListAsync();

        var result = new List<CourseTopicView>(topics.Count);
        var locked = new List<CourseTopicView>();
        var number = 0;
        foreach (var topic in topics.Where(t => seesHidden || CourseVisibility.IsShown(t, groupId))
                     .Concat(waiting.Where(t => CourseVisibility.IsLocked(t, groupId)))
                     .OrderByDescending(t => t.IsAnnouncements).ThenBy(t => t.Order).ThenBy(t => t.Id))
        {
            if (!seesHidden && CourseVisibility.IsLocked(topic))
            {
                locked.Add(new CourseTopicView(topic.Id, ++number, topic.Title, null, false, [],
                    ShownFrom: CourseVisibility.Upcoming(topic.VisibleFrom)) { IsLocked = true });
                continue;
            }

            var items = topic.Items
                .OrderBy(i => i.Order).ThenBy(i => i.Id)
                .Select(i => ToItem(i, course, viewer, role, groupId) is { } view
                    ? view with
                    {
                        ShownFrom = CourseVisibility.Upcoming(i.VisibleFrom),
                        Groups = seesHidden ? GroupsView(i.Groups) : [],
                        IsForNobody = seesHidden && CourseVisibility.GroupsOf(i) is { Count: 0 }
                    }
                    : null)
                .OfType<CourseItemView>()
                .ToList();
            result.Add(new CourseTopicView(topic.Id, topic.IsAnnouncements ? 0 : ++number, topic.Title, topic.Summary,
                topic.IsHidden, items, topic.IsAnnouncements, CourseVisibility.Upcoming(topic.VisibleFrom),
                seesHidden ? GroupsView(topic.Groups) : null) { IsLocked = seesHidden && CourseVisibility.IsLocked(topic) });
        }

        return (result, locked);
    }

    // An item as the viewer sees it, or null when it is not for them. The course's teachers see every item,
    // with the reason students may miss it.
    private static CourseItemView? ToItem(
        CourseItem item, Course course, ResourceViewer viewer, CourseViewerRole role, int? groupId)
    {
        var seesHidden = CourseRights.SeesHidden(role);
        if (!seesHidden && !CourseVisibility.IsShown(item, groupId))
        {
            return null;
        }

        if (item.Resource is { } resource)
        {
            var own = resource.CourseId == course.Id;
            var otherCourse = resource.CourseId != null && !own;
            if (otherCourse || (!own && !ResourceVisibility.CanView(resource, viewer)))
            {
                return seesHidden ? Unavailable(item, CourseItemKind.Resource, resource.Id) : null;
            }

            var media = ResourceMedia.For(resource);
            return new CourseItemView(item.Id, CourseItemKind.Resource, resource.Id, resource.Title, media.Icon, media.Label,
                item.Note, item.IsHidden,
                NotForStudents: !own && !resource.Audience.HasFlag(ResourceAudience.Students),
                FromCatalog: !own, Media: media.Type, CoverVersion: ResourceCovers.VersionOf(resource),
                PictureCredit: resource.PictureCredit);
        }

        if (item.Quiz is { } quiz)
        {
            if (quiz.CourseId != null && quiz.CourseId != course.Id)
            {
                return seesHidden ? Unavailable(item, CourseItemKind.Quiz, quiz.Id) : null;
            }

            var visible = quiz.Mode == QuizMode.Practice && quiz.IsPublished;
            if (!visible && !seesHidden)
            {
                return null;
            }

            return new CourseItemView(item.Id, CourseItemKind.Quiz, quiz.Id, quiz.Title,
                LessonStepLooks.QuizIcon, LessonStepLooks.QuizLabel, item.Note, item.IsHidden,
                NotForStudents: !visible, FromCatalog: quiz.CourseId == null);
        }

        if (item.ExamAssignment is { } exam)
        {
            // Exams are for the members: guests and visitors of a public course do not see them
            if (!seesHidden && role != CourseViewerRole.Student)
            {
                return null;
            }

            // Another course's exam is never shown here (it could only have been added before it moved)
            if (exam.CourseId != null && exam.CourseId != course.Id)
            {
                return seesHidden ? Unavailable(item, CourseItemKind.Exam, exam.Id) : null;
            }

            return new CourseItemView(item.Id, CourseItemKind.Exam, exam.Id, exam.Quiz.Title,
                LessonStepLooks.ExamIcon, LessonStepLooks.ExamLabel, item.Note, item.IsHidden,
                IsClosed: !exam.IsOpen, ClassName: exam.SchoolClass?.Name, IsCourseExam: exam.IsCourseExam);
        }

        if (item.Assignment is { } assignment)
        {
            // For the members, like exams
            return seesHidden || role == CourseViewerRole.Student
                ? new CourseItemView(item.Id, CourseItemKind.Assignment, assignment.Id, assignment.Title,
                    AssignmentLooks.Icon, AssignmentLooks.Label, item.Note, item.IsHidden,
                    IsClosed: !assignment.IsOpen, DueOn: assignment.DueOn)
                : null;
        }

        return null;
    }

    private static CourseItemView Unavailable(CourseItem item, CourseItemKind kind, int targetId) =>
        new(item.Id, kind, targetId, "Недостъпно съдържание", "bi-slash-circle", "Недостъпно", item.Note,
            item.IsHidden, IsAvailable: false);

    public async Task<ServiceResult<CourseInput>> GetSettingsAsync(int courseId, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.EditsSettings, withTags: true);
        if (!loaded.Succeeded)
        {
            return ServiceResult<CourseInput>.Failure(loaded.Error, loaded.Message!);
        }

        var course = loaded.Value!;
        return ServiceResult<CourseInput>.Success(new CourseInput(course.Title, course.Description, course.Access, course.LicenseId,
            course.Categories.Select(c => c.Id).ToList(), course.GradeLevels.Select(g => g.Id).ToList()));
    }

    public async Task<ServiceResult<PagedResult<CourseItemCandidate>>> GetCandidatesAsync(
        int topicId, CourseItemSource source, string? search, bool sameSubject, int page, ResourceViewer viewer)
    {
        var loaded = await LoadTopicAsync(topicId, viewer);
        if (!loaded.Succeeded)
        {
            return ServiceResult<PagedResult<CourseItemCandidate>>.Failure(loaded.Error, loaded.Message!);
        }

        var topic = loaded.Value!;
        var courseId = topic.CourseId;
        var userId = viewer.UserId;
        page = Math.Max(1, page);
        var term = ReaderText.OneLine(search, 101).ToLower();
        var added = await _context.CourseItems.AsNoTracking()
            .Where(i => i.TopicId == topicId)
            .Select(i => new { i.ResourceId, i.QuizId, i.ExamAssignmentId })
            .ToListAsync();

        int total;
        List<CourseItemCandidate> items;
        switch (source)
        {
            case CourseItemSource.Lessons:
            case CourseItemSource.Free:
            case CourseItemSource.Uploads:
            {
                var kind = source switch
                {
                    CourseItemSource.Lessons => ResourceKind.Lesson,
                    CourseItemSource.Free => ResourceKind.External,
                    _ => ResourceKind.Upload
                };
                var query = _context.Resources.AsNoTracking().VisibleTo(viewer)
                    .Where(r => r.Kind == kind && (r.CourseId == null || r.CourseId == courseId));
                if (sameSubject)
                {
                    var subjectIds = await _context.Courses.Where(c => c.Id == courseId)
                        .SelectMany(c => c.Categories).Select(c => c.Id).ToListAsync();
                    if (subjectIds.Count > 0)
                    {
                        query = query.Where(r => r.Categories.Any(c => subjectIds.Contains(c.Id)));
                    }
                }

                if (term.Length > 0)
                {
                    query = query.Where(r => r.Title.ToLower().Contains(term) || r.Author.ToLower().Contains(term));
                }

                total = await query.CountAsync();
                var resources = await query
                    .Include(r => r.File)
                    .OrderByDescending(r => r.CourseId == courseId).ThenByDescending(r => r.CreatedOn).ThenByDescending(r => r.Id)
                    .Skip((page - 1) * CandidatePageSize).Take(CandidatePageSize)
                    .ToListAsync();
                var addedIds = added.Where(a => a.ResourceId != null).Select(a => a.ResourceId!.Value).ToHashSet();
                items = resources.Select(r =>
                {
                    var media = ResourceMedia.For(r);
                    var origin = r.CourseId == courseId ? "в курса" : string.IsNullOrWhiteSpace(r.Author) ? null : r.Author;
                    var detail = origin == null ? media.Label : $"{media.Label} · {origin}";
                    return new CourseItemCandidate(CourseItemKind.Resource, r.Id, r.Title, detail, media.Icon, addedIds.Contains(r.Id));
                }).ToList();
                break;
            }

            case CourseItemSource.Quizzes:
            {
                var query = _context.Quizzes.AsNoTracking()
                    .Where(q => q.Mode == QuizMode.Practice
                        && (q.CourseId == courseId || (q.CourseId == null && userId != null && q.OwnerId == userId)));
                if (term.Length > 0)
                {
                    query = query.Where(q => q.Title.ToLower().Contains(term));
                }

                total = await query.CountAsync();
                var quizzes = await query
                    .OrderByDescending(q => q.CreatedOn).ThenByDescending(q => q.Id)
                    .Skip((page - 1) * CandidatePageSize).Take(CandidatePageSize)
                    .ToListAsync();
                var addedIds = added.Where(a => a.QuizId != null).Select(a => a.QuizId!.Value).ToHashSet();
                items = quizzes.Select(q => new CourseItemCandidate(CourseItemKind.Quiz, q.Id, q.Title,
                    q.IsPublished ? "Публикувано" : "Непубликувано — учениците няма да го виждат",
                    LessonStepLooks.QuizIcon, addedIds.Contains(q.Id))).ToList();
                break;
            }

            case CourseItemSource.Exams:
            {
                var query = _context.ExamAssignments.AsNoTracking()
                    .PlaceableBy(userId, courseId);
                if (term.Length > 0)
                {
                    query = query.Matching(term);
                }

                total = await query.CountAsync();
                var exams = await query
                    .Include(e => e.Quiz)
                    .OrderByDescending(e => e.CreatedOn).ThenByDescending(e => e.Id)
                    .Skip((page - 1) * CandidatePageSize).Take(CandidatePageSize)
                    .ToListAsync();
                var addedIds = added.Where(a => a.ExamAssignmentId != null).Select(a => a.ExamAssignmentId!.Value).ToHashSet();
                items = exams.Select(e => new CourseItemCandidate(CourseItemKind.Exam, e.Id, e.Quiz.Title,
                    $"{(e.IsCourseExam ? "Изпит в курса" : e.TargetName)} · {(e.IsOpen ? "отворен" : "затворен")}",
                    LessonStepLooks.ExamIcon, addedIds.Contains(e.Id))).ToList();
                break;
            }

            default:
                return ServiceResult<PagedResult<CourseItemCandidate>>.Failure(ServiceError.Invalid, "Непознат вид съдържание.");
        }

        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)CandidatePageSize));
        return ServiceResult<PagedResult<CourseItemCandidate>>.Success(
            new PagedResult<CourseItemCandidate>(items, total, Math.Min(page, totalPages), CandidatePageSize));
    }

    // ---------- The course ----------

    public async Task<ServiceResult<int>> CreateAsync(CourseInput input, ResourceViewer viewer)
    {
        if (viewer.UserId == null || !viewer.Audience.HasFlag(ResourceAudience.Teachers))
        {
            return ServiceResult<int>.Failure(ServiceError.Forbidden, "Само учители могат да създават курсове.");
        }

        var course = new Course { OwnerId = viewer.UserId, CreatedOn = DateTime.UtcNow };
        var error = await ApplyAsync(course, input);
        if (error != null)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, error);
        }

        // Every course starts with its announcements topic
        course.Topics.Add(new CourseTopic { Order = 1, Title = CourseTopic.AnnouncementsTitle, IsAnnouncements = true });
        _context.Courses.Add(course);
        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(course.Id);
    }

    public async Task<ServiceResult> UpdateAsync(int courseId, CourseInput input, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.EditsSettings, withTags: true);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var error = await ApplyAsync(loaded.Value!, input);
        if (error != null)
        {
            return ServiceResult.Failure(ServiceError.Invalid, error);
        }

        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetArchivedAsync(int courseId, bool archived, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.CanManage, allowArchived: true);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var course = loaded.Value!;
        if (archived != (course.ArchivedOn != null))
        {
            course.ArchivedOn = archived ? DateTime.UtcNow : null;
            await _context.SaveChangesAsync();
        }

        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetHiddenByAdminAsync(int courseId, bool hidden, ResourceViewer viewer)
    {
        if (!viewer.IsAdministrator)
        {
            return ServiceResult.Failure(ServiceError.Forbidden, "Само администратор може да скрива курсове.");
        }

        var course = await _context.Courses.FirstOrDefaultAsync(c => c.Id == courseId);
        if (course == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, CourseNotFound);
        }

        course.IsHiddenByAdmin = hidden;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> DeleteAsync(int courseId, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.CanManage, allowArchived: true);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        // Students' exam answers are records the teacher keeps: such a course is archived instead
        if (await HasAttemptsAsync(courseId))
        {
            return ServiceResult.Failure(ServiceError.Conflict, HasAttemptsMessage);
        }

        // The stored files go after the rows: an uploaded file and its cover, the pictures of the cards, the pictures of the practices' questions
        var files = await _context.ResourceFiles
            .Where(f => f.Resource.CourseId == courseId)
            .Select(f => new { f.StorageKey, f.CoverKey })
            .ToListAsync();
        var pictureKeys = await _context.Resources
            .Where(r => r.CourseId == courseId && r.PictureKey != null)
            .Select(r => r.PictureKey!)
            .ToListAsync();
        var imageKeys = await QuestionImageFiles.RemoveRowsAsync(_context,
            _context.QuestionImages.Where(i => i.Question.Quiz != null && i.Question.Quiz.CourseId == courseId));

        var assignmentKeys = await AssignmentFiles.RemoveAsync(_context, _context.Assignments.Where(a => a.CourseId == courseId));

        _context.ExamAssignments.RemoveRange(await _context.ExamAssignments.Where(e => e.CourseId == courseId).ToListAsync());
        _context.Quizzes.RemoveRange(await _context.Quizzes.Where(q => q.CourseId == courseId).ToListAsync());
        _context.Resources.RemoveRange(await _context.Resources.Where(r => r.CourseId == courseId).ToListAsync());

        var course = await _context.Courses
            .Include(c => c.Topics).ThenInclude(t => t.Items)
            .Include(c => c.Members)
            .Include(c => c.Groups)
            .Include(c => c.Categories)
            .Include(c => c.GradeLevels)
            .FirstAsync(c => c.Id == courseId);
        // A group in use cannot be deleted, so its topics and items let go of it first
        foreach (var topic in course.Topics)
        {
            topic.Groups.Clear();
            foreach (var item in topic.Items)
            {
                item.Groups.Clear();
            }
        }

        _context.Courses.Remove(course);
        await _context.SaveChangesAsync();

        if (_storage != null)
        {
            foreach (var file in files)
            {
                await _storage.DeleteAsync(file.StorageKey);
                if (file.CoverKey != null)
                {
                    await _storage.DeleteAsync(file.CoverKey);
                }
            }

            foreach (var key in pictureKeys)
            {
                await _storage.DeleteAsync(key);
            }

            await QuestionImageFiles.DeleteUnusedAsync(_context, _storage, imageKeys);
            await AssignmentFiles.DeleteStoredAsync(_storage, assignmentKeys);
        }

        return ServiceResult.Success();
    }

    public async Task<ServiceResult<CourseTopicPlacement>> GetPlacementAsync(int topicId, ResourceViewer viewer)
    {
        var found = await CoursePlacement.FindTopicAsync(_context, topicId, viewer.UserId);
        if (!found.Succeeded)
        {
            return ServiceResult<CourseTopicPlacement>.Failure(found.Error, found.Message!);
        }

        var topic = found.Value!;
        return ServiceResult<CourseTopicPlacement>.Success(
            new CourseTopicPlacement(topic.CourseId, topic.Course.Title, topic.Id, topic.Title, topic.Course.OwnerId));
    }

    public async Task<ServiceResult<CourseOwnContent>> GetOwnContentAsync(int courseId, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.CanManage, allowArchived: true);
        if (!loaded.Succeeded)
        {
            return ServiceResult<CourseOwnContent>.Failure(loaded.Error, loaded.Message!);
        }

        return ServiceResult<CourseOwnContent>.Success(new CourseOwnContent(
            await _context.Resources.CountAsync(r => r.CourseId == courseId),
            await _context.Quizzes.CountAsync(q => q.CourseId == courseId),
            await HasAttemptsAsync(courseId),
            await _context.Assignments.CountAsync(a => a.CourseId == courseId)));
    }

    private const string HasAttemptsMessage =
        "В курса има изпити или задания с решения на ученици. Курсът може само да се архивира.";

    // Exam attempts on the course's own practices (given to a class) or on its exams, or handed-in assignments
    private async Task<bool> HasAttemptsAsync(int courseId) =>
        await _context.QuizAttempts.AnyAsync(a => a.Quiz.CourseId == courseId
            || (a.ExamAssignment != null && a.ExamAssignment.CourseId == courseId))
        || await _context.AssignmentSubmissions.AnyAsync(s => s.Assignment.CourseId == courseId
            && s.Status != SubmissionStatus.Draft);

    // Copies the checked input into the course; returns the error to show, or null
    private async Task<string?> ApplyAsync(Course course, CourseInput input)
    {
        var title = ReaderText.OneLine(input.Title, Course.MaxTitleLength + 1);
        if (title.Length == 0)
        {
            return "Въведете име на курса.";
        }

        if (title.Length > Course.MaxTitleLength)
        {
            return $"Името може да е до {Course.MaxTitleLength} знака.";
        }

        var description = input.Description?.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (description?.Length > Course.MaxDescriptionLength)
        {
            return $"Описанието може да е до {Course.MaxDescriptionLength} знака.";
        }

        if (!Enum.IsDefined(input.Access))
        {
            return "Непознат вид достъп.";
        }

        if (input.LicenseId is { } licenseId)
        {
            if (!await _context.Licenses.AnyAsync(l => l.Id == licenseId))
            {
                return "Избраният лиценз не е намерен.";
            }
        }
        else if (input.Access != CourseAccess.Private)
        {
            return "Отворен и публичен курс споделя съдържанието си — изберете лиценз.";
        }

        List<Category>? categories = null;
        if (input.CategoryIds != null)
        {
            var ids = input.CategoryIds.Distinct().ToList();
            categories = await _context.Categories.Where(c => ids.Contains(c.Id)).ToListAsync();
            if (categories.Count != ids.Count)
            {
                return "Избран е непознат предмет.";
            }
        }

        List<GradeLevel>? grades = null;
        if (input.GradeLevelIds != null)
        {
            var ids = input.GradeLevelIds.Distinct().ToList();
            grades = await _context.GradeLevels.Where(g => ids.Contains(g.Id)).ToListAsync();
            if (grades.Count != ids.Count)
            {
                return "Избран е непознат клас.";
            }
        }

        course.Title = title;
        course.Description = string.IsNullOrEmpty(description) ? null : description;
        course.Access = input.Access;
        course.LicenseId = input.LicenseId;
        if (categories != null)
        {
            Replace(course.Categories, categories, c => c.Id);
        }

        if (grades != null)
        {
            Replace(course.GradeLevels, grades, g => g.Id);
        }

        return null;
    }

    private static void Replace<T>(ICollection<T> current, List<T> wanted, Func<T, int> id)
    {
        var wantedIds = wanted.Select(id).ToHashSet();
        foreach (var item in current.Where(c => !wantedIds.Contains(id(c))).ToList())
        {
            current.Remove(item);
        }

        var currentIds = current.Select(id).ToHashSet();
        foreach (var item in wanted.Where(w => !currentIds.Contains(id(w))))
        {
            current.Add(item);
        }
    }

    // ---------- Topics ----------

    public async Task<ServiceResult<int>> AddTopicAsync(int courseId, CourseTopicInput input, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer, CourseRights.EditsContent);
        if (!loaded.Succeeded)
        {
            return ServiceResult<int>.Failure(loaded.Error, loaded.Message!);
        }

        var (title, summary, error) = CleanTopic(input);
        if (error != null)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, error);
        }

        var orders = await _context.CourseTopics.Where(t => t.CourseId == courseId).Select(t => t.Order).ToListAsync();
        if (orders.Count >= MaxTopics)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, $"Курсът може да има до {MaxTopics} теми.");
        }

        var topic = new CourseTopic
        {
            CourseId = courseId,
            Order = orders.Count == 0 ? 1 : orders.Max() + 1,
            Title = title,
            Summary = summary
        };
        _context.CourseTopics.Add(topic);
        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(topic.Id);
    }

    public async Task<ServiceResult> UpdateTopicAsync(int topicId, CourseTopicInput input, ResourceViewer viewer)
    {
        var loaded = await LoadTopicAsync(topicId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var (title, summary, error) = CleanTopic(input);
        if (error != null)
        {
            return ServiceResult.Failure(ServiceError.Invalid, error);
        }

        loaded.Value!.Title = title;
        loaded.Value.Summary = summary;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> MoveTopicAsync(int topicId, int direction, ResourceViewer viewer)
    {
        var loaded = await LoadTopicAsync(topicId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        if (loaded.Value!.IsAnnouncements)
        {
            return ServiceResult.Failure(ServiceError.Conflict, "Темата за обявления винаги е първа.");
        }

        var all = await _context.CourseTopics
            .Where(t => t.CourseId == loaded.Value.CourseId)
            .OrderByDescending(t => t.IsAnnouncements).ThenBy(t => t.Order).ThenBy(t => t.Id)
            .ToListAsync();
        var index = all.FindIndex(t => t.Id == topicId);
        var aboveAnnouncements = direction < 0 && index > 0 && all[index - 1].IsAnnouncements;
        if (!aboveAnnouncements && Swap(all, index, direction))
        {
            Renumber(all, (t, n) => t.Order = n);
            await _context.SaveChangesAsync();
        }

        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetTopicHiddenAsync(int topicId, bool hidden, ResourceViewer viewer)
    {
        var loaded = await LoadTopicAsync(topicId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        loaded.Value!.IsHidden = hidden;
        loaded.Value.VisibleFrom = null;
        loaded.Value.ShowLocked = false;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetTopicVisibleFromAsync(int topicId, DateTime? visibleFrom, ResourceViewer viewer, bool showLocked = false)
    {
        var loaded = await LoadTopicAsync(topicId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        if (VisibleFromError(visibleFrom) is { } error)
        {
            return ServiceResult.Failure(ServiceError.Invalid, error);
        }

        var topic = loaded.Value!;
        var upcoming = CourseVisibility.Upcoming(visibleFrom?.ToUniversalTime());
        topic.VisibleFrom = upcoming;
        topic.IsHidden = topic.IsHidden && visibleFrom == null;
        topic.ShowLocked = showLocked && upcoming != null && !topic.IsAnnouncements;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    // A year far ahead is a typing mistake that would hide the content for good
    private static string? VisibleFromError(DateTime? visibleFrom) =>
        visibleFrom?.ToUniversalTime() > DateTime.UtcNow.AddYears(MaxYearsAhead)
            ? $"Датата може да е най-много {MaxYearsAhead} години напред."
            : null;

    private const int MaxYearsAhead = 2;

    public async Task<ServiceResult> DeleteTopicAsync(int topicId, ResourceViewer viewer)
    {
        var loaded = await LoadTopicAsync(topicId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var topic = loaded.Value!;
        if (topic.IsAnnouncements)
        {
            return ServiceResult.Failure(ServiceError.Conflict, "Темата за обявления е част от курса и не може да се изтрие. Можете да я скриете.");
        }

        // An assignment lives only in its topic, so it is not dropped together with the topic by accident
        if (await _context.CourseItems.AnyAsync(i => i.TopicId == topicId && i.AssignmentId != null))
        {
            return ServiceResult.Failure(ServiceError.Conflict,
                "В темата има задания. Преместете ги в друга тема или ги изтрийте, после изтрийте темата.");
        }

        _context.CourseItems.RemoveRange(await _context.CourseItems.Where(i => i.TopicId == topicId).ToListAsync());
        _context.CourseTopics.Remove(topic);
        var rest = await _context.CourseTopics
            .Where(t => t.CourseId == topic.CourseId && t.Id != topicId)
            .OrderBy(t => t.Order).ThenBy(t => t.Id)
            .ToListAsync();
        Renumber(rest, (t, n) => t.Order = n);
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    private static (string Title, string? Summary, string? Error) CleanTopic(CourseTopicInput input)
    {
        var title = ReaderText.OneLine(input.Title, CourseTopic.MaxTitleLength + 1);
        if (title.Length == 0)
        {
            return (title, null, "Въведете име на темата.");
        }

        if (title.Length > CourseTopic.MaxTitleLength)
        {
            return (title, null, $"Името на темата може да е до {CourseTopic.MaxTitleLength} знака.");
        }

        var summary = input.Summary?.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (summary?.Length > CourseTopic.MaxSummaryLength)
        {
            return (title, null, $"Описанието на темата може да е до {CourseTopic.MaxSummaryLength} знака.");
        }

        return (title, string.IsNullOrEmpty(summary) ? null : summary, null);
    }

    // ---------- Items ----------

    public async Task<ServiceResult<int>> AddItemsAsync(int topicId, IEnumerable<CourseTarget> targets, ResourceViewer viewer)
    {
        var loaded = await LoadTopicAsync(topicId, viewer);
        if (!loaded.Succeeded)
        {
            return ServiceResult<int>.Failure(loaded.Error, loaded.Message!);
        }

        var courseId = loaded.Value!.CourseId;
        var wanted = (targets ?? Enumerable.Empty<CourseTarget>()).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете какво да добавите.");
        }

        var existing = await _context.CourseItems.Where(i => i.TopicId == topicId).ToListAsync();
        var fresh = wanted.Where(t => !existing.Any(i => Points(i, t))).ToList();
        if (fresh.Count == 0)
        {
            return ServiceResult<int>.Success(0);
        }

        if (existing.Count + fresh.Count > CourseItem.MaxPerTopic)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid,
                $"Темата може да има до {CourseItem.MaxPerTopic} елемента (сега са {existing.Count}).");
        }

        var userId = viewer.UserId;
        var resourceIds = fresh.Where(t => t.Kind == CourseItemKind.Resource).Select(t => t.Id).ToList();
        var quizIds = fresh.Where(t => t.Kind == CourseItemKind.Quiz).Select(t => t.Id).ToList();
        var examIds = fresh.Where(t => t.Kind == CourseItemKind.Exam).Select(t => t.Id).ToList();

        // Resources of the catalog the teacher sees, or this course's own; practice quizzes of this course or
        // the teacher's own; the teacher's own exams. Nothing from another course
        var allowedResources = await _context.Resources
            .Where(r => resourceIds.Contains(r.Id) && (r.CourseId == courseId || r.CourseId == null))
            .VisibleTo(viewer)
            .CountAsync();
        var allowedQuizzes = await _context.Quizzes
            .Where(q => quizIds.Contains(q.Id) && q.Mode == QuizMode.Practice
                && (q.CourseId == courseId || (q.CourseId == null && userId != null && q.OwnerId == userId)))
            .CountAsync();
        var allowedExams = await _context.ExamAssignments
            .Where(e => examIds.Contains(e.Id))
            .PlaceableBy(userId, courseId)
            .CountAsync();

        if (allowedResources != resourceIds.Count || allowedQuizzes != quizIds.Count || allowedExams != examIds.Count
            || fresh.Any(t => t.Kind == CourseItemKind.Assignment))
        {
            return ServiceResult<int>.Failure(ServiceError.NotFound, "Част от избраното не е намерено или не може да се добави.");
        }

        var order = existing.Count == 0 ? 0 : existing.Max(i => i.Order);
        foreach (var target in fresh)
        {
            _context.CourseItems.Add(new CourseItem
            {
                TopicId = topicId,
                Order = ++order,
                ResourceId = target.Kind == CourseItemKind.Resource ? target.Id : null,
                QuizId = target.Kind == CourseItemKind.Quiz ? target.Id : null,
                ExamAssignmentId = target.Kind == CourseItemKind.Exam ? target.Id : null
            });
        }

        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(fresh.Count);
    }

    public async Task<ServiceResult> RemoveItemAsync(int itemId, ResourceViewer viewer)
    {
        var loaded = await LoadItemAsync(itemId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var item = loaded.Value!;
        if (item.AssignmentId != null)
        {
            return ServiceResult.Failure(ServiceError.Conflict,
                "Заданието е само в този курс. Скрийте го или го изтрийте от неговата страница.");
        }

        _context.CourseItems.Remove(item);
        var rest = await _context.CourseItems
            .Where(i => i.TopicId == item.TopicId && i.Id != itemId)
            .OrderBy(i => i.Order).ThenBy(i => i.Id)
            .ToListAsync();
        Renumber(rest, (i, n) => i.Order = n);
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> MoveItemAsync(int itemId, int direction, ResourceViewer viewer)
    {
        var loaded = await LoadItemAsync(itemId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var all = await _context.CourseItems
            .Where(i => i.TopicId == loaded.Value!.TopicId)
            .OrderBy(i => i.Order).ThenBy(i => i.Id)
            .ToListAsync();
        if (Swap(all, all.FindIndex(i => i.Id == itemId), direction))
        {
            Renumber(all, (i, n) => i.Order = n);
            await _context.SaveChangesAsync();
        }

        return ServiceResult.Success();
    }

    public async Task<ServiceResult> MoveItemToTopicAsync(int itemId, int topicId, ResourceViewer viewer)
    {
        var loaded = await LoadItemAsync(itemId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var item = loaded.Value!;
        if (item.TopicId == topicId)
        {
            return ServiceResult.Success();
        }

        var target = await _context.CourseTopics.FirstOrDefaultAsync(t => t.Id == topicId && t.CourseId == item.Topic.CourseId);
        if (target == null)
        {
            return ServiceResult.Failure(ServiceError.NotFound, TopicNotFound);
        }

        var there = await _context.CourseItems.Where(i => i.TopicId == topicId).ToListAsync();
        if (there.Any(i => i.ResourceId == item.ResourceId && i.QuizId == item.QuizId && i.ExamAssignmentId == item.ExamAssignmentId
            && i.AssignmentId == item.AssignmentId))
        {
            return ServiceResult.Failure(ServiceError.Conflict, "Това вече е в избраната тема.");
        }

        if (there.Count >= CourseItem.MaxPerTopic)
        {
            return ServiceResult.Failure(ServiceError.Invalid, $"Темата може да има до {CourseItem.MaxPerTopic} елемента.");
        }

        var oldTopicId = item.TopicId;
        item.TopicId = topicId;
        item.Topic = target;
        item.Order = there.Count == 0 ? 1 : there.Max(i => i.Order) + 1;
        var rest = await _context.CourseItems
            .Where(i => i.TopicId == oldTopicId && i.Id != itemId)
            .OrderBy(i => i.Order).ThenBy(i => i.Id)
            .ToListAsync();
        Renumber(rest, (i, n) => i.Order = n);
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetItemHiddenAsync(int itemId, bool hidden, ResourceViewer viewer)
    {
        var loaded = await LoadItemAsync(itemId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        loaded.Value!.IsHidden = hidden;
        loaded.Value.VisibleFrom = null;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetItemVisibleFromAsync(int itemId, DateTime? visibleFrom, ResourceViewer viewer)
    {
        var loaded = await LoadItemAsync(itemId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        if (VisibleFromError(visibleFrom) is { } error)
        {
            return ServiceResult.Failure(ServiceError.Invalid, error);
        }

        var item = loaded.Value!;
        item.VisibleFrom = CourseVisibility.Upcoming(visibleFrom?.ToUniversalTime());
        item.IsHidden = item.IsHidden && visibleFrom == null;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetItemNoteAsync(int itemId, string? note, ResourceViewer viewer)
    {
        var loaded = await LoadItemAsync(itemId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var clean = ReaderText.OneLine(note, CourseItem.MaxNoteLength + 1);
        if (clean.Length > CourseItem.MaxNoteLength)
        {
            return ServiceResult.Failure(ServiceError.Invalid, $"Указанието може да е до {CourseItem.MaxNoteLength} знака.");
        }

        loaded.Value!.Note = clean.Length == 0 ? null : clean;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    private static bool Points(CourseItem item, CourseTarget target) => target.Kind switch
    {
        CourseItemKind.Resource => item.ResourceId == target.Id,
        CourseItemKind.Quiz => item.QuizId == target.Id,
        CourseItemKind.Exam => item.ExamAssignmentId == target.Id,
        CourseItemKind.Assignment => item.AssignmentId == target.Id,
        _ => false
    };

    // ---------- Loading with the rights ----------

    private Task<CourseMember?> MembershipAsync(int courseId, string? userId) =>
        CourseChecks.MembershipAsync(_context, courseId, userId);

    private async Task<ServiceResult<Course>> LoadCourseAsync(
        int courseId, ResourceViewer viewer, Func<CourseViewerRole, bool> allowed, bool withTags = false, bool allowArchived = false)
    {
        var query = _context.Courses.AsQueryable();
        if (withTags)
        {
            query = query.Include(c => c.Categories).Include(c => c.GradeLevels);
        }

        var course = await query.FirstOrDefaultAsync(c => c.Id == courseId);
        return course == null
            ? ServiceResult<Course>.Failure(ServiceError.NotFound, CourseNotFound)
            : await CheckAsync(course, viewer, allowed, allowArchived, course);
    }

    private async Task<ServiceResult<CourseTopic>> LoadTopicAsync(int topicId, ResourceViewer viewer)
    {
        var topic = await _context.CourseTopics.Include(t => t.Course).FirstOrDefaultAsync(t => t.Id == topicId);
        return topic == null
            ? ServiceResult<CourseTopic>.Failure(ServiceError.NotFound, TopicNotFound)
            : await CheckAsync(topic.Course, viewer, CourseRights.EditsContent, false, topic);
    }

    private async Task<ServiceResult<CourseItem>> LoadItemAsync(int itemId, ResourceViewer viewer)
    {
        var item = await _context.CourseItems.Include(i => i.Topic).ThenInclude(t => t.Course).FirstOrDefaultAsync(i => i.Id == itemId);
        return item == null
            ? ServiceResult<CourseItem>.Failure(ServiceError.NotFound, ItemNotFound)
            : await CheckAsync(item.Topic.Course, viewer, CourseRights.EditsContent, false, item);
    }

    private Task<ServiceResult<T>> CheckAsync<T>(
        Course course, ResourceViewer viewer, Func<CourseViewerRole, bool> allowed, bool allowArchived, T value) =>
        CourseChecks.CheckAsync(_context, course, viewer, allowed, allowArchived, value);

    private static bool Swap<T>(List<T> list, int index, int direction)
    {
        var other = index + Math.Sign(direction);
        if (index < 0 || direction == 0 || other < 0 || other >= list.Count)
        {
            return false;
        }

        (list[index], list[other]) = (list[other], list[index]);
        return true;
    }

    private static void Renumber<T>(List<T> list, Action<T, int> set)
    {
        for (var n = 0; n < list.Count; n++)
        {
            set(list[n], n + 1);
        }
    }
}
