using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>One announcement as the course page shows it (times in UTC).</summary>
public sealed record CourseAnnouncementView(int Id, string Text, string? AuthorName, DateTime CreatedOn, DateTime? EditedOn);

/// <summary>The announcements in a course's first topic: its teachers write them, whoever reads the course sees them.</summary>
public interface ICourseAnnouncementService
{
    /// <summary>
    /// The announcements for a course page already loaded for its viewer, newest first; empty when that viewer
    /// does not see the announcements topic.
    /// </summary>
    Task<IReadOnlyList<CourseAnnouncementView>> GetForAsync(CourseView course);

    Task<ServiceResult<int>> AddAsync(int courseId, string? text, ResourceViewer viewer);

    /// <summary>Changes the text; any teacher of the course.</summary>
    Task<ServiceResult> UpdateAsync(int id, string? text, ResourceViewer viewer);

    Task<ServiceResult> DeleteAsync(int id, ResourceViewer viewer);
}
