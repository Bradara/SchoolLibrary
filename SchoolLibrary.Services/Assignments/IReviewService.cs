using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Assignments;

/// <summary>
/// The teacher's side of the handed-in work: the list of students, reading, points and comments. The course's
/// teachers review; administrators only read; for everyone else the assignment is not found. Drafts are never shown.
/// </summary>
public interface IReviewService
{
    /// <summary>The course's students by name, with the work that counts, and those who handed in and left.</summary>
    Task<ServiceResult<IReadOnlyList<StudentWorkRow>>> GetStudentsAsync(int assignmentId, ResourceViewer viewer);

    /// <summary>
    /// How many works wait for review in each of the assignments that have such work. The course page asks for the
    /// assignments it already shows to a teacher, so the right to read them is not checked again.
    /// </summary>
    Task<IReadOnlyDictionary<int, int>> GetWaitingAsync(IReadOnlyCollection<int> assignmentIds);

    /// <summary>The student's handed-in work; not found when there is none.</summary>
    Task<ServiceResult<ReviewView>> GetAsync(int assignmentId, string studentUserId, ResourceViewer viewer);

    /// <summary>
    /// Gives points and an optional comment, or changes them. <paramref name="submissionId"/> is the work the teacher
    /// read: a conflict when the student has handed in another one since.
    /// </summary>
    Task<ServiceResult> GradeAsync(int assignmentId, string studentUserId, int submissionId, decimal? points, string? comment, ResourceViewer viewer);

    /// <summary>Returns the work to be corrected; the comment says what to correct. Points already given are taken back.</summary>
    Task<ServiceResult> ReturnAsync(int assignmentId, string studentUserId, int submissionId, string? comment, ResourceViewer viewer);
}
