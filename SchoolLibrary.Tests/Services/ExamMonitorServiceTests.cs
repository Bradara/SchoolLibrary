using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

/// <summary>The teacher watches a class exam while it is solved and hands in attempts left open.</summary>
public class ExamMonitorServiceTests
{
    private const string Owner = "teacher-1";
    private const string OtherTeacher = "teacher-2";

    private sealed record Setup(ApplicationDbContext Context, QuizService Quizzes, ExamMonitorService Monitor,
        ExamAssignment Exam, QuizAttempt Attempt, Question First, Question Second, Question Description);

    // A class exam with two questions of 2 points and a description; one student has started
    private static async Task<Setup> ArrangeAsync(int? minutes = 40)
    {
        var context = TestDbContextFactory.Create();
        var quizzes = new QuizService(context, new QuizItemService(context));
        var quiz = (await quizzes.CreateAsync(new QuizInput("Дроби", null, QuizMode.Practice, null, null), Owner)).Value!;
        await quizzes.AddQuestionAsync(quiz.Id, new QuestionInput("1/2 + 1/2 = ?", new[] { "1", "2" }, 0, 2), Owner, false);
        await quizzes.AddQuestionAsync(quiz.Id,
            QuestionInput.Description("Прочетете"), Owner, false);
        await quizzes.AddQuestionAsync(quiz.Id, new QuestionInput("1/2 · 2 = ?", new[] { "1", "4" }, 0, 2), Owner, false);

        var schoolClass = (await new SchoolClassService(context).CreateAsync("5А", Owner)).Value!;
        var exam = (await new ExamAssignmentService(context).CreateAsync(
            new ExamAssignmentInput(quiz.Id, schoolClass.Id, minutes, null), Owner, false)).Value!;
        var attempt = (await quizzes.StartExamAsync(exam.Code, "Иван Петров", "7")).Value!;

        var questions = await context.Questions.Include(q => q.Options).OrderBy(q => q.Order).ToListAsync();
        return new Setup(context, quizzes, new ExamMonitorService(context, quizzes), exam, attempt,
            questions.Single(q => q.Text.StartsWith("1/2 +")), questions.Single(q => q.Text.StartsWith("1/2 ·")),
            questions.Single(q => q.Type == QuestionType.Description));
    }

    private static Dictionary<int, SubmittedAnswer> Right(params Question[] questions)
        => questions.ToDictionary(q => q.Id, q => SubmittedAnswer.Choice(q.Options.Single(o => o.IsCorrect).Id));

    private static async Task<QuizAttempt> ReloadAsync(Setup s)
    {
        s.Context.ChangeTracker.Clear();
        return await s.Context.QuizAttempts.Include(a => a.Answers).SingleAsync(a => a.Id == s.Attempt.Id);
    }

    // ---------- GetMonitorAsync ----------

    [Fact]
    public async Task GetMonitorAsync_ListsTheUnfinishedAttemptsWithTheirProgress()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        await s.Quizzes.SaveDraftAsync(s.Attempt.Token, Right(s.First));

        var result = await s.Monitor.GetMonitorAsync(s.Exam.Id, Owner, false);

