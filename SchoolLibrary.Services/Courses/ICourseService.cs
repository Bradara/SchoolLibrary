using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>Courses, their topics and items. Every call checks the viewer's rights with <see cref="CourseRights"/>.</summary>
public interface ICourseService
{
    /// <summary>
    /// The course as the viewer sees it, or null when they may not see it at all (it is not revealed).
    /// With <paramref name="preview"/> its teachers see it as a student of the course would.
    /// </summary>
    Task<CourseView?> GetAsync(int courseId, ResourceViewer viewer, CoursePreview? preview = null);

    /// <summary>The current settings for the owner's form.</summary>
    Task<ServiceResult<CourseInput>> GetSettingsAsync(int courseId, ResourceViewer viewer);

    /// <summary>Items of one picker tab for a topic, newest first, with those already in the topic marked.</summary>
    Task<ServiceResult<PagedResult<CourseItemCandidate>>> GetCandidatesAsync(
        int topicId, CourseItemSource source, string? search, bool sameSubject, int page, ResourceViewer viewer);

    /// <summary>Creates a private or shared course owned by the viewer; only teachers create courses.</summary>
    Task<ServiceResult<int>> CreateAsync(CourseInput input, ResourceViewer viewer);

    /// <summary>Changes the settings; only the owner, while the course is not archived.</summary>
    Task<ServiceResult> UpdateAsync(int courseId, CourseInput input, ResourceViewer viewer);

    /// <summary>Archives (read-only) or restores the course: the owner or an administrator.</summary>
    Task<ServiceResult> SetArchivedAsync(int courseId, bool archived, ResourceViewer viewer);

    /// <summary>Hides the course from everyone but its teachers, or shows it again: administrators only.</summary>
    Task<ServiceResult> SetHiddenByAdminAsync(int courseId, bool hidden, ResourceViewer viewer);

    /// <summary>
    /// The course and topic a new resource or practice would be made in, when the viewer may edit the course's
    /// content now (NotFound when the course is not seen, Forbidden, Conflict when archived, Invalid when full).
    /// </summary>
    Task<ServiceResult<CourseTopicPlacement>> GetPlacementAsync(int topicId, ResourceViewer viewer);

    /// <summary>What deleting the course would take with it (its own content), for the confirmation: the owner or an administrator.</summary>
    Task<ServiceResult<CourseOwnContent>> GetOwnContentAsync(int courseId, ResourceViewer viewer);

    /// <summary>
    /// Deletes a course with its topics, items, members and its own resources and practices (with their stored
    /// files): the owner or an administrator. A course whose practices were taken as exams is only archived (Conflict).
    /// </summary>
    Task<ServiceResult> DeleteAsync(int courseId, ResourceViewer viewer);

    Task<ServiceResult<int>> AddTopicAsync(int courseId, CourseTopicInput input, ResourceViewer viewer);

    Task<ServiceResult> UpdateTopicAsync(int topicId, CourseTopicInput input, ResourceViewer viewer);

    /// <summary>Moves a topic one place up (negative) or down (positive).</summary>
    Task<ServiceResult> MoveTopicAsync(int topicId, int direction, ResourceViewer viewer);

    /// <summary>Hides the topic or shows it at once; a planned time of showing is dropped.</summary>
    Task<ServiceResult> SetTopicHiddenAsync(int topicId, bool hidden, ResourceViewer viewer);

    /// <summary>
    /// Shows the topic from a time on: until then the students do not know of it, or with <paramref name="showLocked"/>
    /// see only its name and the date (never so for the announcements). A hidden topic stops being hidden and
    /// waits for the time; a time that has passed shows it at once. Null drops the time and leaves a hidden topic hidden.
    /// </summary>
    Task<ServiceResult> SetTopicVisibleFromAsync(int topicId, DateTime? visibleFrom, ResourceViewer viewer, bool showLocked = false);

    /// <summary>Deletes a topic and its items; the resources and quizzes themselves stay.</summary>
    Task<ServiceResult> DeleteTopicAsync(int topicId, ResourceViewer viewer);

    /// <summary>Adds items at the end of a topic; already present targets are skipped. Returns how many were added.</summary>
    Task<ServiceResult<int>> AddItemsAsync(int topicId, IEnumerable<CourseTarget> targets, ResourceViewer viewer);

    Task<ServiceResult> RemoveItemAsync(int itemId, ResourceViewer viewer);

    /// <summary>Moves an item one place up (negative) or down (positive) within its topic.</summary>
    Task<ServiceResult> MoveItemAsync(int itemId, int direction, ResourceViewer viewer);

    /// <summary>Moves an item to the end of another topic of the same course.</summary>
    Task<ServiceResult> MoveItemToTopicAsync(int itemId, int topicId, ResourceViewer viewer);

    /// <summary>Hides the item or shows it at once; a planned time of showing is dropped.</summary>
    Task<ServiceResult> SetItemHiddenAsync(int itemId, bool hidden, ResourceViewer viewer);

    /// <summary>Shows the item from a time on, like <see cref="SetTopicVisibleFromAsync"/>; its topic must be shown too.</summary>
    Task<ServiceResult> SetItemVisibleFromAsync(int itemId, DateTime? visibleFrom, ResourceViewer viewer);

    Task<ServiceResult> SetItemNoteAsync(int itemId, string? note, ResourceViewer viewer);
}
