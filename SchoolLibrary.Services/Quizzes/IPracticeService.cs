using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>
/// A signed-in student's saved run of a practice quiz: its questions in order (options in the order first shown),
/// the answers and wrong checks saved so far (question id → value) and, once submitted, the result and how many
/// questions of the quiz are hard for the student (<paramref name="HardCount"/>; 0 before that).
/// <paramref name="ArchivedOn"/> is set when the student has started over since.
/// </summary>
public record PracticeRun(int SessionId, Quiz Quiz, PracticeKind Kind, IReadOnlyList<Question> Questions,
    IReadOnlyDictionary<int, SubmittedAnswer> Answers, IReadOnlyDictionary<int, int> WrongChecks,
    DateTime StartedOn, DateTime UpdatedOn, DateTime? SubmittedOn, QuizResult? Result, int HardCount = 0,
    DateTime? ArchivedOn = null);

/// <summary>One run in a student's own list.</summary>
/// <param name="Answered">How many of the <paramref name="Questions"/> were answered (descriptions are not counted).</param>
public record PracticeRunItem(int SessionId, PracticeKind Kind, DateTime StartedOn, DateTime UpdatedOn, DateTime? SubmittedOn,
    DateTime? ArchivedOn, int Questions, int Answered, decimal Score, decimal MaxScore)
{
    public bool IsSubmitted => SubmittedOn != null;

    public int Percent => QuizGradeScale.Percent(Score, MaxScore);
}

/// <summary>A practice quiz in a student's own list, with their runs of it, the newest first.</summary>
/// <param name="IsOpen">Whether it can still be solved; the results of a quiz taken down stay listed but do not open.</param>
/// <param name="HardCount">How many of its questions are hard for the student now.</param>
public record PracticeQuizItem(int QuizId, string Title, bool IsOpen, int HardCount, IReadOnlyList<PracticeRunItem> Runs)
{
    /// <summary>The run being solved now, with at least one answer; null when there is none.</summary>
    public PracticeRunItem? Unfinished => Runs.FirstOrDefault(r => r.ArchivedOn == null && !r.IsSubmitted);

    /// <summary>The last result over the whole quiz (runs of only the hard questions are not comparable).</summary>
    public PracticeRunItem? Last => Runs.FirstOrDefault(r => r.IsSubmitted && r.Kind == PracticeKind.Full);

    /// <summary>The best result over the whole quiz.</summary>
    public PracticeRunItem? Best => Runs.Where(r => r.IsSubmitted && r.Kind == PracticeKind.Full).MaxBy(r => r.Percent);
}

/// <summary>
/// How far a student has got with one practice quiz, for a list such as a course page: whether a run is being solved
/// (with at least one answer), and the last and best results over the whole quiz (null before the first).
/// </summary>
public record PracticeProgress(bool InProgress, int? LastPercent, int? BestPercent, int Runs)
{
    public bool IsEmpty => !InProgress && LastPercent == null;
}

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

    /// <summary>
    /// The quizzes the student has practised, the latest first, each with its current and archived runs. A run
    /// that was only opened, with nothing answered, is left out.
    /// </summary>
    Task<PagedResult<PracticeQuizItem>> GetOwnAsync(string userId, int page, int pageSize = 10);

    /// <summary>
    /// The student's progress with each of the quizzes (those practised; the others are left out). Only the
    /// student's own runs are read, so nothing is revealed about a quiz they cannot open.
    /// </summary>
    Task<IReadOnlyDictionary<int, PracticeProgress>> GetProgressAsync(string userId, IReadOnlyCollection<int> quizIds);

    /// <summary>
    /// One of the student's own runs. An archived run that was never submitted comes with its answers marked
    /// right or wrong now (programs are not run), while <see cref="PracticeRun.SubmittedOn"/> stays null; the
    /// current unfinished run comes without a result.
    /// </summary>
    Task<ServiceResult<PracticeRun>> GetRunAsync(int sessionId, string userId);
}