        Assert.True(result.Succeeded);
        var live = Assert.Single(result.Value!.Attempts);
        Assert.Equal("Иван Петров", live.StudentName);
        Assert.Equal(1, live.Answered);
        Assert.Equal(2, live.QuestionCount);   // the description is not a question
        Assert.Equal(live.StartedOn.AddMinutes(40), live.Deadline);
        Assert.NotNull(live.LastSeenOn);
        Assert.Equal(0, result.Value.SubmittedCount);
    }

    [Fact]
    public async Task GetMonitorAsync_LeavesOutSubmittedAttempts_AndCountsThem()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        await s.Quizzes.SubmitExamAsync(s.Attempt.Token, Right(s.First));
        await s.Quizzes.StartExamAsync(s.Exam.Code, "Мария", "3");

        var monitor = (await s.Monitor.GetMonitorAsync(s.Exam.Id, Owner, false)).Value!;

        Assert.Equal("Мария", Assert.Single(monitor.Attempts).StudentName);
        Assert.Equal(1, monitor.SubmittedCount);
    }

    [Fact]
    public async Task GetMonitorAsync_OrdersByClassNumber()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        await s.Quizzes.StartExamAsync(s.Exam.Code, "Мария", "12");
        await s.Quizzes.StartExamAsync(s.Exam.Code, "Петър", "2");

        var monitor = (await s.Monitor.GetMonitorAsync(s.Exam.Id, Owner, false)).Value!;

        Assert.Equal(new[] { "2", "7", "12" }, monitor.Attempts.Select(a => a.StudentNumber));
    }

    [Fact]
    public async Task GetMonitorAsync_WithoutATimeLimit_HasNoDeadline()
    {
        var s = await ArrangeAsync(minutes: null);
        using var _ = s.Context;

        var live = Assert.Single((await s.Monitor.GetMonitorAsync(s.Exam.Id, Owner, false)).Value!.Attempts);

        Assert.Null(live.Deadline);
        Assert.Equal(0, live.Answered);
        Assert.Null(live.LastSeenOn);
    }

    [Fact]
    public async Task GetMonitorAsync_AnotherTeacher_IsForbidden_ButAnAdministratorMay()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.Equal(ServiceError.Forbidden, (await s.Monitor.GetMonitorAsync(s.Exam.Id, OtherTeacher, false)).Error);
        Assert.True((await s.Monitor.GetMonitorAsync(s.Exam.Id, OtherTeacher, true)).Succeeded);
    }

    [Fact]
    public async Task GetMonitorAsync_UnknownExam_IsNotFound()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.Equal(ServiceError.NotFound, (await s.Monitor.GetMonitorAsync(9999, Owner, false)).Error);
    }

    // ---------- GetLiveAttemptAsync ----------

    [Fact]
    public async Task GetLiveAttemptAsync_GradesTheSavedAnswers_WithoutSubmitting()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        await s.Quizzes.SaveDraftAsync(s.Attempt.Token, Right(s.First));

        var result = await s.Monitor.GetLiveAttemptAsync(s.Attempt.Id, Owner, false);

        Assert.True(result.Succeeded);
        Assert.Equal(2m, result.Value!.Draft.Score);
        Assert.Equal(4m, result.Value.Draft.MaxScore);
        Assert.Equal(1, result.Value.Progress.Answered);
        Assert.Null((await ReloadAsync(s)).SubmittedOn);
    }

    [Fact]
    public async Task GetLiveAttemptAsync_Submitted_IsInvalid()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        await s.Quizzes.SubmitExamAsync(s.Attempt.Token, Right(s.First));

        Assert.Equal(ServiceError.Invalid, (await s.Monitor.GetLiveAttemptAsync(s.Attempt.Id, Owner, false)).Error);
    }

    [Fact]
    public async Task GetLiveAttemptAsync_AnotherTeacher_IsForbidden()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.Equal(ServiceError.Forbidden, (await s.Monitor.GetLiveAttemptAsync(s.Attempt.Id, OtherTeacher, false)).Error);
    }

    [Fact]
    public async Task GetLiveAttemptAsync_UnknownAttempt_IsNotFound()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.Equal(ServiceError.NotFound, (await s.Monitor.GetLiveAttemptAsync(9999, Owner, false)).Error);
    }

    // ---------- SubmitAttemptAsync ----------

    [Fact]
    public async Task SubmitAttemptAsync_HandsInTheDraftAsTheTeacher()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        await s.Quizzes.SaveDraftAsync(s.Attempt.Token, Right(s.First, s.Second));

        var result = await s.Monitor.SubmitAttemptAsync(s.Attempt.Id, Owner, false);

        Assert.True(result.Succeeded);
        var saved = await ReloadAsync(s);
        Assert.NotNull(saved.SubmittedOn);
        Assert.Equal(AttemptSubmitter.Teacher, saved.SubmittedBy);
        Assert.Equal(4m, saved.Score);
    }

    [Fact]
    public async Task SubmitAttemptAsync_AlreadySubmitted_IsInvalid_AndChangesNothing()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        await s.Quizzes.SubmitExamAsync(s.Attempt.Token, Right(s.First));

        var result = await s.Monitor.SubmitAttemptAsync(s.Attempt.Id, Owner, false);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal(AttemptSubmitter.Student, (await ReloadAsync(s)).SubmittedBy);
    }

    [Fact]
    public async Task SubmitAttemptAsync_AnotherTeacher_IsForbidden_AndLeavesItOpen()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.Equal(ServiceError.Forbidden, (await s.Monitor.SubmitAttemptAsync(s.Attempt.Id, OtherTeacher, false)).Error);
        Assert.Null((await ReloadAsync(s)).SubmittedOn);
    }

    [Fact]
    public async Task SubmitAttemptAsync_AnAdministrator_May()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.True((await s.Monitor.SubmitAttemptAsync(s.Attempt.Id, OtherTeacher, true)).Succeeded);
    }

    // ---------- AllowResumeAsync ----------

    [Fact]
    public async Task AllowResumeAsync_MarksTheAttempt_AndTheMonitorShowsIt()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        var result = await s.Monitor.AllowResumeAsync(s.Attempt.Id, Owner, false);

        Assert.True(result.Succeeded);
        Assert.True((await ReloadAsync(s)).ResumeAllowed);
        Assert.True(Assert.Single((await s.Monitor.GetMonitorAsync(s.Exam.Id, Owner, false)).Value!.Attempts).ResumeAllowed);
    }

    [Fact]
    public async Task AllowResumeAsync_AnotherTeacher_IsForbidden()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.Equal(ServiceError.Forbidden, (await s.Monitor.AllowResumeAsync(s.Attempt.Id, OtherTeacher, false)).Error);
        Assert.False((await ReloadAsync(s)).ResumeAllowed);
    }

    [Fact]
    public async Task AllowResumeAsync_SubmittedOrUnknownAttempt_IsRefused()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        await s.Quizzes.SubmitExamAsync(s.Attempt.Token, Right(s.First));

        Assert.Equal(ServiceError.Invalid, (await s.Monitor.AllowResumeAsync(s.Attempt.Id, Owner, false)).Error);
        Assert.Equal(ServiceError.NotFound, (await s.Monitor.AllowResumeAsync(9999, Owner, false)).Error);
    }

    // ---------- SubmitAllAsync ----------

    [Fact]
    public async Task SubmitAllAsync_HandsInEveryUnfinishedAttempt()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;
        var second = (await s.Quizzes.StartExamAsync(s.Exam.Code, "Мария", "3")).Value!;
        var third = (await s.Quizzes.StartExamAsync(s.Exam.Code, "Петър", "4")).Value!;
        await s.Quizzes.SubmitExamAsync(third.Token, Right(s.First));
        await s.Quizzes.SaveDraftAsync(second.Token, Right(s.Second));

        var result = await s.Monitor.SubmitAllAsync(s.Exam.Id, Owner, false);

        Assert.Equal(2, result.Value);
        s.Context.ChangeTracker.Clear();
        var attempts = await s.Context.QuizAttempts.ToListAsync();
        Assert.All(attempts, a => Assert.NotNull(a.SubmittedOn));
        Assert.Equal(AttemptSubmitter.Student, attempts.Single(a => a.Id == third.Id).SubmittedBy);
        Assert.Equal(2m, attempts.Single(a => a.Id == second.Id).Score);
    }

    [Fact]
    public async Task SubmitAllAsync_AnotherTeacher_IsForbidden()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.Equal(ServiceError.Forbidden, (await s.Monitor.SubmitAllAsync(s.Exam.Id, OtherTeacher, false)).Error);
        Assert.Null((await ReloadAsync(s)).SubmittedOn);
    }

    [Fact]
    public async Task SubmitAllAsync_UnknownExam_IsNotFound()
    {
        var s = await ArrangeAsync();
        using var _ = s.Context;

        Assert.Equal(ServiceError.NotFound, (await s.Monitor.SubmitAllAsync(9999, Owner, false)).Error);
    }
}
