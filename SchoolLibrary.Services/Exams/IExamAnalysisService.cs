using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Exams;

/// <summary>
/// What the class did not learn, from the submitted attempts of one class exam. Only the teacher of the class or
/// an administrator.
/// </summary>
public interface IExamAnalysisService
{
    Task<ServiceResult<ExamAnalysis>> GetAsync(int examId, string userId, bool isAdministrator);
}

/// <summary>Points earned out of the points possible.</summary>
public readonly record struct PointShare(decimal Points, decimal MaxPoints)
{
    /// <summary>A result below this percentage is weak.</summary>
    public const int WeakBelowPercent = 50;

    public int Percent => QuizGradeScale.Percent(Points, MaxPoints);

    /// <summary>Compared as shown, so a displayed 50% is never marked weak.</summary>
    public bool IsWeak => MaxPoints > 0 && Percent < WeakBelowPercent;
}

/// <summary>The analysis of a class exam: topics and questions with the weakest first, students by class number.</summary>
/// <param name="UnfinishedCount">Attempts not handed in yet; they are left out of the analysis.</param>
/// <param name="PendingCode">Programs still waiting to be checked; those answers are left out.</param>
public record ExamAnalysis(ExamAssignment Exam, IReadOnlyList<TopicAnalysis> Topics, IReadOnlyList<QuestionAnalysis> Questions,
    IReadOnlyList<StudentAnalysis> Students, int UnfinishedCount, int PendingCode)
{
    /// <summary>The mean of the percentages of the students with at least one counted answer.</summary>
    public int AveragePercent
    {
        get
        {
            var counted = Students.Where(s => s.Result.MaxPoints > 0).ToList();
            return counted.Count == 0 ? 0
                : (int)Math.Round(counted.Average(s => (decimal)s.Result.Percent), MidpointRounding.AwayFromZero);
        }
    }
}

/// <summary>
/// A topic is the question bank section a question is in; the questions written straight into the quiz have none
/// (<paramref name="SectionId"/> is null).
/// </summary>
/// <param name="Path">The section with its parents; the name alone for a top-level one.</param>
/// <param name="WeakStudents">How many of the <paramref name="Students"/> asked about the topic are weak in it.</param>
public record TopicAnalysis(int? SectionId, string Name, string Path, PointShare Result, int Questions, int Students, int WeakStudents);

/// <summary>How the class answered one question. The four counts add up to <see cref="Answers"/>.</summary>
public record QuestionAnalysis(Question Question, string Topic, PointShare Result, int Correct, int Partial, int Wrong, int Skipped,
    IReadOnlyList<CommonMistake> Mistakes)
{
    public int Answers => Correct + Partial + Wrong + Skipped;
}

/// <summary>A wrong answer and how many students gave it.</summary>
public record CommonMistake(string Text, int Count);

/// <summary>One student's result over all and by topic (section id, 0 for no topic; missing when not asked).</summary>
public record StudentAnalysis(int AttemptId, string Name, string? Number, PointShare Result, IReadOnlyDictionary<int, PointShare> Topics);
