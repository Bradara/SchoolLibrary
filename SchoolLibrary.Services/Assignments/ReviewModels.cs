using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Assignments;

/// <summary>A student in the teacher's list for an assignment.</summary>
/// <param name="IsMember">False for someone who handed in work and then left the course.</param>
/// <param name="Last">The work that counts (without its text and files); null when nothing was handed in.</param>
public sealed record StudentWorkRow(string UserId, string StudentName, bool IsMember, AssignmentSubmission? Last);

/// <summary>A student's work for the teacher to read and review.</summary>
/// <param name="Assignment">With the course and the attached files.</param>
/// <param name="Work">What was handed in, oldest first, with the files; never empty.</param>
/// <param name="CanReview">False for administrators and in an archived course: they only read.</param>
/// <param name="NextWaitingUserId">The next student whose work waits for review, or null.</param>
/// <param name="Waiting">How many works wait for review, this one included.</param>
public sealed record ReviewView(
    Assignment Assignment,
    string StudentUserId,
    string StudentName,
    IReadOnlyList<AssignmentSubmission> Work,
    bool CanReview,
    string? NextWaitingUserId,
    int Waiting)
{
    /// <summary>The work that counts and is reviewed.</summary>
    public AssignmentSubmission Last => Work[^1];
}
