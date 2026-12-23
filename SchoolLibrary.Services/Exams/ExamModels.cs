using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Exams;

/// <summary>A class with how many exams it has, for the exams panel.</summary>
public record SchoolClassListItem(SchoolClass SchoolClass, int ExamCount);

/// <summary>A teacher's grade scale with the number of exams that use it.</summary>
public record GradeScaleListItem(GradeScale Scale, int ExamCount, int AssignmentCount = 0)
{
    public bool IsUsed => ExamCount + AssignmentCount > 0;

    /// <summary>"2 изпита", "1 изпит и 3 задания", "1 задание".</summary>
    public string UsageText => Usage(ExamCount, AssignmentCount);

    public static string Usage(int exams, int assignments)
    {
        var parts = new List<string>();
        if (exams > 0 || assignments == 0)
        {
            parts.Add(exams == 1 ? "1 изпит" : $"{exams} изпита");
        }

        if (assignments > 0)
        {
            parts.Add(assignments == 1 ? "1 задание" : $"{assignments} задания");
        }

        return string.Join(" и ", parts);
    }
}

/// <summary>What a teacher types for a grade scale: its name and the lowest percentage for a 3, 4, 5 and 6.</summary>
public record GradeScaleInput(string? Name, decimal Three, decimal Four, decimal Five, decimal Six);

/// <summary>
/// What a teacher types when giving a quiz as an exam to a class, or to a course (made in one of its topics, where it
/// becomes an item). The code is generated.
/// </summary>
/// <param name="SchoolClassId">The class; ignored for a course exam.</param>
/// <param name="GradeScaleId">The scale of the exam's teacher for <see cref="GradingMethod.Thresholds"/>; null is the system scale.</param>
/// <param name="CourseTopicId">Set for a course exam: the topic it is made in.</param>
public record ExamAssignmentInput(int QuizId, int? SchoolClassId, int? TimeLimitMinutes, int? MaxLeaves, bool CodeHints = true,
    bool OneQuestionPerPage = true, GradingMethod GradingMethod = GradingMethod.Thresholds, int? GradeScaleId = null,
    int? CourseTopicId = null);

/// <summary>The exam settings a teacher can change after assigning (the quiz and the class stay).</summary>
public record ExamSettingsInput(int? TimeLimitMinutes, int? MaxLeaves, bool CodeHints = true, bool OneQuestionPerPage = true,
    GradingMethod GradingMethod = GradingMethod.Thresholds, int? GradeScaleId = null);

/// <summary>A class exam (with its quiz and class) and its attempt counts, for the exams panel.</summary>
public record ExamAssignmentListItem(ExamAssignment Exam, int SubmittedCount, int InProgressCount);

/// <summary>A class exam with one page of its attempts (submitted and in progress), by class number.</summary>
public record ExamResults(ExamAssignment Exam, PagedResult<QuizAttempt> Attempts);

/// <summary>One student's attempt at a class exam, graded, for the teacher's review.</summary>
public record ExamAttemptReview(QuizAttempt Attempt, QuizResult Result);

/// <summary>
/// An unfinished attempt as the teacher watches it: <paramref name="Answered"/> of <paramref name="QuestionCount"/>
/// questions have a saved answer; <paramref name="Deadline"/> is null without a time limit; <paramref name="LastSeenOn"/>
/// is the last sign of life from the student's page (null before the first save).
/// </summary>
public record LiveAttempt(int Id, string StudentName, string? StudentNumber, DateTime StartedOn, DateTime? Deadline,
    int Answered, int QuestionCount, int LeaveCount, bool Flagged, DateTime? LastSeenOn, bool ResumeAllowed = false);

/// <summary>A class exam with its unfinished attempts (by class number) and how many are already submitted.</summary>
public record ExamMonitor(ExamAssignment Exam, IReadOnlyList<LiveAttempt> Attempts, int SubmittedCount);

/// <summary>An unfinished attempt with its saved answers graded as they stand, for the teacher to look at.</summary>
public record LiveAttemptView(QuizAttempt Attempt, LiveAttempt Progress, QuizResult Draft);

/// <summary>
/// A course exam as its student sees it before starting: the settings that matter to them, and their attempt
/// (<paramref name="Token"/> is null before they start).
/// </summary>
public record CourseExamEntry(int ExamId, string Title, int CourseId, string CourseTitle, int? TimeLimitMinutes,
    int? MaxLeaves, bool IsOpen, bool IsArchived, Guid? Token, bool Submitted, bool ResultsReleased)
{
    /// <summary>Whether the student can start the exam now (no attempt yet, open, course not archived).</summary>
    public bool CanStart => Token == null && IsOpen && !IsArchived;
}
