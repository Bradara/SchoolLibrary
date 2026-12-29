using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Courses;

/// <summary>
/// The stored files are copied first, under new keys, and the rows are saved together at the end: either the whole
/// course is there or nothing is, and the copied files are deleted again when the save fails.
/// </summary>
public class CourseCopyService : ICourseCopyService
{
    private const string TitlePrefix = "Копие на ";

    private readonly ApplicationDbContext _context;
    private readonly IFileStorage _storage;

    public CourseCopyService(ApplicationDbContext context, IFileStorage storage)
    {
        _context = context;
        _storage = storage;
    }

    public async Task<ServiceResult<CourseCopyPreview>> PreviewAsync(
        int courseId, ResourceViewer viewer, CancellationToken cancellationToken = default)
    {
        var allowed = await LoadAsync(courseId, viewer, cancellationToken);
        if (!allowed.Succeeded)
        {
            return ServiceResult<CourseCopyPreview>.Failure(allowed.Error, allowed.Message!);
        }

        // Built exactly as the copy is, but no file is written and nothing is added to the database, so what the
        // teacher reads before confirming is what they get
        var (source, role) = allowed.Value!;
        var byOther = allowed.Value!.ByOther;
        var draft = await BuildAsync(source, byOther, viewer, new CopiedFiles(_storage, onlyCheck: true), cancellationToken);
        var items = draft.Course.Topics.SelectMany(t => t.Items).ToList();
        return ServiceResult<CourseCopyPreview>.Success(new CourseCopyPreview(
            source.Id, source.Title, byOther, source.Owner?.FullName, source.License?.Name,
            draft.Course.Topics.Count(t => !t.IsAnnouncements),
            items.Count(i => i.Resource != null),
            items.Count(i => i.Quiz != null),
            items.Count(i => i.ExamAssignment != null),
            items.Count(i => i.Assignment != null),
            draft.Result(0),
            CanArchive: source.ArchivedOn == null && CourseRights.CanManage(role), Groups: draft.Course.Groups.Count));
    }

    public async Task<ServiceResult<CourseCopy>> CopyAsync(
        int courseId, ResourceViewer viewer, CancellationToken cancellationToken = default)
    {
        var allowed = await LoadAsync(courseId, viewer, cancellationToken);
        if (!allowed.Succeeded)
        {
            return ServiceResult<CourseCopy>.Failure(allowed.Error, allowed.Message!);
        }

        var files = new CopiedFiles(_storage, onlyCheck: false);
        try
        {
            var draft = await BuildAsync(allowed.Value!.Course, allowed.Value.ByOther, viewer, files, cancellationToken);
            _context.Courses.Add(draft.Course);
            // Added on their own too: something may be in the course without being in a topic
            _context.Resources.AddRange(draft.Resources.Values.Select(c => c.Copy));
            _context.Quizzes.AddRange(draft.Work.Quizzes.Values);
            _context.ExamAssignments.AddRange(draft.Work.Exams.Values);
            _context.Assignments.AddRange(draft.Work.Assignments.Values);
            await _context.SaveChangesAsync(cancellationToken);

            return ServiceResult<CourseCopy>.Success(draft.Result(draft.Course.Id));
        }
        catch
        {
            await files.DiscardAsync();
            throw;
        }
    }

    // ---------- Who may copy ----------

    private sealed record Source(Course Course, CourseViewerRole Role)
    {
        // Not a teacher of the course: gets only what everybody sees
        public bool ByOther => !CourseRights.EditsContent(Role);
    }

