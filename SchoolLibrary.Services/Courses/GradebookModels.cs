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
/// <param name="ShownFrom">When the students will see it, if it only waits for its time (UTC); <c>IsHidden</c> is true until then.</param>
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
    int Waiting,
    DateTime? ShownFrom = null);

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
    string UserId, string StudentName, bool IsMember, IReadOnlyList<GradebookCell> Cells, decimal? Average)
{
    /// <summary>The average of the marks among the cells, with two decimals; null when there is no mark.</summary>
    public static decimal? AverageOf(IEnumerable<GradebookCell> cells)
    {
        var marks = cells.Where(c => c.Mark != null).Select(c => c.Mark!.Value).ToList();
        return marks.Count == 0 ? null : Math.Round(marks.Average(), 2, MidpointRounding.AwayFromZero);
    }
}

/// <summary>The marks and points of a course: current students by name, then those who left.</summary>
public sealed record CourseGradebook(Course Course, IReadOnlyList<GradebookColumn> Columns, IReadOnlyList<GradebookRow> Rows)
{
    /// <summary>Only the exams or only the assignments; each student's average is of what is left. Null keeps everything.</summary>
    public CourseGradebook Only(GradebookColumnKind? kind)
    {
        if (kind == null)
        {
            return this;
        }

        var kept = Enumerable.Range(0, Columns.Count).Where(i => Columns[i].Kind == kind).ToList();
        return new CourseGradebook(Course, kept.Select(i => Columns[i]).ToList(), Rows.Select(row =>
        {
            var cells = kept.Select(i => row.Cells[i]).ToList();
            return row with { Cells = cells, Average = GradebookRow.AverageOf(cells) };
        }).ToList());
    }
}
