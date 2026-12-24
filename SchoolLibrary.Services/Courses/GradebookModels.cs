using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Courses;

public enum GradebookColumnKind
{
    Exam,
    Assignment
}

/// <summary>Where a student is with one exam or assignment.</summary>
public enum GradebookState
{
    /// <summary>Nothing handed in and still possible (a draft of an assignment is not told to the teacher).</summary>
    NotStarted,

    /// <summary>An exam that is being taken.</summary>
    InProgress,

    /// <summary>Handed in and waiting for the teacher.</summary>
    Waiting,

    /// <summary>An exam handed in, with programs that are still being checked: its points are not final.</summary>
    Checking,

    /// <summary>Returned by the teacher to be corrected.</summary>
    Returned,

    /// <summary>Has points.</summary>
    Graded,

    /// <summary>Nothing handed in by the deadline, or before the exam was closed. Does not count as a 2.</summary>
    Missing
}

/// <summary>An exam or assignment of the course.</summary>
/// <param name="TopicTitle">The first topic it is in; null when it is in none.</param>
/// <param name="IsHidden">Whether the students do not see it in any topic.</param>
/// <param name="Grading">How points become a mark; null for an assignment that gives only points.</param>
/// <param name="DueOn">The deadline of an assignment.</param>
/// <param name="ResultsReleased">Whether the students see their points (always for assignments).</param>
/// <param name="Average">The average mark of the current students, or null without marks.</param>
/// <param name="Waiting">How many works wait for the teacher.</param>
public sealed record GradebookColumn(
    GradebookColumnKind Kind,
    int Id,
    string Title,
    string? TopicTitle,
    bool IsHidden,
    ExamGrading? Grading,
    DateTime? DueOn,
    bool ResultsReleased,
    decimal? Average,
    int Waiting);

/// <summary>One student and one column.</summary>
/// <param name="WorkId">The attempt or the submission shown; null when there is none.</param>
/// <param name="Points">Only when <see cref="GradebookState.Graded"/>.</param>
/// <param name="Mark">The mark by the column's grading; null without one.</param>
/// <param name="IsLate">Whether the work was handed in after the deadline or the time limit.</param>
public sealed record GradebookCell(
    GradebookState State, int? WorkId = null, decimal? Points = null, decimal? MaxPoints = null, decimal? Mark = null, bool IsLate = false);

/// <summary>One student; the cells are in the order of the columns.</summary>
/// <param name="IsMember">False for a student who handed in work and left the course.</param>
/// <param name="Average">The average of the marks, or null without marks.</param>
public sealed record GradebookRow(
    string UserId, string StudentName, bool IsMember, IReadOnlyList<GradebookCell> Cells, decimal? Average);

/// <summary>The marks and points of a course: current students by name, then those who left.</summary>
public sealed record CourseGradebook(Course Course, IReadOnlyList<GradebookColumn> Columns, IReadOnlyList<GradebookRow> Rows);
