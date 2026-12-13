using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

/// <summary>
/// The answers of an unfinished exam are saved on the server as a draft, so an attempt left open can be handed in
/// by the teacher or, once its time ran out, by the server.
/// </summary>
public class ExamDraftTests
{
    private const string Owner = "teacher-1";

    // ---------- ExamDraft (JSON) ----------

    [Fact]
    public void Serialize_ThenParse_KeepsEveryKindOfAnswer()
    {
        var answers = new Dictionary<int, SubmittedAnswer>
        {
            [1] = SubmittedAnswer.Choice(10),
            [2] = SubmittedAnswer.Choices(new[] { 20, 21 }),
            [3] = SubmittedAnswer.Typed("отговор"),
            [4] = SubmittedAnswer.Matched(new Dictionary<int, string?> { [40] = "А", [41] = "Б" }),
            [5] = SubmittedAnswer.Program("  print(1)\n")
        };

        var parsed = ExamDraft.Parse(ExamDraft.Serialize(answers));

        Assert.Equal(10, parsed[1].OptionId);
        Assert.Equal(new[] { 20, 21 }, parsed[2].TickedOptionIds);
        Assert.Equal("отговор", parsed[3].Text);
        Assert.Equal("Б", parsed[4].MatchedPairs[41]);
        Assert.Equal("  print(1)", parsed[5].Text);
    }

    [Fact]
    public void Serialize_LeavesOutUnansweredQuestions()
    {
        var json = ExamDraft.Serialize(new Dictionary<int, SubmittedAnswer>
        {
            [1] = SubmittedAnswer.Empty,
            [2] = SubmittedAnswer.Choice(5)
        });

        Assert.Equal(new[] { 2 }, ExamDraft.Parse(json).Keys);
    }

    [Fact]
    public void Serialize_NothingAnswered_IsNull()
        => Assert.Null(ExamDraft.Serialize(new Dictionary<int, SubmittedAnswer> { [1] = SubmittedAnswer.Empty }));

    [Fact]
    public void Serialize_KeepsOnlyTheGivenQuestions()
    {
        var json = ExamDraft.Serialize(new Dictionary<int, SubmittedAnswer>
        {
            [1] = SubmittedAnswer.Choice(5),
            [99] = SubmittedAnswer.Choice(6)
        }, new HashSet<int> { 1 });

        Assert.Equal(new[] { 1 }, ExamDraft.Parse(json).Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("не е JSON")]
    [InlineData("[1, 2]")]
    public void Parse_NothingOrBrokenJson_IsEmpty(string? json)
        => Assert.Empty(ExamDraft.Parse(json));

    [Fact]
    public void Parse_CutsTooLongText()
    {
        var json = "{\"1\":{\"t\":\"" + new string('a', CodeGrader.MaxCodeLength + 50) + "\"}}";

        Assert.Equal(CodeGrader.MaxCodeLength, ExamDraft.Parse(json)[1].Text!.Length);
    }

    // ---------- SaveDraftAsync ----------

    private sealed record Started(QuizService Service, QuizAttempt Attempt, int QuestionId, int CorrectId, int WrongId);

    private static async Task<Started> StartAsync(Data.ApplicationDbContext context, int? minutes = 30)
    {
        var service = new QuizService(context, new QuizItemService(context));
        var quiz = (await service.CreateAsync(new QuizInput("Изпит", null, QuizMode.Exam, minutes), Owner)).Value!;
        await service.AddQuestionAsync(quiz.Id, new QuestionInput("2 + 2 = ?", new[] { "4", "5" }, 0), Owner, false);
        await service.SetPublishedAsync(quiz.Id, true, Owner, false);
        var attempt = (await service.StartExamAsync(quiz.Code!, "Иван", "1")).Value!;

        var question = await context.Questions.SingleAsync(q => q.QuizId == quiz.Id);
        var options = await context.AnswerOptions.Where(o => o.QuestionId == question.Id).OrderBy(o => o.Order)
            .Select(o => o.Id).ToListAsync();
        return new Started(service, attempt, question.Id, options[0], options[1]);
    }

    private static Dictionary<int, SubmittedAnswer> Pick(int questionId, int optionId)
        => new() { [questionId] = SubmittedAnswer.Choice(optionId) };

    private static async Task<QuizAttempt> ReloadAsync(Data.ApplicationDbContext context, int id)
    {
        context.ChangeTracker.Clear();
        return await context.QuizAttempts.Include(a => a.Answers).SingleAsync(a => a.Id == id);
    }

    private static async Task SetAsync(Data.ApplicationDbContext context, int id, Action<QuizAttempt> change)
    {
        var tracked = await context.QuizAttempts.SingleAsync(a => a.Id == id);
        change(tracked);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
    }

    [Fact]
    public async Task SaveDraftAsync_StoresTheAnswersAndTheTime()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);

