using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

public class CourseGroupService : ICourseGroupService
{
    public const int MaxGroups = 20;

    private const string GroupNotFound = "Групата не е намерена.";
    private const string OtherGroup = "Избраната група не е от този курс.";
    private const string NameTaken = "В курса вече има група с това име.";

    private readonly ApplicationDbContext _context;

    public CourseGroupService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ServiceResult<int>> AddAsync(int courseId, string? name, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer);
        if (!loaded.Succeeded)
        {
            return ServiceResult<int>.Failure(loaded.Error, loaded.Message!);
        }

        var groups = await _context.CourseGroups.Where(g => g.CourseId == courseId).ToListAsync();
        if (groups.Count >= MaxGroups)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, $"Курсът може да има до {MaxGroups} групи.");
        }

        var group = new CourseGroup { CourseId = courseId };
        var named = SetName(group, name, groups);
        if (!named.Succeeded)
        {
            return ServiceResult<int>.Failure(named.Error, named.Message!);
        }

        _context.CourseGroups.Add(group);
        var saved = await SaveAsync(NameTaken);
        return saved.Succeeded ? ServiceResult<int>.Success(group.Id) : ServiceResult<int>.Failure(saved.Error, saved.Message!);
    }

    public async Task<ServiceResult> RenameAsync(int groupId, string? name, ResourceViewer viewer)
    {
        var loaded = await LoadGroupAsync(groupId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var group = loaded.Value!;
        var others = await _context.CourseGroups.Where(g => g.CourseId == group.CourseId && g.Id != groupId).ToListAsync();
        var named = SetName(group, name, others);
        return named.Succeeded ? await SaveAsync(NameTaken) : named;
    }

    public async Task<ServiceResult> DeleteAsync(int groupId, ResourceViewer viewer)
    {
        var loaded = await LoadGroupAsync(groupId, viewer);
        if (!loaded.Succeeded)
        {
            return loaded;
        }

        var group = loaded.Value!;
        var topics = await _context.CourseTopics.CountAsync(t => t.Groups.Contains(group));
        var items = await _context.CourseItems.CountAsync(i => i.Groups.Contains(group));
        if (topics + items > 0)
        {
            var uses = new[]
            {
                topics == 0 ? null : topics == 1 ? "1 тема" : $"{topics} теми",
                items == 0 ? null : items == 1 ? "1 елемент" : $"{items} елемента"
            };
            return ServiceResult.Failure(ServiceError.Conflict,
                $"Група „{group.Name}“ не може да се изтрие: в курса има {string.Join(" и ", uses.Where(u => u != null))} само за нея. Първо изберете за кого да са.");
        }

        _context.CourseGroups.Remove(group);
        return await SaveAsync($"Група „{group.Name}“ вече се ползва в курса.");
    }

    public async Task<ServiceResult<int>> SetStudentsAsync(
        int courseId, IReadOnlyDictionary<string, int?> groups, ResourceViewer viewer)
    {
        var loaded = await LoadCourseAsync(courseId, viewer);
        if (!loaded.Succeeded)
        {
            return ServiceResult<int>.Failure(loaded.Error, loaded.Message!);
        }

        var wanted = groups.Values.OfType<int>().Distinct().ToList();
        if (await FindAsync(courseId, wanted) == null)
        {
            return ServiceResult<int>.Failure(ServiceError.Invalid, OtherGroup);
        }

        var userIds = groups.Keys.ToList();
        var students = await _context.CourseMembers
            .Where(m => m.CourseId == courseId && m.Role == CourseRole.Student && userIds.Contains(m.UserId))
            .ToListAsync();
        var moved = students.Where(s => s.GroupId != groups[s.UserId]).ToList();
        foreach (var student in moved)
        {
            student.GroupId = groups[student.UserId];
        }

        await _context.SaveChangesAsync();
        return ServiceResult<int>.Success(moved.Count);
    }

    public async Task<ServiceResult> SetTopicGroupsAsync(int topicId, IReadOnlyCollection<int> groupIds, ResourceViewer viewer)
    {
        var topic = await _context.CourseTopics.Include(t => t.Course).FirstOrDefaultAsync(t => t.Id == topicId);
        return topic == null
            ? ServiceResult.Failure(ServiceError.NotFound, "Темата не е намерена.")
            : await SetGroupsAsync(topic.Course, viewer, groupIds, groups => topic.Groups = groups);
    }

    public async Task<ServiceResult> SetItemGroupsAsync(int itemId, IReadOnlyCollection<int> groupIds, ResourceViewer viewer)
    {
        var item = await _context.CourseItems.Include(i => i.Topic).ThenInclude(t => t.Course).FirstOrDefaultAsync(i => i.Id == itemId);
        return item == null
            ? ServiceResult.Failure(ServiceError.NotFound, "Елементът не е намерен.")
            : await SetGroupsAsync(item.Topic.Course, viewer, groupIds, groups => item.Groups = groups);
    }

    private async Task<ServiceResult> SetGroupsAsync(
        Course course, ResourceViewer viewer, IReadOnlyCollection<int> groupIds, Action<List<CourseGroup>> set)
    {
        var allowed = await CourseChecks.CheckAsync(_context, course, viewer, CourseRights.EditsContent, false, course);
        if (!allowed.Succeeded)
        {
            return allowed;
        }

        // An unknown group is refused: skipped, it could leave the content for everybody
        if (await FindAsync(course.Id, groupIds) is not { } groups)
        {
            return ServiceResult.Failure(ServiceError.Invalid, OtherGroup);
        }

        set(groups);
        return await SaveAsync(OtherGroup);
    }

    // ---------- Helpers ----------

    /// <summary>The groups with these ids, or null when one of them is not of the course.</summary>
    private async Task<List<CourseGroup>?> FindAsync(int courseId, IReadOnlyCollection<int> groupIds)
    {
        var ids = groupIds.Distinct().ToList();
        var found = await _context.CourseGroups.Where(g => g.CourseId == courseId && ids.Contains(g.Id)).ToListAsync();
        return found.Count == ids.Count ? found : null;
    }

    private static ServiceResult SetName(CourseGroup group, string? name, IEnumerable<CourseGroup> others)
    {
        var clean = ReaderText.OneLine(name, CourseGroup.MaxNameLength + 1);
        if (clean.Length == 0)
        {
            return ServiceResult.Failure(ServiceError.Invalid, "Въведете име на групата.");
        }

        if (clean.Length > CourseGroup.MaxNameLength)
        {
            return ServiceResult.Failure(ServiceError.Invalid, $"Името на групата може да е до {CourseGroup.MaxNameLength} знака.");
        }

        if (others.Any(g => string.Equals(g.Name, clean, StringComparison.OrdinalIgnoreCase)))
        {
            return ServiceResult.Failure(ServiceError.Conflict, NameTaken);
        }

        group.Name = clean;
        return ServiceResult.Success();
    }

    // The database has the last word when two teachers change the groups at the same moment
    private async Task<ServiceResult> SaveAsync(string conflict)
    {
        try
        {
            await _context.SaveChangesAsync();
            return ServiceResult.Success();
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Failure(ServiceError.Conflict, conflict);
        }
    }

    private async Task<ServiceResult<Course>> LoadCourseAsync(int courseId, ResourceViewer viewer)
    {
        var course = await _context.Courses.FirstOrDefaultAsync(c => c.Id == courseId);
        return course == null
            ? ServiceResult<Course>.Failure(ServiceError.NotFound, CourseChecks.CourseNotFound)
            : await CourseChecks.CheckAsync(_context, course, viewer, CourseRights.ManagesStudents, false, course);
    }

    // With its students, so that deleting it leaves them without a group
    private async Task<ServiceResult<CourseGroup>> LoadGroupAsync(int groupId, ResourceViewer viewer)
    {
        var group = await _context.CourseGroups.Include(g => g.Course).Include(g => g.Members).FirstOrDefaultAsync(g => g.Id == groupId);
        if (group == null)
        {
            return ServiceResult<CourseGroup>.Failure(ServiceError.NotFound, GroupNotFound);
        }

        return await CourseChecks.CheckAsync(_context, group.Course, viewer, CourseRights.ManagesStudents, false, group);
    }
}
