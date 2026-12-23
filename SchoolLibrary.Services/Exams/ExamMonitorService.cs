using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Exams;

public class ExamMonitorService : IExamMonitorService
{
    private readonly ApplicationDbContext _context;
    private readonly IQuizService _quizzes;

    public ExamMonitorService(ApplicationDbContext context, IQuizService quizzes)
    {
        _context = context;
        _quizzes = quizzes;
    }

    public async Task<ServiceResult<ExamMonitor>> GetMonitorAsync(int examId, string userId, bool isAdministrator)
    {
        var exam = await _context.ExamAssignments.AsNoTracking()
            .Include(e => e.Quiz)
            .FirstOrDefaultAsync(e => e.Id == examId);
        if (exam == null)
        {
            return ServiceResult<ExamMonitor>.Failure(ServiceError.NotFound, "Изпитът не е намерен.");
        }

        if (!await ExamPermissions.CanManageAsync(_context, exam, userId, isAdministrator))
        {
            return ServiceResult<ExamMonitor>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        // Only what the list needs: the question texts and options stay in the database
        var rows = await ExamAssignmentService.ByStudent(_context.QuizAttempts.AsNoTracking()
            .Where(a => a.ExamAssignmentId == examId && a.SubmittedOn == null))
            .Select(a => new
            {
                a.Id,
                a.StudentName,
                a.StudentNumber,
                a.StartedOn,
                a.LeaveCount,
                a.Flagged,
                a.LastSeenOn,
                a.ResumeAllowed,
                a.DraftAnswers,
                Questions = a.Questions.Where(q => q.Question.Type != QuestionType.Description).Select(q => q.QuestionId).ToList()
            })
            .ToListAsync();

        var submitted = await _context.QuizAttempts.CountAsync(a => a.ExamAssignmentId == examId && a.SubmittedOn != null);

        var attempts = rows
            .Select(a => new LiveAttempt(a.Id, a.StudentName, a.StudentNumber, a.StartedOn,
                exam.TimeLimitMinutes is int minutes ? a.StartedOn.AddMinutes(minutes) : null,
                Answered(a.DraftAnswers, a.Questions), a.Questions.Count, a.LeaveCount, a.Flagged, a.LastSeenOn,
                a.ResumeAllowed))
            .ToList();

        return ServiceResult<ExamMonitor>.Success(new ExamMonitor(exam, attempts, submitted));
    }

    public async Task<ServiceResult<LiveAttemptView>> GetLiveAttemptAsync(int attemptId, string userId, bool isAdministrator)
    {
        var attempt = await _context.QuizAttempts.AsNoTracking()
            .Include(a => a.Quiz)
            .Include(a => a.ExamAssignment)
            .Include(a => a.Questions.OrderBy(x => x.Order))
                .ThenInclude(aq => aq.Question)
                    .ThenInclude(q => q.Options.OrderBy(o => o.Order))
            .FirstOrDefaultAsync(a => a.Id == attemptId);
        var denied = await CheckAsync(attempt, userId, isAdministrator);
        if (denied != null)
        {
            return ServiceResult<LiveAttemptView>.Failure(denied.Value.Error, denied.Value.Message);
        }

        QuizAttemptResults.ApplyOptionOrder(attempt);

        // The answers as they stand, graded the usual way; programs are not run until the attempt is handed in
        var answers = ExamDraft.Parse(attempt!.DraftAnswers);
        var questions = QuizAttemptResults.SnapshotQuestions(attempt);
        var draft = QuizGrading.Grade(attempt.Quiz, questions, answers) with { Grading = ExamGrading.For(attempt.ExamAssignment) };

        var counted = questions.Where(q => q.Type != QuestionType.Description).Select(q => q.Id).ToList();
        var progress = new LiveAttempt(attempt.Id, attempt.StudentName, attempt.StudentNumber, attempt.StartedOn,
            ExamTiming.Deadline(attempt), Answered(attempt.DraftAnswers, counted), counted.Count, attempt.LeaveCount,
            attempt.Flagged, attempt.LastSeenOn, attempt.ResumeAllowed);

        return ServiceResult<LiveAttemptView>.Success(new LiveAttemptView(attempt, progress, draft));
    }

    public async Task<ServiceResult<QuizResult>> SubmitAttemptAsync(int attemptId, string userId, bool isAdministrator)
    {
        var attempt = await _context.QuizAttempts.AsNoTracking()
            .Include(a => a.ExamAssignment)
            .FirstOrDefaultAsync(a => a.Id == attemptId);
        var denied = await CheckAsync(attempt, userId, isAdministrator);
        if (denied != null)
        {
            return ServiceResult<QuizResult>.Failure(denied.Value.Error, denied.Value.Message);
        }

        return await _quizzes.SubmitDraftAsync(attemptId, AttemptSubmitter.Teacher);
    }

    public async Task<ServiceResult> AllowResumeAsync(int attemptId, string userId, bool isAdministrator)
    {
        var attempt = await _context.QuizAttempts
            .Include(a => a.ExamAssignment)
            .FirstOrDefaultAsync(a => a.Id == attemptId);
        var denied = await CheckAsync(attempt, userId, isAdministrator);
        if (denied != null)
        {
            return ServiceResult.Failure(denied.Value.Error, denied.Value.Message);
        }

        // A course student is signed in and goes on from any device with their profile
        if (attempt!.ExamAssignment!.IsCourseExam)
        {
            return ServiceResult.Failure(ServiceError.Invalid,
                "В изпит от курс ученикът продължава от всяко устройство, щом влезе в профила си.");
        }

        attempt!.ResumeAllowed = true;
        await _context.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<int>> SubmitAllAsync(int examId, string userId, bool isAdministrator)
    {
        var exam = await _context.ExamAssignments.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == examId);
        if (exam == null)
        {
            return ServiceResult<int>.Failure(ServiceError.NotFound, "Изпитът не е намерен.");
        }

        if (!await ExamPermissions.CanManageAsync(_context, exam, userId, isAdministrator))
        {
            return ServiceResult<int>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        var ids = await _context.QuizAttempts
            .Where(a => a.ExamAssignmentId == examId && a.SubmittedOn == null)
            .Select(a => a.Id)
            .ToListAsync();

        var submitted = 0;
        foreach (var id in ids)
        {
            if ((await _quizzes.SubmitDraftAsync(id, AttemptSubmitter.Teacher)).Succeeded)
            {
                submitted++;
            }
        }

        return ServiceResult<int>.Success(submitted);
    }

    // Not found, not the teacher's, or already handed in; null when the teacher may act on the unfinished attempt
    private async Task<(ServiceError Error, string Message)?> CheckAsync(QuizAttempt? attempt, string userId, bool isAdministrator)
    {
        if (attempt?.ExamAssignment == null)
        {
            return (ServiceError.NotFound, "Опитът не е намерен.");
        }

        if (!await ExamPermissions.CanManageAsync(_context, attempt.ExamAssignment, userId, isAdministrator))
        {
            return (ServiceError.Forbidden, "Нямате права за това действие.");
        }

        if (attempt.SubmittedOn != null)
        {
            return (ServiceError.Invalid, "Опитът вече е предаден.");
        }

        return null;
    }

    // How many of the counted questions have a saved answer
    private static int Answered(string? draft, IReadOnlyCollection<int> questionIds)
    {
        var answers = ExamDraft.Parse(draft);
        return questionIds.Count(answers.ContainsKey);
    }
}
