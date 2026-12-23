using SchoolLibrary.Data.Enums;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>Creates and manages quizzes and their questions (the teacher-facing authoring side).</summary>
public interface IQuizService
{
    /// <summary>A quiz with its questions and options (ordered), or null when it does not exist.</summary>
    Task<Quiz?> GetByIdAsync(int id);

    /// <summary>
    /// One page of quizzes for management, newest first. A null <paramref name="ownerId"/> returns every
    /// quiz (for an administrator); otherwise only that teacher's quizzes.
    /// </summary>
    Task<PagedResult<QuizListItem>> GetManagedAsync(string? ownerId, int page, int pageSize = 10);

    /// <summary>Creates a quiz owned by the teacher. An exam gets a unique code. Fails on invalid input.</summary>
    Task<ServiceResult<Quiz>> CreateAsync(QuizInput input, string ownerId);

    /// <summary>Changes a quiz's details. Fails when missing, not allowed, invalid, or the mode change is blocked by existing attempts.</summary>
    Task<ServiceResult<Quiz>> UpdateAsync(int id, QuizInput input, string userId, bool isAdministrator);

    /// <summary>Deletes a quiz with its questions and attempts. Fails when missing or not allowed.</summary>
    Task<ServiceResult<Quiz>> DeleteAsync(int id, string userId, bool isAdministrator);

    /// <summary>Publishes or unpublishes a quiz. Publishing needs at least one question. Fails when missing or not allowed.</summary>
    Task<ServiceResult<Quiz>> SetPublishedAsync(int id, bool published, string userId, bool isAdministrator);

    /// <summary>Adds a question with its options. Fails when the quiz is missing, not allowed, already has attempts, or the input is invalid.</summary>
    Task<ServiceResult<Question>> AddQuestionAsync(int quizId, QuestionInput input, string userId, bool isAdministrator);

    /// <summary>A question with its quiz and options (ordered), or null when it does not exist.</summary>
    Task<Question?> GetQuestionAsync(int questionId);

    /// <summary>Replaces a question's text and options. Fails when it is missing, not allowed, the quiz already has attempts, or the input is invalid.</summary>
    Task<ServiceResult<Question>> UpdateQuestionAsync(int questionId, QuestionInput input, string userId, bool isAdministrator);

    /// <summary>Removes a question. Fails when it is missing, not allowed, or the quiz already has attempts.</summary>
    Task<ServiceResult<Question>> DeleteQuestionAsync(int questionId, string userId, bool isAdministrator);

    /// <summary>One page of published practice quizzes to browse, each with its question count (not a course's own).</summary>
    Task<PagedResult<QuizListItem>> GetPublishedPracticeAsync(int page, int pageSize = 10);

    /// <summary>
    /// A published practice quiz with its questions resolved for this run (random draws fixed). Fails
    /// when the quiz is missing, an exam, unpublished, or a course's practice the viewer may not open.
    /// </summary>
    /// <param name="seed">
    /// The same seed gives the same questions in the same order while the quiz is not edited, so a student can
    /// come back to a practice; null draws anew.
    /// </param>
    Task<ServiceResult<PracticeSet>> GetPracticeSetAsync(int id, int? seed = null, ResourceViewer? viewer = null);

    /// <summary>
    /// Grades answers to a published practice quiz against the questions the student was shown (carried
    /// back as <paramref name="questionIds"/>). Fails when the quiz is missing, an exam, or unpublished.
    /// </summary>
    /// <param name="wrongChecks">Question id → wrong checks made while practising (sent back by the page).</param>
    Task<ServiceResult<QuizResult>> GradePracticeAsync(int quizId, IReadOnlyCollection<int> questionIds,
        IReadOnlyDictionary<int, SubmittedAnswer> answers, IReadOnlyDictionary<int, int>? wrongChecks = null,
        ResourceViewer? viewer = null);

    /// <summary>
    /// The exam behind a code (a class exam, open or closed, or a published exam-mode quiz), for the
    /// first entry step. Fails when no exam has the code.
    /// </summary>
    Task<ServiceResult<ExamEntry>> FindExamAsync(string code);

    /// <summary>
    /// Starts (or resumes) an exam entered by its code.
    /// For a class exam the number in the class (1–99) is required and identifies the student: the same
    /// number and name resume the attempt or return the submitted one (to see the result); the same
    /// number with another name is refused; a closed exam accepts no new attempts.
    /// For an exam-mode quiz, a student who already submitted is blocked and an unfinished attempt for
    /// the same name and number is resumed. Fails when the code is unknown or the name is missing.
    /// An unfinished attempt is resumed only from the browser it was started in (its token is among
    /// <paramref name="knownTokens"/>, the attempts this browser has started) or once after the teacher
    /// allowed it (<see cref="QuizAttempt.ResumeAllowed"/>); otherwise a classmate who knows the name and
    /// number could take it over. Without <paramref name="knownTokens"/> the browser knows no attempts.
    /// </summary>
    Task<ServiceResult<QuizAttempt>> StartExamAsync(string code, string studentName, string? studentNumber,
        IReadOnlyCollection<Guid>? knownTokens = null);

    /// <summary>An exam attempt with its quiz, questions and options, found by its token, or null.</summary>
    Task<QuizAttempt?> GetExamAttemptAsync(Guid token);

    /// <summary>
    /// Grades and stores an exam attempt. Resubmitting an already-submitted attempt returns the stored
    /// result unchanged. Fails when the token is unknown.
    /// </summary>
    Task<ServiceResult<QuizResult>> SubmitExamAsync(Guid token, IReadOnlyDictionary<int, SubmittedAnswer> answers);

    /// <summary>
    /// Saves the answers of an unfinished exam attempt as its draft (only the questions it was given) and notes
    /// that the page is still open. Takes nothing once the attempt is submitted, flagged or out of time (plus
    /// the grace period). Fails when the token is unknown.
    /// </summary>
    Task<ServiceResult<DraftState>> SaveDraftAsync(Guid token, IReadOnlyDictionary<int, SubmittedAnswer> answers);

    /// <summary>
    /// Submits an unfinished attempt with its saved draft, on behalf of <paramref name="submittedBy"/> (no lateness
    /// is recorded). Returns the stored result when it is already submitted; fails when the attempt is unknown.
    /// No permission check: callers check who may do it.
    /// </summary>
    Task<ServiceResult<QuizResult>> SubmitDraftAsync(int attemptId, AttemptSubmitter submittedBy);

    /// <summary>
    /// Submits, with their drafts, the unfinished attempts whose time limit ran out more than
    /// <see cref="ExamTiming.AutoSubmitDelaySeconds"/> before <paramref name="now"/>. Returns how many were submitted.
    /// </summary>
    Task<int> SubmitExpiredAsync(DateTime now, int max = 50);

    /// <summary>The graded result of a submitted exam attempt. Fails when the token is unknown or not yet submitted.</summary>
    Task<ServiceResult<QuizResult>> GetExamResultAsync(Guid token);

    /// <summary>
    /// Records that the student left the exam tab/window. Increments the leave count and, once the
    /// exam's allowance is exceeded, flags the attempt and asks the client to submit. Fails when the
    /// token is unknown.
    /// </summary>
    Task<ServiceResult<ProctorStatus>> RecordLeaveAsync(Guid token);

    /// <summary>
    /// A quiz with one page of its submitted attempts, for the owner (or an administrator) to review.
    /// Fails when the quiz is missing or the requester may not manage it.
    /// </summary>
    Task<ServiceResult<QuizReview>> GetReviewAsync(int quizId, string userId, bool isAdministrator, int page, int pageSize = 20);
}
