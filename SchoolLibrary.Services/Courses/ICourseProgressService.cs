using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Services.Courses;

/// <summary>One exam or assignment of the course for the student who reads the page.</summary>
/// <param name="ItemId">The visible item in the course, or null when it is hidden now and only the student's work is left.</param>
/// <param name="Cell">Without points and mark while the results of an exam are not released.</param>
/// <param name="AwaitsRelease">An exam handed in, whose results the teacher has not released.</param>
/// <param name="HasDraft">Whether an assignment is started and not handed in.</param>
/// <param name="CanDo">Whether the student can still hand something in (what was handed in already is not counted).</param>
public sealed record CourseProgressWork(
    GradebookColumn Column, int? ItemId, GradebookCell Cell, bool AwaitsRelease, bool HasDraft, bool CanDo)
{
    public bool IsHandedIn => Cell.State is GradebookState.Waiting or GradebookState.Checking or GradebookState.Graded;
}

/// <summary>One practice of the course; <paramref name="Progress"/> is null when the student has not started it.</summary>
public sealed record CourseProgressPractice(int QuizId, int ItemId, string Title, string TopicTitle, PracticeProgress? Progress)
{
    public bool IsSolved => Progress?.LastPercent != null;
}

/// <summary>What one student has done in a course: only their own work, in the order of the course.</summary>
/// <param name="Average">The average of the marks the student sees, or null without marks.</param>
public sealed record CourseProgress(
    CourseView Course, IReadOnlyList<CourseProgressWork> Works, IReadOnlyList<CourseProgressPractice> Practices, decimal? Average)
{
    /// <summary>What is still to be done: the nearest deadline first, then what has no deadline.</summary>
    public IReadOnlyList<CourseProgressWork> ToDo { get; } =
        Works.Where(w => w.CanDo).OrderBy(w => w.Column.DueOn ?? DateTime.MaxValue).ToList();
}

/// <summary>The student's own page in a course.</summary>
public interface ICourseProgressService
{
    /// <summary>For an active student of the course; its teachers have the gradebook.</summary>
    Task<ServiceResult<CourseProgress>> GetAsync(int courseId, ResourceViewer viewer);
}
