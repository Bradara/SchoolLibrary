using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Exams;

public class CourseExamService : ICourseExamService
{
    public const string NotFoundMessage = "Изпитът не е намерен.";
    public const string ForTeachersMessage = "Изпитът е за учениците на курса. Решенията им са в „Изпити“.";
    public const string NotStudentMessage = "Изпитът е само за учениците, записани в курса.";

    private readonly ApplicationDbContext _context;
    private readonly IQuizItemService _items;

    public CourseExamService(ApplicationDbContext context, IQuizItemService items)
    {
        _context = context;
        _items = items;
    }

    public async Task<ServiceResult<CourseExamEntry>> GetEntryAsync(int examId, string userId)
    {
        var found = await FindAsync(examId, userId);
        if (!found.Succeeded)
        {
            return ServiceResult<CourseExamEntry>.Failure(found.Error, found.Message!);
        }

        var (exam, attempt) = found.Value;
        return ServiceResult<CourseExamEntry>.Success(new CourseExamEntry(exam.Id, exam.Quiz.Title, exam.CourseId!.Value,
            exam.Course!.Title, exam.TimeLimitMinutes, exam.MaxLeaves, exam.IsOpen, exam.Course.ArchivedOn != null,
            attempt?.Token, attempt?.SubmittedOn != null, exam.ResultsReleased));
    }

    public async Task<ServiceResult<QuizAttempt>> StartAsync(int examId, string userId)
    {
        var found = await FindAsync(examId, userId);
        if (!found.Succeeded)
        {
            return ServiceResult<QuizAttempt>.Failure(found.Error, found.Message!);
        }

        var (exam, existing) = found.Value;
        if (existing != null)
        {
            // The student is signed in, so an unfinished attempt goes on from any device
            return ServiceResult<QuizAttempt>.Success(existing);
        }

        if (exam.Course!.ArchivedOn != null)
        {
            return ServiceResult<QuizAttempt>.Failure(ServiceError.Conflict, "Курсът е архивиран.");
        }

        if (!exam.IsOpen)
        {
            return ServiceResult<QuizAttempt>.Failure(ServiceError.Conflict, "Изпитът е затворен.");
        }

        var served = await _items.ResolveAsync(exam.QuizId);
        if (served.Count == 0)
        {
            return ServiceResult<QuizAttempt>.Failure(ServiceError.Invalid, "Изпитът още няма въпроси.");
        }

        var user = await _context.Users.AsNoTracking().FirstAsync(u => u.Id == userId);
        var attempt = new QuizAttempt
        {
            Token = Guid.NewGuid(),
            QuizId = exam.QuizId,
            ExamAssignmentId = exam.Id,
            UserId = userId,
            StudentName = StudentName(user),
            StartedOn = DateTime.UtcNow,
            Score = 0,
            MaxScore = served.Sum(QuizGrading.MaxPoints)
        };

        var order = 0;
        foreach (var question in served)
        {
            attempt.Questions.Add(new AttemptQuestion { QuestionId = question.Id, Order = ++order });
        }

        _context.QuizAttempts.Add(attempt);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Started twice at once (two tabs): the unique index lets one through, and that one goes on
            _context.ChangeTracker.Clear();
            var first = await _context.QuizAttempts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.ExamAssignmentId == exam.Id && a.UserId == userId);
            return first != null
                ? ServiceResult<QuizAttempt>.Success(first)
                : ServiceResult<QuizAttempt>.Failure(ServiceError.Conflict, "Опитай отново.");
        }

        return ServiceResult<QuizAttempt>.Success(attempt);
    }

    // The exam with its course, and the student's attempt; only for an active student of a course they see. Without an
    // attempt the exam must also be in a visible item of a visible topic (a hidden exam cannot be started)
    private async Task<ServiceResult<(ExamAssignment Exam, QuizAttempt? Attempt)>> FindAsync(int examId, string userId)
    {
        var exam = await _context.ExamAssignments.AsNoTracking()
            .Include(e => e.Quiz)
            .FirstOrDefaultAsync(e => e.Id == examId && e.CourseId != null);
        if (exam?.Course == null)
        {
            return NotFound();
        }

        var role = await CourseChecks.RoleAsync(_context, exam.Course, PracticeAccess.ForUser(userId));
        if (!CourseRights.CanSeeCourse(role))
        {
            return NotFound();
        }

        if (role != CourseViewerRole.Student)
        {
            return ServiceResult<(ExamAssignment, QuizAttempt?)>.Failure(ServiceError.Forbidden,
                CourseRights.SeesHidden(role) ? ForTeachersMessage : NotStudentMessage);
        }

        var attempt = await _context.QuizAttempts
            .FirstOrDefaultAsync(a => a.ExamAssignmentId == examId && a.UserId == userId);
        if (attempt == null)
        {
            var reachable = await _context.CourseItems.Where(CourseVisibility.ShownItem(userId))
                .AnyAsync(i => i.ExamAssignmentId == examId && i.Topic.CourseId == exam.CourseId);
            if (!reachable)
            {
                return NotFound();
            }
        }

        return ServiceResult<(ExamAssignment, QuizAttempt?)>.Success((exam, attempt));
    }

    private static ServiceResult<(ExamAssignment Exam, QuizAttempt? Attempt)> NotFound() =>
        ServiceResult<(ExamAssignment, QuizAttempt?)>.Failure(ServiceError.NotFound, NotFoundMessage);

    // The name from the profile, as the teacher knows the student (cut to the column's length)
    private static string StudentName(ApplicationUser user)
    {
        var name = string.Join(' ', user.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0)
        {
            name = user.Email ?? user.UserName ?? "Ученик";
        }

        return name.Length <= QuizService.MaxStudentNameLength ? name : name[..QuizService.MaxStudentNameLength];
    }
}