        var result = await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));

        Assert.Equal(DraftState.Saved, result.Value);
        var saved = await ReloadAsync(context, s.Attempt.Id);
        Assert.Equal(s.CorrectId, ExamDraft.Parse(saved.DraftAnswers)[s.QuestionId].OptionId);
        Assert.NotNull(saved.DraftSavedOn);
        Assert.NotNull(saved.LastSeenOn);
        Assert.Null(saved.SubmittedOn);
    }

    [Fact]
    public async Task SaveDraftAsync_DropsQuestionsTheStudentWasNotGiven()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);

        await s.Service.SaveDraftAsync(s.Attempt.Token, new Dictionary<int, SubmittedAnswer>
        {
            [s.QuestionId] = SubmittedAnswer.Choice(s.CorrectId),
            [s.QuestionId + 1000] = SubmittedAnswer.Typed("чужд")
        });

        var saved = await ReloadAsync(context, s.Attempt.Id);
        Assert.Equal(new[] { s.QuestionId }, ExamDraft.Parse(saved.DraftAnswers).Keys);
    }

    [Fact]
    public async Task SaveDraftAsync_ALaterDraftReplacesTheEarlierOne()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);

        await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));
        await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.WrongId));

        var saved = await ReloadAsync(context, s.Attempt.Id);
        Assert.Equal(s.WrongId, ExamDraft.Parse(saved.DraftAnswers)[s.QuestionId].OptionId);
    }

    [Fact]
    public async Task SaveDraftAsync_UnknownToken_IsNotFound()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);

        var result = await s.Service.SaveDraftAsync(Guid.NewGuid(), Pick(s.QuestionId, s.CorrectId));

        Assert.Equal(SchoolLibrary.Services.Common.ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task SaveDraftAsync_AfterSubmitting_SaysSubmittedAndKeepsTheAnswers()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);
        await s.Service.SubmitExamAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));

        var result = await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.WrongId));

        Assert.Equal(DraftState.Submitted, result.Value);
        Assert.Null((await ReloadAsync(context, s.Attempt.Id)).DraftAnswers);
    }

    [Fact]
    public async Task SaveDraftAsync_AfterTheTimeAndTheGrace_IsClosedAndNotSaved()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context, minutes: 10);
        await SetAsync(context, s.Attempt.Id,
            a => a.StartedOn = DateTime.UtcNow.AddMinutes(-10).AddSeconds(-ExamTiming.GraceSeconds - 5));

        var result = await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));

        Assert.Equal(DraftState.Closed, result.Value);
        Assert.Null((await ReloadAsync(context, s.Attempt.Id)).DraftAnswers);
    }

    [Fact]
    public async Task SaveDraftAsync_WithinTheGrace_IsSaved()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context, minutes: 10);
        await SetAsync(context, s.Attempt.Id, a => a.StartedOn = DateTime.UtcNow.AddMinutes(-10).AddSeconds(-5));

        var result = await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));

        Assert.Equal(DraftState.Saved, result.Value);
    }

    [Fact]
    public async Task SaveDraftAsync_AFlaggedAttempt_IsClosed()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);
        await SetAsync(context, s.Attempt.Id, a => a.Flagged = true);

        var result = await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));

        Assert.Equal(DraftState.Closed, result.Value);
    }

    // ---------- SubmitDraftAsync ----------

    [Fact]
    public async Task SubmitDraftAsync_GradesTheSavedAnswers()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);
        await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));

        var result = await s.Service.SubmitDraftAsync(s.Attempt.Id, AttemptSubmitter.Teacher);

        Assert.True(result.Succeeded);
        var saved = await ReloadAsync(context, s.Attempt.Id);
        Assert.NotNull(saved.SubmittedOn);
        Assert.Equal(AttemptSubmitter.Teacher, saved.SubmittedBy);
        Assert.Equal(1m, saved.Score);
        Assert.Equal(s.CorrectId, Assert.Single(saved.Answers).SelectedOptionId);
    }

    [Fact]
    public async Task SubmitDraftAsync_WithoutADraft_SubmitsNoAnswers()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);

        await s.Service.SubmitDraftAsync(s.Attempt.Id, AttemptSubmitter.Teacher);

        var saved = await ReloadAsync(context, s.Attempt.Id);
        Assert.NotNull(saved.SubmittedOn);
        Assert.Equal(0m, saved.Score);
        Assert.Equal(1m, saved.MaxScore);
    }

    [Fact]
    public async Task SubmitDraftAsync_RecordsNoLateness()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context, minutes: 10);
        await SetAsync(context, s.Attempt.Id, a => a.StartedOn = DateTime.UtcNow.AddHours(-1));

        await s.Service.SubmitDraftAsync(s.Attempt.Id, AttemptSubmitter.TimeExpired);

        Assert.Null((await ReloadAsync(context, s.Attempt.Id)).LateBySeconds);
    }

    [Fact]
    public async Task SubmitDraftAsync_AlreadySubmitted_LeavesItAsItIs()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);
        await s.Service.SubmitExamAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));

        var result = await s.Service.SubmitDraftAsync(s.Attempt.Id, AttemptSubmitter.Teacher);

        Assert.True(result.Succeeded);
        var saved = await ReloadAsync(context, s.Attempt.Id);
        Assert.Equal(AttemptSubmitter.Student, saved.SubmittedBy);
        Assert.Equal(1m, saved.Score);
        Assert.Single(saved.Answers);
    }

    [Fact]
    public async Task SubmitDraftAsync_UnknownAttempt_IsNotFound()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));

        var result = await service.SubmitDraftAsync(12345, AttemptSubmitter.Teacher);

        Assert.Equal(SchoolLibrary.Services.Common.ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task SubmitExamAsync_ByTheStudent_IsMarkedAsTheStudents()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context);

        await s.Service.SubmitExamAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));

        Assert.Equal(AttemptSubmitter.Student, (await ReloadAsync(context, s.Attempt.Id)).SubmittedBy);
    }

    // ---------- SubmitExpiredAsync ----------

    [Fact]
    public async Task SubmitExpiredAsync_SubmitsOnlyAttemptsPastTheDelay()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context, minutes: 10);
        await s.Service.SaveDraftAsync(s.Attempt.Token, Pick(s.QuestionId, s.CorrectId));
        var started = (await ReloadAsync(context, s.Attempt.Id)).StartedOn;
        var deadline = started.AddMinutes(10);

        // Still inside the delay: the page may yet hand it in with newer answers
        Assert.Equal(0, await s.Service.SubmitExpiredAsync(deadline.AddSeconds(ExamTiming.AutoSubmitDelaySeconds - 1)));
        Assert.Null((await ReloadAsync(context, s.Attempt.Id)).SubmittedOn);

        Assert.Equal(1, await s.Service.SubmitExpiredAsync(deadline.AddSeconds(ExamTiming.AutoSubmitDelaySeconds + 1)));
        var saved = await ReloadAsync(context, s.Attempt.Id);
        Assert.Equal(AttemptSubmitter.TimeExpired, saved.SubmittedBy);
        Assert.Equal(1m, saved.Score);
    }

    [Fact]
    public async Task SubmitExpiredAsync_LeavesExamsWithoutATimeLimit()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context, minutes: null);

        Assert.Equal(0, await s.Service.SubmitExpiredAsync(DateTime.UtcNow.AddDays(3)));
        Assert.Null((await ReloadAsync(context, s.Attempt.Id)).SubmittedOn);
    }

    [Fact]
    public async Task SubmitExpiredAsync_LeavesSubmittedAttempts()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context, minutes: 10);
        await s.Service.SubmitExamAsync(s.Attempt.Token, Pick(s.QuestionId, s.WrongId));

        Assert.Equal(0, await s.Service.SubmitExpiredAsync(DateTime.UtcNow.AddDays(1)));
        Assert.Equal(AttemptSubmitter.Student, (await ReloadAsync(context, s.Attempt.Id)).SubmittedBy);
    }

    [Fact]
    public async Task SubmitExpiredAsync_UsesTheClassExamLimit()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context, minutes: null);

        // A class exam with 5 minutes, although the quiz itself has no limit
        var schoolClass = new SchoolClass { Name = "5а", OwnerId = Owner };
        var exam = new ExamAssignment
        {
            SchoolClass = schoolClass, QuizId = s.Attempt.QuizId, Code = "ABC123", TimeLimitMinutes = 5,
            IsOpen = true, CreatedOn = DateTime.UtcNow
        };
        context.ExamAssignments.Add(exam);
        await context.SaveChangesAsync();
        await SetAsync(context, s.Attempt.Id, a => a.ExamAssignmentId = exam.Id);
        var started = (await ReloadAsync(context, s.Attempt.Id)).StartedOn;

        Assert.Equal(1, await s.Service.SubmitExpiredAsync(started.AddMinutes(5).AddSeconds(ExamTiming.AutoSubmitDelaySeconds + 1)));
    }

    [Fact]
    public async Task SubmitExpiredAsync_TakesAtMostMax()
    {
        using var context = TestDbContextFactory.Create();
        var s = await StartAsync(context, minutes: 10);
        var second = (await s.Service.StartExamAsync((await context.Quizzes.SingleAsync()).Code!, "Мария", "2")).Value!;

        Assert.Equal(1, await s.Service.SubmitExpiredAsync(DateTime.UtcNow.AddHours(1), max: 1));

        context.ChangeTracker.Clear();
        Assert.Equal(1, await context.QuizAttempts.CountAsync(a => a.SubmittedOn == null));
        Assert.NotEqual(s.Attempt.Id, second.Id);
    }

    [Fact]
    public void Draft_KeepsTheLanguageOfAProgram()
    {
        var json = ExamDraft.Serialize(new Dictionary<int, SubmittedAnswer> { [1] = SubmittedAnswer.Program("x", "java") })!;

        Assert.Equal("java", ExamDraft.Parse(json)[1].Language);
        Assert.Null(ExamDraft.Parse(json.Replace("java", "rust"))[1].Language);
    }
}
