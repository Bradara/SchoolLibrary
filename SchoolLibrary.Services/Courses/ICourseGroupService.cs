using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>A group of a course; <paramref name="Students"/> counts its students, also those waiting for approval.</summary>
public sealed record CourseGroupView(int Id, string Name, int Students = 0);

/// <summary>
/// The groups of a course: who is in them and what is only for them. For the course's teachers, while it is not archived.
/// </summary>
public interface ICourseGroupService
{
    /// <summary>A new empty group; its name is unique in the course, whatever the case (Conflict).</summary>
    Task<ServiceResult<int>> AddAsync(int courseId, string? name, ResourceViewer viewer);

    Task<ServiceResult> RenameAsync(int groupId, string? name, ResourceViewer viewer);

    /// <summary>
    /// Deletes a group; its students stay in the course without one. A group with topics or items is refused (Conflict):
    /// they would become visible to everybody.
    /// </summary>
    Task<ServiceResult> DeleteAsync(int groupId, ResourceViewer viewer);

    /// <summary>
    /// Puts students (by user id) in a group of the course, or in none (null). Whoever is not a student of the course is
    /// skipped. Returns how many were moved.
    /// </summary>
    Task<ServiceResult<int>> SetStudentsAsync(int courseId, IReadOnlyDictionary<string, int?> groups, ResourceViewer viewer);

    /// <summary>Shows a topic only to these groups of its course; no groups: to everybody.</summary>
    Task<ServiceResult> SetTopicGroupsAsync(int topicId, IReadOnlyCollection<int> groupIds, ResourceViewer viewer);

    /// <summary>The same for an item. The groups of its topic still apply.</summary>
    Task<ServiceResult> SetItemGroupsAsync(int itemId, IReadOnlyCollection<int> groupIds, ResourceViewer viewer);
}
