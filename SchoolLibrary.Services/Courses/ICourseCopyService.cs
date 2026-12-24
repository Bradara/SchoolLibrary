using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>Makes a new course from an existing one, for the next school year or another class.</summary>
public interface ICourseCopyService
{
    /// <summary>What <see cref="CopyAsync"/> would copy and what it would leave out. Nothing is written.</summary>
    Task<ServiceResult<CourseCopyPreview>> PreviewAsync(int courseId, ResourceViewer viewer, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies the course for the viewer. A teacher of the course gets all of it, as described below. Another teacher may
    /// copy only a public course whose license allows it, and gets what everybody sees in it now, without the exams, the
    /// assignments and the uploaded files whose own license does not allow copying. The copy of someone else's course
    /// names that course and its author. The new course is private, without a code,
    /// and belongs to the viewer. It has the topics with their items and notes, the subjects and grades, and its own
    /// copy of the course's materials (files and lesson steps included), practices, exams and assignments; what was added
    /// from the catalog stays a link. The exams have new codes, are closed and keep their results hidden; the assignments
    /// are open, without a deadline.
    /// Nothing about the students goes along (the groups are copied empty): no members, announcements, answers or comments. A topic or an item that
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
/// <param name="NotAllowed">The uploaded materials left out because their license does not let another teacher copy them.</param>
public record CourseCopy(
    int CourseId, string Title, IReadOnlyList<string> MissingFiles, int Unavailable, int ClassExams,
    IReadOnlyList<string> SkippedDraws, string? BankSection, IReadOnlyList<string> NotAllowed);

/// <summary>What the teacher reads before confirming; the counts are of the items in the topics of the copy.</summary>
/// <param name="ByOther">The viewer is not a teacher of the course, so only its public content is copied.</param>
/// <param name="Copy">The same result the copy will have, still without a course id.</param>
/// <param name="Groups">The groups that are copied, without their students.</param>
/// <param name="CanArchive">The viewer may archive the old course once the new one is there.</param>
public record CourseCopyPreview(
    int SourceId, string SourceTitle, bool ByOther, string? AuthorName, string? LicenseName,
    int Topics, int Materials, int Practices, int Exams, int Assignments, CourseCopy Copy,
    bool CanArchive = false, int Groups = 0);
