using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Assignments;

/// <summary>How far a student got with an assignment, for the course page.</summary>
/// <param name="HasDraft">Something is written but not handed in.</param>
/// <param name="Status">The state of the last handed-in work; null when nothing was handed in.</param>
/// <param name="Points">The points, for graded work.</param>
public sealed record SubmissionState(bool HasDraft, SubmissionStatus? Status, decimal? Points, int MaxPoints);

/// <summary>An assignment for one of its students, with everything they wrote for it.</summary>
/// <param name="Assignment">With the course and the attached files.</param>
/// <param name="Draft">What the student is working on now, with its files; null when nothing is started.</param>
/// <param name="Work">What was handed in, oldest first, with the files and the teacher's comments.</param>
/// <param name="Refusal">Why nothing can be handed in now, or null when it can.</param>
public sealed record StudentAssignmentView(
    Assignment Assignment,
    AssignmentSubmission? Draft,
    IReadOnlyList<AssignmentSubmission> Work,
    string? Refusal)
{
    /// <summary>The work that counts.</summary>
    public AssignmentSubmission? Last => Work.Count == 0 ? null : Work[^1];

    public bool CanWork => Refusal == null;

    /// <summary>Whether handing in now takes the place of work the teacher has not looked at yet.</summary>
    public bool Replaces => CanWork && Last?.Status == SubmissionStatus.Submitted;
}