    // The course's teachers copy everything; another teacher only a public course whose license allows it
    private async Task<ServiceResult<Source>> LoadAsync(int courseId, ResourceViewer viewer, CancellationToken cancellationToken)
    {
        var course = await _context.Courses
            .Include(c => c.Owner)
            .Include(c => c.License)
            .Include(c => c.Categories)
            .Include(c => c.GradeLevels)
            .Include(c => c.Groups)
            .Include(c => c.Topics).ThenInclude(t => t.Items).ThenInclude(i => i.Resource)
            .Include(c => c.Topics).ThenInclude(t => t.Items).ThenInclude(i => i.Quiz)
            .Include(c => c.Topics).ThenInclude(t => t.Items).ThenInclude(i => i.ExamAssignment)
            .FirstOrDefaultAsync(c => c.Id == courseId, cancellationToken);
        var role = course == null ? CourseViewerRole.None : await CourseChecks.RoleAsync(_context, course, viewer);
        if (!CourseRights.CanSeeCourse(role))
        {
            return ServiceResult<Source>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        if (CourseRights.CanCopy(course!, role, viewer))
        {
            // An archived course may be copied: that is how last year's course starts again
            return ServiceResult<Source>.Success(new Source(course!, role));
        }

        var refusal = !CourseRights.IsTeacher(viewer) ? "Само учители могат да създават курсове."
            : course!.Access != CourseAccess.Public || course.IsHiddenByAdmin
                ? "Курс на друг учител може да се копира само ако е публичен."
                : $"Лицензът на курса ({course.License?.Name ?? "не е посочен"}) не позволява копиране от друг учител.";
        return ServiceResult<Source>.Failure(ServiceError.Forbidden, refusal);
    }

    // ---------- Building the copy ----------

    // The new course, not added to the context yet
    private sealed record Draft(
        Course Course, Dictionary<int, (Resource Original, Resource Copy)> Resources, CourseWorkCopier Work,
        CopiedFiles Files, Targets Targets, IReadOnlyList<string> NotAllowed)
    {
        public CourseCopy Result(int courseId) => new(courseId, Course.Title, Files.Missing, Targets.Unavailable,
            Targets.ClassExams, Work.SkippedDraws, Work.SectionName, NotAllowed);
    }

    private async Task<Draft> BuildAsync(
        Course source, bool byOther, ResourceViewer viewer, CopiedFiles files, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        // Someone else's course is named in the copy; a copy of one's own course names whatever that one was based on
        var own = source.OwnerId == viewer.UserId;
        var course = new Course
        {
            Title = TitleOf(source.Title),
            Description = source.Description,
            Access = CourseAccess.Private,
            RequireApproval = source.RequireApproval,
            LicenseId = source.LicenseId,
            CreatedOn = now,
            OwnerId = viewer.UserId,
            BasedOnCourseId = own ? source.BasedOnCourseId : source.Id,
            BasedOnTitle = own ? source.BasedOnTitle : source.Title,
            BasedOnOwnerId = own ? source.BasedOnOwnerId : source.OwnerId,
            Categories = source.Categories.ToList(),
            GradeLevels = source.GradeLevels.ToList()
        };

        var notAllowed = new List<string>();
        var resources = await CopyResourcesAsync(source.Id, course, byOther, now, files, notAllowed, cancellationToken);
        var work = new CourseWorkCopier(_context, files, source, course, now, onlyPublic: byOther);
        await work.CopyAsync(cancellationToken);
        var targets = new Targets(source.Id, byOther, viewer, resources, work);
        CopySteps(resources, targets);
        CopyTopics(source, course, byOther, targets);
        return new Draft(course, resources, work, files, targets, notAllowed);
    }

    // A copy of a copy is not "Копие на Копие на …"
    private static string TitleOf(string title) => title.StartsWith(TitlePrefix, StringComparison.Ordinal)
        ? title
        : ReaderText.OneLine(TitlePrefix + title, Course.MaxTitleLength);

    // The course's own materials by the id of the original; for another teacher only those a guest can open now, and
    // the uploaded files only when their license allows it. One whose file is gone is left out and named.
    private async Task<Dictionary<int, (Resource Original, Resource Copy)>> CopyResourcesAsync(
        int courseId, Course course, bool byOther, DateTime now, CopiedFiles files, List<string> notAllowed,
        CancellationToken cancellationToken)
    {
        var visible = byOther ? _context.Resources.VisibleTo(ResourceViewer.Anonymous) : _context.Resources;
        var originals = await visible
            .Where(r => r.CourseId == courseId)
            .Include(r => r.Categories)
            .Include(r => r.GradeLevels)
            .Include(r => r.File)
            .Include(r => r.License)
            .Include(r => r.Steps).ThenInclude(s => s.Resource)
            .Include(r => r.Steps).ThenInclude(s => s.Quiz)
            .Include(r => r.Steps).ThenInclude(s => s.ExamAssignment)
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        var copies = new Dictionary<int, (Resource, Resource)>();
        foreach (var original in originals)
        {
            ResourceFile? file = null;
            if (original.File != null)
            {
                if (byOther && original.License is not { AllowsCopying: true })
                {
                    notAllowed.Add(original.Title);
                    continue;
                }

                file = await CopyFileAsync(original.File, now, files, cancellationToken);
                if (file == null)
                {
                    files.Missing.Add(original.Title);
                    continue;
                }
            }

            // Another teacher gets the teacher's picture only when the license lets the material itself be copied (a
            // picture found on another site has a free license of its own). A picture that
            // is gone is no loss: the card shows the cover or the drawing. The picture of a video is taken anew for the copy.
            var pictureKey = original.PictureKey == null || original.PictureCredit is { IsYouTube: true } || (byOther && original.PictureCredit == null && original.License is not { AllowsCopying: true })
                ? null
                : await files.CopyAsync(original.PictureKey, cancellationToken);

            copies.Add(original.Id, (original, new Resource
            {
                Title = original.Title,
                Description = original.Description,
                Author = original.Author,
                Source = original.Source,
                Url = original.Url,
                NormalizedUrl = original.NormalizedUrl,
                Kind = original.Kind,
                Audience = original.Audience,
                LicenseId = original.LicenseId,
                CreatedOn = now,
                OwnerId = course.OwnerId,
                Course = course,
                Categories = original.Categories.ToList(),
                GradeLevels = original.GradeLevels.ToList(),
                File = file,
                PictureKey = pictureKey,
                PictureContentType = pictureKey == null ? null : original.PictureContentType,
                PictureCredit = pictureKey == null ? null : original.PictureCredit,
                PictureLookupOn = original.PictureLookupOn
            }));
        }

        return copies;
    }

    // The file and its cover under new keys, so deleting one course never empties the other; null when the file is gone
    private static async Task<ResourceFile?> CopyFileAsync(
        ResourceFile original, DateTime now, CopiedFiles files, CancellationToken cancellationToken)
    {
        var key = await files.CopyAsync(original.StorageKey, cancellationToken);
        if (key == null)
        {
            return null;
        }

        var coverKey = original.CoverKey == null
            ? null
            : await files.CopyAsync(original.CoverKey, cancellationToken);

        return new ResourceFile
        {
            StorageKey = key,
            FileName = original.FileName,
            ContentType = original.ContentType,
            SizeBytes = original.SizeBytes,
            Sha256 = original.Sha256,
            UploadedOn = now,
            CoverKey = coverKey,
            CoverContentType = coverKey == null ? null : original.CoverContentType
        };
    }

    // The steps of the course's own lessons
    private static void CopySteps(Dictionary<int, (Resource Original, Resource Copy)> resources, Targets targets)
    {
        foreach (var (original, copy) in resources.Values)
        {
            foreach (var step in original.Steps.OrderBy(s => s.Order).ThenBy(s => s.Id))
            {
                var target = targets.For(step.Resource, step.Quiz, step.ExamAssignment, null);
                if (target != null)
                {
                    copy.Steps.Add(new LessonItem
                    {
                        Order = copy.Steps.Count + 1,
                        Resource = target.Resource,
                        Quiz = target.Quiz,
                        ExamAssignment = target.Exam,
                        Note = step.Note
                    });
                }
            }
        }
    }

    private static void CopyTopics(Course source, Course course, bool byOther, Targets targets)
    {
        // The groups come without their students: what was for one group does not become visible to all. Another teacher
        // gets nothing that is for a group, as a guest does.
        var groups = byOther
            ? new Dictionary<int, CourseGroup>()
            : source.Groups.ToDictionary(g => g.Id, g => new CourseGroup { Name = g.Name });
        course.Groups = groups.Values.ToList();

        foreach (var topic in source.Topics.OrderByDescending(t => t.IsAnnouncements).ThenBy(t => t.Order).ThenBy(t => t.Id))
        {
            // Another teacher gets only what everybody sees now; a course always has its announcements topic
            var shown = !byOther || CourseVisibility.IsShown(topic, groupId: null);
            if (!shown && !topic.IsAnnouncements)
            {
                continue;
            }

            var copy = new CourseTopic
            {
                Order = course.Topics.Count + 1,
                Title = shown ? topic.Title : CourseTopic.AnnouncementsTitle,
                Summary = shown ? topic.Summary : null,
                IsAnnouncements = topic.IsAnnouncements,
                IsHidden = !byOther && CourseVisibility.HiddenInCopy(topic),
                Groups = byOther ? new List<CourseGroup>() : topic.Groups.Select(g => groups[g.Id]).ToList()
            };

            foreach (var item in topic.Items.Where(i => !byOther || CourseVisibility.IsShown(i, groupId: null)).OrderBy(i => i.Order).ThenBy(i => i.Id))
            {
                var target = targets.For(item.Resource, item.Quiz, item.ExamAssignment, item.AssignmentId);
                if (target != null)
                {
                    copy.Items.Add(new CourseItem
                    {
                        Order = copy.Items.Count + 1,
                        Resource = target.Resource,
                        Quiz = target.Quiz,
                        ExamAssignment = target.Exam,
                        Assignment = target.Assignment,
                        Note = item.Note,
                        IsHidden = !byOther && CourseVisibility.HiddenInCopy(item),
                        Groups = byOther ? new List<CourseGroup>() : item.Groups.Select(g => groups[g.Id]).ToList()
                    });
                }
            }

            course.Topics.Add(copy);
        }
    }

    private sealed record Target(Resource? Resource = null, Quiz? Quiz = null, ExamAssignment? Exam = null, Assignment? Assignment = null);

    /// <summary>
    /// What the items and steps of the copy point to, and how many were left out. For another teacher nothing is counted:
    /// the numbers would tell about content they do not see in the course.
    /// </summary>
    private sealed class Targets(
        int courseId, bool byOther, ResourceViewer viewer, Dictionary<int, (Resource Original, Resource Copy)> resources,
        CourseWorkCopier work)
    {
        public int Unavailable { get; private set; }

        public int ClassExams { get; private set; }

        /// <summary>The copy of the course's own content, or the same catalog content; null when it is left out.</summary>
        public Target? For(Resource? resource, Quiz? quiz, ExamAssignment? exam, int? assignmentId)
        {
            if (resource?.CourseId == courseId)
            {
                // Not among the copies only when its file is gone or may not be copied, and then it is named in the result
                return resources.TryGetValue(resource.Id, out var own) ? new Target(Resource: own.Copy) : null;
            }

            // A catalog resource stays a link, unless the viewer may not see it (hidden by its owner since then).
            // An administrator sees everything, but copies another's course as any teacher does.
            var reader = byOther ? viewer with { IsAdministrator = false } : viewer;
            if (resource is { CourseId: null } && ResourceVisibility.CanView(resource, reader))
            {
                return new Target(Resource: resource);
            }

            if (quiz?.CourseId == courseId)
            {
                return work.Quizzes.TryGetValue(quiz.Id, out var practice) ? new Target(Quiz: practice) : null;
            }

            if (quiz is { CourseId: null } && (!byOther || quiz is { Mode: QuizMode.Practice, IsPublished: true }))
            {
                return new Target(Quiz: quiz);
            }

            if (byOther)
            {
                return null;
            }

            if (exam?.CourseId == courseId)
            {
                return new Target(Exam: work.Exams[exam.Id]);
            }

            // An exam for a class belongs to that class and has its results already
            if (exam?.SchoolClassId != null)
            {
                ClassExams++;
                return null;
            }

            if (assignmentId != null)
            {
                return new Target(Assignment: work.Assignments[assignmentId.Value]);
            }

            Unavailable++;
            return null;
        }
    }
}
