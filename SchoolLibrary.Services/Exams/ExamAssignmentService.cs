using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Services.Exams;

public class ExamAssignmentService : IExamAssignmentService
{
    public const int MaxPageSize = 100;

    private readonly ApplicationDbContext _context;

    public ExamAssignmentService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<ExamAssignmentListItem>> GetForOwnerAsync(string? ownerId, int? schoolClassId = null, int? courseId = null)
    {
        var query = _context.ExamAssignments.AsNoTracking()
            .Include(e => e.Quiz)
            .ManagedBy(ownerId, ownerId == null);
        if (schoolClassId != null)
        {
            query = query.Where(e => e.SchoolClassId == schoolClassId);
        }

        if (courseId != null)
        {
            query = query.Where(e => e.CourseId == courseId);
        }

        var exams = await query
            .OrderByDescending(e => e.CreatedOn)
            .ThenByDescending(e => e.Id)
            .ToListAsync();

        // Counts are loaded separately (grouped), so the in-memory provider used by the tests can run them
        var ids = exams.Select(e => e.Id).ToList();
        var counts = await _context.QuizAttempts
            .Where(a => a.ExamAssignmentId != null && ids.Contains(a.ExamAssignmentId.Value))
            .GroupBy(a => new { Id = a.ExamAssignmentId!.Value, Submitted = a.SubmittedOn != null })
            .Select(g => new { g.Key.Id, g.Key.Submitted, Count = g.Count() })
            .ToListAsync();

        return exams
            .Select(e => new ExamAssignmentListItem(
                e,
                counts.Where(c => c.Id == e.Id && c.Submitted).Sum(c => c.Count),
                counts.Where(c => c.Id == e.Id && !c.Submitted).Sum(c => c.Count)))
            .ToList();
    }

    public async Task<IReadOnlyList<Quiz>> GetAssignableQuizzesAsync(string? ownerId, int? courseId = null)
        => await _context.Quizzes.AsNoTracking()
            .Where(q => q.Mode == QuizMode.Practice)
            // For a course: the teacher's own quizzes of the catalog and the course's own; never another course's
            .Where(q => courseId == null
                ? ownerId == null || q.OwnerId == ownerId
                : q.CourseId == courseId || (q.CourseId == null && (ownerId == null || q.OwnerId == ownerId)))
            .Where(q => q.Questions.Any() || q.Items.Any())
            .OrderBy(q => q.Title)
            .ThenBy(q => q.Id)
            .ToListAsync();

    public async Task<ExamAssignment?> GetByIdAsync(int id)
        => await _context.ExamAssignments.AsNoTracking()
            .Include(e => e.Quiz)
            .FirstOrDefaultAsync(e => e.Id == id);

