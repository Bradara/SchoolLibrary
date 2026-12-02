using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Exams;

/// <summary>
/// The teacher's view of a class exam while it is being solved: the unfinished attempts, the answers saved so far
/// (read only) and handing in an attempt the student left open. Only the teacher of the class or an administrator.
/// </summary>
public interface IExamMonitorService
{
    /// <summary>The exam's unfinished attempts, by class number, with how far each student got.</summary>
    Task<ServiceResult<ExamMonitor>> GetMonitorAsync(int examId, string userId, bool isAdministrator);

    /// <summary>
    /// One unfinished attempt with its saved answers graded as they stand (programs are not run). Invalid when
    /// the attempt is already submitted.
    /// </summary>
    Task<ServiceResult<LiveAttemptView>> GetLiveAttemptAsync(int attemptId, string userId, bool isAdministrator);

    /// <summary>
    /// Hands in an unfinished attempt with its saved answers, as the teacher. Invalid when it is already submitted.
    /// </summary>
    Task<ServiceResult<QuizResult>> SubmitAttemptAsync(int attemptId, string userId, bool isAdministrator);

    /// <summary>Hands in every unfinished attempt of the exam with its saved answers. Returns how many.</summary>
    Task<ServiceResult<int>> SubmitAllAsync(int examId, string userId, bool isAdministrator);

    /// <summary>
    /// Lets an unfinished attempt be resumed once from another browser or device (the student enters the
    /// code, name and number again there). Invalid when it is already submitted.
    /// </summary>
    Task<ServiceResult> AllowResumeAsync(int attemptId, string userId, bool isAdministrator);
}
