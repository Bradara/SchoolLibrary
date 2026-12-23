using SchoolLibrary.Data.Common;

namespace SchoolLibrary.Services.Lessons;

/// <summary>What a lesson step points at.</summary>
public enum LessonStepKind
{
    Resource,
    Quiz,
    Exam
}

/// <summary>Where the teacher picks items to add: the four tabs of the picker.</summary>
public enum LessonCandidateSource
{
    /// <summary>Free resources (links) visible to the teacher.</summary>
    Free,

    /// <summary>Uploaded materials visible to the teacher.</summary>
    Uploads,

    /// <summary>The teacher's own practice quizzes.</summary>
    Quizzes,

    /// <summary>The teacher's own class exams.</summary>
    Exams
}

/// <summary>An item to add to a lesson.</summary>
public sealed record LessonTarget(LessonStepKind Kind, int Id);

/// <summary>One step of a lesson as the viewer sees it.</summary>
/// <param name="ItemId">The <c>LessonItem</c> id (for editing).</param>
/// <param name="Number">Position in the path; the lesson itself is 1, so steps start at 2.</param>
/// <param name="IsAvailable">False when the teacher can no longer see the linked resource (shown only to the teacher, to remove it).</param>
/// <param name="HiddenFromStudents">Shown to the teacher: students do not see this step (unpublished quiz, resource not for students).</param>
/// <param name="IsClosed">An exam that does not accept new attempts.</param>
public sealed record LessonStep(
    int ItemId,
    int Number,
    LessonStepKind Kind,
    int TargetId,
    string Title,
    string Icon,
    string Label,
    string? Note,
    bool IsAvailable = true,
    bool HiddenFromStudents = false,
    bool IsClosed = false,
    string? ClassName = null,
    bool IsCourseExam = false);

/// <summary>A lesson with its steps, filtered for the viewer.</summary>
public sealed record LessonPath(int LessonId, string LessonTitle, string LessonIcon, bool CanEdit, IReadOnlyList<LessonStep> Steps)
{
    /// <summary>All stops of the path: the lesson itself first (number 1), then its steps.</summary>
    public int Count => Steps.Count + 1;

    /// <summary>The step that points at the given item, or null.</summary>
    public LessonStep? Find(LessonStepKind kind, int targetId) =>
        Steps.FirstOrDefault(s => s.Kind == kind && s.TargetId == targetId && s.IsAvailable);
}

/// <summary>An item the teacher can add, shown in the picker.</summary>
public sealed record LessonCandidate(LessonStepKind Kind, int Id, string Title, string Detail, string Icon, bool AlreadyAdded);

/// <summary>Icons and labels of quiz and exam steps (resources use <see cref="ResourceMedia"/>).</summary>
public static class LessonStepLooks
{
    public const string QuizIcon = "bi-pencil-square";
    public const string QuizLabel = "Упражнение";
    public const string ExamIcon = "bi-mortarboard";
    public const string ExamLabel = "Изпит";
    public const string LessonIcon = "bi-easel";
    public const string LessonLabel = "Урок";
}
