using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>Makes a new course from an existing one, for the next school year or another class.</summary>
public interface ICourseCopyService
{
    /// <summary>
    /// Copies the course for the viewer, who must be a teacher of it. The new course is private, without a code,
    /// and belongs to the viewer. It has the topics with their items and notes, the subjects and grades, and its own
    /// copy of the course's materials (files and lesson steps included), practices, exams and assignments; what was added
    /// from the catalog stays a link. The exams have new codes, are closed and keep their results hidden; the assignments
    /// are open, without a deadline.
    /// Nothing about the students goes along: no members, announcements, answers or comments. A topic or an item that
    /// had a chosen time of showing is hidden in the copy, because the time belongs to the old course.
    /// </summary>
    Task<ServiceResult<CourseCopy>> CopyAsync(int courseId, ResourceViewer viewer, CancellationToken cancellationToken = default);
}

/// <summary>The new course and what could not go into it.</summary>
/// <param name="MissingFiles">What was left out because its file is gone from the storage, in words for the teacher.</param>
/// <param name="Unavailable">How many items and lesson steps point to something the viewer may not see.</param>
/// <param name="ClassExams">How many items and lesson steps are exams of a school class, which stay with that class.</param>
/// <param name="SkippedDraws">The quizzes that lost a random draw, because it was from another teacher's question bank.</param>
/// <param name="BankSection">
/// The new section of the viewer's bank with copies of another teacher's questions, or null when none were needed.
/// </param>
public record CourseCopy(
    int CourseId, string Title, IReadOnlyList<string> MissingFiles, int Unavailable, int ClassExams,
    IReadOnlyList<string> SkippedDraws, string? BankSection);
