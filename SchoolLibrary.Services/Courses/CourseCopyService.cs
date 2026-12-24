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

    public async Task<ServiceResult<CourseCopy>> CopyAsync(
        int courseId, ResourceViewer viewer, CancellationToken cancellationToken = default)
    {
        var source = await _context.Courses
            .Include(c => c.Categories)
            .Include(c => c.GradeLevels)
            .Include(c => c.Topics).ThenInclude(t => t.Items).ThenInclude(i => i.Resource)
            .Include(c => c.Topics).ThenInclude(t => t.Items).ThenInclude(i => i.Quiz)
            .FirstOrDefaultAsync(c => c.Id == courseId, cancellationToken);
        if (source == null)
        {
            return ServiceResult<CourseCopy>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound);
        }

        // An archived course may be copied: that is how last year's course starts again
        var allowed = await CourseChecks.CheckAsync(_context, source, viewer, CourseRights.EditsContent, allowArchived: true, source);
        if (!allowed.Succeeded)
        {
            return ServiceResult<CourseCopy>.Failure(allowed.Error, allowed.Message!);
        }

        // The copy is a new course, and only teachers have courses of their own
        if (!viewer.Audience.HasFlag(ResourceAudience.Teachers))
        {
            return ServiceResult<CourseCopy>.Failure(ServiceError.Forbidden, "Само учители могат да създават курсове.");
        }

        var now = DateTime.UtcNow;
        var course = new Course
        {
            Title = TitleOf(source.Title),
            Description = source.Description,
            Access = CourseAccess.Private,
            RequireApproval = source.RequireApproval,
            LicenseId = source.LicenseId,
            CreatedOn = now,
            OwnerId = viewer.UserId,
            Categories = source.Categories.ToList(),
            GradeLevels = source.GradeLevels.ToList()
        };

        var storedKeys = new List<string>();
        try
        {
            var (copies, missing) = await CopyResourcesAsync(source.Id, course, now, storedKeys, cancellationToken);
            var unavailable = CopySteps(copies, viewer) + CopyTopics(source, course, copies, viewer);

            _context.Courses.Add(course);
            // Added on their own too: a material may be in the course without being in a topic
            _context.Resources.AddRange(copies.Values.Select(c => c.Copy));
            await _context.SaveChangesAsync(cancellationToken);

            return ServiceResult<CourseCopy>.Success(new CourseCopy(course.Id, course.Title, missing, unavailable));
        }
        catch
        {
            // Not cancelled together with the copying: the files would stay without a row
            foreach (var key in storedKeys)
            {
                await _storage.DeleteAsync(key, CancellationToken.None);
            }

            throw;
        }
    }

    // A copy of a copy is not "Копие на Копие на …"
    private static string TitleOf(string title) => title.StartsWith(TitlePrefix, StringComparison.Ordinal)
        ? title
        : ReaderText.OneLine(TitlePrefix + title, Course.MaxTitleLength);

    // The course's own materials by the id of the original. One whose file is gone is left out and named.
    private async Task<(Dictionary<int, (Resource Original, Resource Copy)> Copies, List<string> Missing)> CopyResourcesAsync(
        int courseId, Course course, DateTime now, List<string> storedKeys, CancellationToken cancellationToken)
    {
        var originals = await _context.Resources
            .Where(r => r.CourseId == courseId)
            .Include(r => r.Categories)
            .Include(r => r.GradeLevels)
            .Include(r => r.File)
            .Include(r => r.Steps).ThenInclude(s => s.Resource)
            .Include(r => r.Steps).ThenInclude(s => s.Quiz)
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        var copies = new Dictionary<int, (Resource, Resource)>();
        var missing = new List<string>();
        foreach (var original in originals)
        {
            ResourceFile? file = null;
            if (original.File != null)
            {
                file = await CopyFileAsync(original.File, now, storedKeys, cancellationToken);
                if (file == null)
                {
                    missing.Add(original.Title);
                    continue;
                }
            }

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
                File = file
            }));
        }

        return (copies, missing);
    }

    // The file and its cover under new keys, so deleting one course never empties the other; null when the file is gone
    private async Task<ResourceFile?> CopyFileAsync(
        ResourceFile original, DateTime now, List<string> storedKeys, CancellationToken cancellationToken)
    {
        var key = await CopyStoredAsync(original.StorageKey, storedKeys, cancellationToken);
        if (key == null)
        {
            return null;
        }

        var coverKey = original.CoverKey == null
            ? null
            : await CopyStoredAsync(original.CoverKey, storedKeys, cancellationToken);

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

    private async Task<string?> CopyStoredAsync(string key, List<string> storedKeys, CancellationToken cancellationToken)
    {
        await using var stored = await _storage.OpenReadAsync(key, cancellationToken);
        if (stored == null)
        {
            return null;
        }

        // The object storage needs to know the length, which a stream from the network does not tell
        using var content = new MemoryStream();
        await stored.CopyToAsync(content, cancellationToken);
        content.Position = 0;

        // Same folder and extension: "resources/{guid}.pdf", "covers/{guid}.jpg"
        var newKey = $"{key[..(key.LastIndexOf('/') + 1)]}{Guid.NewGuid():N}{Path.GetExtension(key)}";
        // Remembered before writing: a write that fails halfway may leave a part of the file
        storedKeys.Add(newKey);
        await _storage.SaveAsync(newKey, content, cancellationToken);
        return newKey;
    }

    // The steps of the course's own lessons. Returns how many were left out as not available to the viewer.
    private static int CopySteps(Dictionary<int, (Resource Original, Resource Copy)> copies, ResourceViewer viewer)
    {
        var unavailable = 0;
        foreach (var (original, copy) in copies.Values)
        {
            foreach (var step in original.Steps.OrderBy(s => s.Order).ThenBy(s => s.Id))
            {
                var target = TargetOf(step.Resource, step.Quiz, original.CourseId!.Value, copies, viewer, ref unavailable);
                if (target != null)
                {
                    copy.Steps.Add(new LessonItem
                    {
                        Order = copy.Steps.Count + 1,
                        Resource = target.Own,
                        ResourceId = target.ResourceId,
                        QuizId = target.QuizId,
                        Note = step.Note
                    });
                }
            }
        }

        return unavailable;
    }

    private static int CopyTopics(
        Course source, Course course, Dictionary<int, (Resource Original, Resource Copy)> copies, ResourceViewer viewer)
    {
        var unavailable = 0;
        foreach (var topic in source.Topics.OrderBy(t => t.Order).ThenBy(t => t.Id))
        {
            var copy = new CourseTopic
            {
                Order = topic.Order,
                Title = topic.Title,
                Summary = topic.Summary,
                IsAnnouncements = topic.IsAnnouncements,
                IsHidden = CourseVisibility.HiddenInCopy(topic)
            };

            foreach (var item in topic.Items.OrderBy(i => i.Order).ThenBy(i => i.Id))
            {
                var target = TargetOf(item.Resource, item.Quiz, source.Id, copies, viewer, ref unavailable);
                if (target != null)
                {
                    copy.Items.Add(new CourseItem
                    {
                        Order = copy.Items.Count + 1,
                        Resource = target.Own,
                        ResourceId = target.ResourceId,
                        QuizId = target.QuizId,
                        Note = item.Note,
                        IsHidden = CourseVisibility.HiddenInCopy(item)
                    });
                }
            }

            course.Topics.Add(copy);
        }

        return unavailable;
    }

    // What an item or a step of the copy points to; null when there is nothing to point to
    private static Target? TargetOf(
        Resource? resource, Quiz? quiz, int courseId, Dictionary<int, (Resource Original, Resource Copy)> copies,
        ResourceViewer viewer, ref int unavailable)
    {
        if (resource != null)
        {
            if (resource.CourseId == courseId)
            {
                // Not among the copies only when its file is gone, and then it is named in the result
                return copies.TryGetValue(resource.Id, out var own) ? new Target(own.Copy, null, null) : null;
            }

            // A catalog resource stays a link, unless the viewer may not see it (hidden by its owner since then)
            if (resource.CourseId == null && ResourceVisibility.CanView(resource, viewer))
            {
                return new Target(null, resource.Id, null);
            }

            unavailable++;
            return null;
        }

        // A practice from the catalog stays a link. The course's own practices, exams and assignments are not
        // copied here: they need copies of their questions and settings.
        return quiz is { CourseId: null } ? new Target(null, null, quiz.Id) : null;
    }

    private sealed record Target(Resource? Own, int? ResourceId, int? QuizId);
}