    public async Task<ServiceResult<ExamAssignment>> CreateAsync(ExamAssignmentInput input, string userId, bool isAdministrator)
    {
        if (input.CourseTopicId is int topicId)
        {
            return await CreateForCourseAsync(input, topicId, userId);
        }

        var schoolClass = await _context.SchoolClasses.FirstOrDefaultAsync(c => c.Id == input.SchoolClassId);
        if (schoolClass == null)
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.NotFound, "Класът не е намерен.");
        }

        var quiz = await _context.Quizzes.FirstOrDefaultAsync(q => q.Id == input.QuizId);
        if (quiz == null)
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.NotFound, "Тестът не е намерен.");
        }

        if (!ExamPermissions.CanManage(schoolClass, userId, isAdministrator)
            || !QuizPermissions.CanManage(quiz, userId, isAdministrator))
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        var invalid = await CheckQuizAndSettingsAsync(quiz, input, schoolClass.OwnerId);
        if (invalid != null)
        {
            return invalid;
        }

        var exam = await NewExamAsync(quiz, input);
        exam.SchoolClassId = schoolClass.Id;
        _context.ExamAssignments.Add(exam);
        await _context.SaveChangesAsync();

        return ServiceResult<ExamAssignment>.Success(exam);
    }

    // A course exam is made in a topic of the course (by its teachers) and becomes an item at the end of the topic
    private async Task<ServiceResult<ExamAssignment>> CreateForCourseAsync(ExamAssignmentInput input, int topicId, string userId)
    {
        var placement = await CoursePlacement.FindTopicAsync(_context, topicId, userId);
        if (!placement.Succeeded)
        {
            return ServiceResult<ExamAssignment>.Failure(placement.Error, placement.Message!);
        }

        var topic = placement.Value!;
        var quiz = await _context.Quizzes.FirstOrDefaultAsync(q => q.Id == input.QuizId);
        if (quiz == null)
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.NotFound, "Тестът не е намерен.");
        }

        // The course's own quiz, or the teacher's own quiz of the catalog; never another course's
        if (quiz.CourseId != null && quiz.CourseId != topic.CourseId)
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.Invalid, "Тестът е от друг курс.");
        }

        if (quiz.CourseId == null && !QuizPermissions.CanManage(quiz, userId, false))
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        var invalid = await CheckQuizAndSettingsAsync(quiz, input, topic.Course.OwnerId);
        if (invalid != null)
        {
            return invalid;
        }

        var exam = await NewExamAsync(quiz, input);
        exam.CourseId = topic.CourseId;
        await CoursePlacement.PlaceAsync(_context, topic, exam);
        _context.ExamAssignments.Add(exam);
        await _context.SaveChangesAsync();

        return ServiceResult<ExamAssignment>.Success(exam);
    }

    // A practice quiz with questions, and settings in range, graded on the scales of the exam's teacher
    private async Task<ServiceResult<ExamAssignment>?> CheckQuizAndSettingsAsync(Quiz quiz, ExamAssignmentInput input, string? scaleOwnerId)
    {
        if (quiz.Mode != QuizMode.Practice)
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.Invalid,
                "Като изпит се назначава тест за упражнение.");
        }

        var hasQuestions = await _context.Questions.AnyAsync(q => q.QuizId == quiz.Id)
                           || await _context.QuizItems.AnyAsync(i => i.QuizId == quiz.Id);
        if (!hasQuestions)
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.Invalid, "Тестът още няма въпроси.");
        }

        var validation = Validate(input.TimeLimitMinutes, input.MaxLeaves)
                         ?? await ValidateGradingAsync(input.GradingMethod, input.GradeScaleId, scaleOwnerId);
        return validation == null ? null : ServiceResult<ExamAssignment>.Failure(ServiceError.Invalid, validation);
    }

    // The exam with the settings and a new unique code; open, with the results hidden from the students
    private async Task<ExamAssignment> NewExamAsync(Quiz quiz, ExamAssignmentInput input) => new()
    {
        GradingMethod = input.GradingMethod,
        GradeScaleId = ScaleToStore(input.GradingMethod, input.GradeScaleId),
        QuizId = quiz.Id,
        Code = await QuizCode.GenerateUniqueAsync(_context, QuizService.CodeLength),
        TimeLimitMinutes = input.TimeLimitMinutes,
        MaxLeaves = input.MaxLeaves,
        CodeHints = input.CodeHints,
        OneQuestionPerPage = input.OneQuestionPerPage,
        IsOpen = true,
        ResultsReleased = false,
        CreatedOn = DateTime.UtcNow
    };

    public async Task<ServiceResult<ExamAssignment>> UpdateSettingsAsync(int id, ExamSettingsInput input, string userId, bool isAdministrator)
    {
        var (exam, failure) = await FindManageableAsync(id, userId, isAdministrator);
        if (failure != null)
        {
            return failure;
        }

        var validation = Validate(input.TimeLimitMinutes, input.MaxLeaves)
                         ?? await ValidateGradingAsync(input.GradingMethod, input.GradeScaleId, exam!.ScaleOwnerId);
        if (validation != null)
        {
            return ServiceResult<ExamAssignment>.Failure(ServiceError.Invalid, validation);
        }

        // The grades are computed when shown, so a new method or scale applies to the attempts already made
        exam!.GradingMethod = input.GradingMethod;
        exam.GradeScaleId = ScaleToStore(input.GradingMethod, input.GradeScaleId);
        exam.TimeLimitMinutes = input.TimeLimitMinutes;
        exam.MaxLeaves = input.MaxLeaves;
        exam.CodeHints = input.CodeHints;
        exam.OneQuestionPerPage = input.OneQuestionPerPage;
        await _context.SaveChangesAsync();

        return ServiceResult<ExamAssignment>.Success(exam);
    }

    public async Task<ServiceResult<ExamAssignment>> SetOpenAsync(int id, bool open, string userId, bool isAdministrator)
    {
        var (exam, failure) = await FindManageableAsync(id, userId, isAdministrator);
        if (failure != null)
        {
            return failure;
        }

        exam!.IsOpen = open;
        await _context.SaveChangesAsync();
        return ServiceResult<ExamAssignment>.Success(exam);
    }

    public async Task<ServiceResult<ExamAssignment>> SetResultsReleasedAsync(int id, bool released, string userId, bool isAdministrator)
    {
        var (exam, failure) = await FindManageableAsync(id, userId, isAdministrator);
        if (failure != null)
        {
            return failure;
        }

        exam!.ResultsReleased = released;
        await _context.SaveChangesAsync();
        return ServiceResult<ExamAssignment>.Success(exam);
    }

    public async Task<ServiceResult<ExamAssignment>> DeleteAsync(int id, string userId, bool isAdministrator)
    {
        var (exam, failure) = await FindManageableAsync(id, userId, isAdministrator);
        if (failure != null)
        {
            return failure;
        }

        // Cascade removes the exam's attempts with their answers
        _context.ExamAssignments.Remove(exam!);
        await _context.SaveChangesAsync();
        return ServiceResult<ExamAssignment>.Success(exam!);
    }

    public async Task<ServiceResult<ExamResults>> GetResultsAsync(int id, string userId, bool isAdministrator, int page, int pageSize = 50)
    {
        var exam = await GetByIdAsync(id);
        if (exam == null)
        {
            return ServiceResult<ExamResults>.Failure(ServiceError.NotFound, "Изпитът не е намерен.");
        }

        if (!await ExamPermissions.CanManageAsync(_context, exam, userId, isAdministrator))
        {
            return ServiceResult<ExamResults>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        var query = _context.QuizAttempts.AsNoTracking().Where(a => a.ExamAssignmentId == id);
        var totalCount = await query.CountAsync();

        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        page = Math.Clamp(page, 1, Math.Max(totalPages, 1));

        var attempts = await ByStudent(query)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return ServiceResult<ExamResults>.Success(
            new ExamResults(exam, new PagedResult<QuizAttempt>(attempts, totalCount, page, pageSize)));
    }

    public async Task<ServiceResult<ExamAttemptReview>> GetAttemptReviewAsync(int attemptId, string userId, bool isAdministrator)
    {
        var attempt = await _context.QuizAttempts.AsNoTracking()
            .Include(a => a.Quiz)
            .Include(a => a.ExamAssignment)
            .Include(a => a.Questions.OrderBy(x => x.Order))
                .ThenInclude(aq => aq.Question)
                    .ThenInclude(q => q.Options.OrderBy(o => o.Order))
            .Include(a => a.Answers).ThenInclude(answer => answer.Choices)
            .FirstOrDefaultAsync(a => a.Id == attemptId);
        if (attempt?.ExamAssignment == null)
        {
            return ServiceResult<ExamAttemptReview>.Failure(ServiceError.NotFound, "Опитът не е намерен.");
        }

        if (!await ExamPermissions.CanManageAsync(_context, attempt.ExamAssignment, userId, isAdministrator))
        {
            return ServiceResult<ExamAttemptReview>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        if (attempt.SubmittedOn == null)
        {
            return ServiceResult<ExamAttemptReview>.Failure(ServiceError.Invalid, "Опитът още не е предаден.");
        }

        QuizAttemptResults.ApplyOptionOrder(attempt);
        return ServiceResult<ExamAttemptReview>.Success(new ExamAttemptReview(attempt, QuizAttemptResults.Build(attempt)));
    }

    public async Task<ServiceResult<QuizAttempt>> DeleteAttemptAsync(int attemptId, string userId, bool isAdministrator)
    {
        var attempt = await _context.QuizAttempts
            .Include(a => a.ExamAssignment)
            .Include(a => a.Questions)
            .Include(a => a.Answers).ThenInclude(answer => answer.Choices)
            .FirstOrDefaultAsync(a => a.Id == attemptId);
        if (attempt?.ExamAssignment == null)
        {
            return ServiceResult<QuizAttempt>.Failure(ServiceError.NotFound, "Опитът не е намерен.");
        }

        if (!await ExamPermissions.CanManageAsync(_context, attempt.ExamAssignment, userId, isAdministrator))
        {
            return ServiceResult<QuizAttempt>.Failure(ServiceError.Forbidden, "Нямате права за това действие.");
        }

        // Cascade removes the attempt's question snapshot and answers; the number is free again
        _context.QuizAttempts.Remove(attempt);
        await _context.SaveChangesAsync();

        return ServiceResult<QuizAttempt>.Success(attempt);
    }

    /// <summary>
    /// Attempts in the order of the class list: numbers are stored without leading zeros, so ordering by length then
    /// text is numeric order; attempts without a number (course exams) go by name.
    /// </summary>
    public static IOrderedQueryable<QuizAttempt> ByStudent(IQueryable<QuizAttempt> query)
        => query
            .OrderBy(a => a.StudentNumber == null ? 0 : a.StudentNumber.Length)
            .ThenBy(a => a.StudentNumber)
            .ThenBy(a => a.StudentName)
            .ThenBy(a => a.Id);

    // A known method, and a scale (when one is picked) of the exam's teacher, so an exam's grades stay theirs
    private async Task<string?> ValidateGradingAsync(GradingMethod method, int? scaleId, string? scaleOwnerId)
    {
        if (!Enum.IsDefined(method))
        {
            return "Изберете начин на оценяване.";
        }

        if (method != GradingMethod.Thresholds || scaleId == null)
        {
            return null;
        }

        var scale = await _context.GradeScales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scaleId);
        return scale != null && scale.OwnerId == scaleOwnerId
            ? null
            : "Изберете една от скалите на учителя на изпита.";
    }

    // A formula uses no scale
    private static int? ScaleToStore(GradingMethod method, int? scaleId)
        => method == GradingMethod.Thresholds ? scaleId : null;

    private async Task<(ExamAssignment? Exam, ServiceResult<ExamAssignment>? Failure)> FindManageableAsync(int id, string userId, bool isAdministrator)
    {
        var exam = await _context.ExamAssignments.FirstOrDefaultAsync(e => e.Id == id);
        if (exam == null)
        {
            return (null, ServiceResult<ExamAssignment>.Failure(ServiceError.NotFound, "Изпитът не е намерен."));
        }

        if (!await ExamPermissions.CanManageAsync(_context, exam, userId, isAdministrator))
        {
            return (null, ServiceResult<ExamAssignment>.Failure(ServiceError.Forbidden, "Нямате права за това действие."));
        }

        return (exam, null);
    }

    private static string? Validate(int? timeLimitMinutes, int? maxLeaves)
    {
        if (timeLimitMinutes is int minutes && (minutes < 1 || minutes > QuizService.MaxTimeLimitMinutes))
        {
            return $"Времето трябва да е между 1 и {QuizService.MaxTimeLimitMinutes} минути.";
        }

        if (maxLeaves is int leaves && (leaves < 0 || leaves > QuizService.MaxProctorLeaves))
        {
            return $"Допустимите напускания трябва да са между 0 и {QuizService.MaxProctorLeaves}.";
        }

        return null;
    }
}
