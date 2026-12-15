using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>
/// A signed-in student's saved run of a practice quiz: its questions in order (options in the order first shown),
/// the answers and wrong checks saved so far (question id → value) and, once submitted, the result and how many
/// questions of the quiz are hard for the student (<paramref name="HardCount"/>; 0 before that).
/// </summary>
public record PracticeRun(int SessionId, Quiz Quiz, PracticeKind Kind, IReadOnlyList<Question> Questions,
    IReadOnlyDictionary<int, SubmittedAnswer> Answers, IReadOnlyDictionary<int, int> WrongChecks,
    DateTime StartedOn, DateTime UpdatedOn, DateTime? SubmittedOn, QuizResult? Result, int HardCount = 0);

/// <summary>What became of answers sent to be saved.</summary>
public enum PracticeSaveState
{
    Saved,

    /// <summary>The run was already submitted (on another page); its answers do not change.</summary>
    Submitted,

    /// <summary>The student started over on another page, so this run is closed.</summary>
    Archived
}

/// <summary>
/// The practice runs of signed-in students, kept in their profile. A student reaches only their own runs; a
/// visitor who is not signed in practises through <see cref="IQuizService"/> and nothing is stored for them.
/// </summary>
public interface IPracticeService
{
    /// <summary>
    /// The student's current run of a published practice quiz, submitted or not; a new one is started when there
    /// is none. A quiz without questions gives a run with <c>SessionId</c> 0, which is not stored.
    /// </summary>
    Task<ServiceResult<PracticeRun>> GetOrStartAsync(int quizId, string userId);

    /// <summary>Saves the answers of an unfinished run; answers to questions outside it are dropped.</summary>
    Task<ServiceResult<PracticeSaveState>> SaveAsync(int sessionId, string userId,
        IReadOnlyDictionary<int, SubmittedAnswer> answers, IReadOnlyDictionary<int, int>? wrongChecks = null);

    /// <summary>
    /// Grades the run and stores the points of every question. A run already submitted keeps its result, which is
    /// returned. When the sandbox server cannot be reached, the answers are saved but the run stays unfinished.
    /// </summary>
    Task<ServiceResult<QuizResult>> SubmitAsync(int sessionId, string userId,
        IReadOnlyDictionary<int, SubmittedAnswer> answers, IReadOnlyDictionary<int, int>? wrongChecks = null);

    /// <summary>
    /// Archives the current run and starts a new one with a new draw of questions. A run nothing was answered in
    /// is dropped instead, and only the newest archived runs of the quiz are kept. The random draws of the new run
    /// prefer the questions that are hard for the student or new to them.
    /// </summary>
    /// <param name="kind">
    /// <see cref="PracticeKind.HardOnly"/> makes a run of only the hard questions of the quiz; refused, with the
    /// current run untouched, when there are none.
    /// </param>
    Task<ServiceResult<PracticeRun>> RestartAsync(int quizId, string userId, PracticeKind kind = PracticeKind.Full);
}
