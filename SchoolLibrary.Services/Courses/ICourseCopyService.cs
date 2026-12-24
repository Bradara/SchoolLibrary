using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>Makes a new course from an existing one, for the next school year or another class.</summary>
public interface ICourseCopyService
{
    /// <summary>
    /// Copies the course for the viewer, who must be a teacher of it. The new course is private, without a code,
    /// and belongs to the viewer. It has the topics with their items and notes, the subjects and grades, and its own
    /// copy of the course's materials (files and lesson steps included); what was added from the catalog stays a link.
    /// Nothing about the students goes along: no members, announcements, answers or comments. A topic or an item that
    /// had a chosen time of showing is hidden in the copy, because the time belongs to the old course.
    /// </summary>
    Task<ServiceResult<CourseCopy>> CopyAsync(int courseId, ResourceViewer viewer, CancellationToken cancellationToken = default);
}

/// <summary>
/// The new course and what could not go into it: <paramref name="MissingFiles"/> are the titles of uploaded materials
/// whose file is gone from the storage, <paramref name="Unavailable"/> counts the items and lesson steps that point to
/// something the viewer may not see.
/// </summary>
public record CourseCopy(int CourseId, string Title, IReadOnlyList<string> MissingFiles, int Unavailable);
