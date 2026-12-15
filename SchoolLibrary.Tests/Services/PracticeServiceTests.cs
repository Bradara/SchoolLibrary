using Microsoft.EntityFrameworkCore;
using Moq;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.CodeRunning;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

/// <summary>The saved practice runs of signed-in students.</summary>
public class PracticeServiceTests : IDisposable
{
    private const string Teacher = "teacher-1";
    private const string Student = "student-1";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly QuizService _quizzes;
    private readonly PracticeService _service;

    public PracticeServiceTests()
    {
        _quizzes = new QuizService(_context, new QuizItemService(_context));
        _service = new PracticeService(_context, new QuizItemService(_context));
    }

    public void Dispose() => _context.Dispose();

    // A published practice drawing <paramref name="draw"/> of 12 bank questions with 5 options, the first one right
    private async Task<Quiz> QuizAsync(int draw = 4)
    {
        var quiz = (await _quizzes.CreateAsync(new QuizInput("Дроби", null, QuizMode.Practice, null), Teacher)).Value!;
        var section = new Section { Name = "Банка", OwnerId = Teacher, CreatedOn = DateTime.UtcNow };
        _context.Sections.Add(section);
        await _context.SaveChangesAsync();
        _context.Questions.AddRange(Enumerable.Range(1, 12).Select(i => new Question
        {
            SectionId = section.Id, Text = "Въпрос " + i, Points = 2, Order = i,
            Options = Enumerable.Range(1, 5).Select(o => new AnswerOption { Text = "О" + o, IsCorrect = o == 1, Order = o }).ToList()
        }));
        await _context.SaveChangesAsync();
        await new QuizItemService(_context).AddRandomSectionAsync(quiz.Id, section.Id, draw, Teacher, false);
        await _quizzes.SetPublishedAsync(quiz.Id, true, Teacher, false);
        _context.ChangeTracker.Clear();
        return quiz;
    }

    private async Task<PracticeRun> RunAsync(int quizId, string user = Student)
    {
        _context.ChangeTracker.Clear(); // like a new request
        return (await _service.GetOrStartAsync(quizId, user)).Value!;
    }

    private static SubmittedAnswer Right(Question q) => SubmittedAnswer.Choice(q.Options.Single(o => o.IsCorrect).Id);
    private static SubmittedAnswer Wrong(Question q) => SubmittedAnswer.Choice(q.Options.First(o => !o.IsCorrect).Id);

    private static string Shape(PracticeRun run)
        => string.Join(";", run.Questions.Select(q => $"{q.Id}:{string.Join(",", q.Options.Select(o => o.Id))}"));

    // ---------- starting and coming back ----------

    [Fact]
    public async Task GetOrStart_ComingBack_GivesTheSameRun_WithTheQuestionsAndOptionsInTheSameOrder()
    {
        var quiz = await QuizAsync();

        var first = await RunAsync(quiz.Id);
        var second = await RunAsync(quiz.Id);

        Assert.Equal(4, first.Questions.Count);
        Assert.Equal(first.SessionId, second.SessionId);
        Assert.Equal(Shape(first), Shape(second));
        Assert.Contains(first.Questions, q => !q.Options.Select(o => o.Order).SequenceEqual(Enumerable.Range(1, 5)));
        Assert.Null(second.Result);
    }

    [Fact]
    public async Task GetOrStart_EveryStudentHasTheirOwnRun()
    {
        var quiz = await QuizAsync();

        Assert.NotEqual((await RunAsync(quiz.Id)).SessionId, (await RunAsync(quiz.Id, "student-2")).SessionId);
    }

    [Fact]
    public async Task GetOrStart_MissingOrUnpublishedOrExam_IsNotFound()
    {
        var hidden = await QuizAsync();
        await _quizzes.SetPublishedAsync(hidden.Id, false, Teacher, false);
        var exam = (await _quizzes.CreateAsync(new QuizInput("Изпит", null, QuizMode.Exam, 30), Teacher)).Value!;

        foreach (var id in new[] { 999, hidden.Id, exam.Id })
        {
            Assert.Equal(ServiceError.NotFound, (await _service.GetOrStartAsync(id, Student)).Error);
            Assert.Equal(ServiceError.NotFound, (await _service.RestartAsync(id, Student)).Error);
        }
    }

    [Fact]
    public async Task GetOrStart_QuizWithoutQuestions_StoresNothing()
    {
        _context.Quizzes.Add(new Quiz { Title = "Празно", Mode = QuizMode.Practice, IsPublished = true });
        await _context.SaveChangesAsync();

        var run = await RunAsync(_context.Quizzes.Single().Id);

        Assert.Equal(0, run.SessionId);
        Assert.Empty(run.Questions);
        Assert.Empty(_context.PracticeSessions);
    }

    [Fact]
    public async Task GetOrStart_WhenAllItsQuestionsWereDeleted_StartsANewRun()
    {
        var quiz = await QuizAsync();
        var run = await RunAsync(quiz.Id);
        _context.PracticeAnswers.RemoveRange(_context.PracticeAnswers); // the database's cascade
        await _context.SaveChangesAsync();

        var next = await RunAsync(quiz.Id);

        Assert.NotEqual(run.SessionId, next.SessionId);
        Assert.Equal(4, next.Questions.Count);
    }

    // ---------- saving ----------

    [Fact]
    public async Task Save_KeepsTheAnswersToItsOwnQuestions_AndTheWrongChecksNeverGoDown()
    {
        var quiz = await QuizAsync();
        var run = await RunAsync(quiz.Id);
        var question = run.Questions[0];
        var outside = _context.Questions.AsNoTracking().Include(q => q.Options).AsEnumerable().First(q => run.Questions.All(r => r.Id != q.Id));
        var answers = new Dictionary<int, SubmittedAnswer> { [question.Id] = Wrong(question), [outside.Id] = Right(outside) };

        var saved = await _service.SaveAsync(run.SessionId, Student, answers, new Dictionary<int, int> { [question.Id] = 500 });
        await _service.SaveAsync(run.SessionId, Student, answers, new Dictionary<int, int> { [question.Id] = -3 });

        Assert.Equal(PracticeSaveState.Saved, saved.Value);
        var back = await RunAsync(quiz.Id);
        Assert.Equal(question.Id, Assert.Single(back.Answers).Key);
        Assert.Equal(Wrong(question).OptionId, back.Answers[question.Id].OptionId);
        Assert.Equal(CodePenalty.MaxChecksPerQuestion, back.WrongChecks[question.Id]);
        Assert.True(back.UpdatedOn >= run.UpdatedOn);
    }

    [Fact]
    public async Task AnotherStudentsRun_IsNotFound()
    {
        var run = await RunAsync((await QuizAsync()).Id);
        var none = new Dictionary<int, SubmittedAnswer>();

        Assert.Equal(ServiceError.NotFound, (await _service.SaveAsync(run.SessionId, "student-2", none)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.SubmitAsync(run.SessionId, "student-2", none)).Error);
    }

    // ---------- submitting ----------

    [Fact]
    public async Task Submit_StoresThePointsOfEveryQuestion_AndTellsSkippedFromWrong()
    {
        var quiz = await QuizAsync(3);
        var run = await RunAsync(quiz.Id);
        var (right, wrong, skipped) = (run.Questions[0], run.Questions[1], run.Questions[2]);

        var result = (await _service.SubmitAsync(run.SessionId, Student,
            new Dictionary<int, SubmittedAnswer> { [right.Id] = Right(right), [wrong.Id] = Wrong(wrong) })).Value!;

        Assert.Equal((2m, 6m), (result.Score, result.MaxScore));
        var rows = _context.PracticeAnswers.AsNoTracking().ToDictionary(a => a.QuestionId);
        Assert.Equal((true, true, 2m, 2m), (rows[right.Id].IsAnswered, rows[right.Id].IsCorrect, rows[right.Id].AwardedPoints, rows[right.Id].MaxPoints));
        Assert.Equal((true, false, 0m, 2m), (rows[wrong.Id].IsAnswered, rows[wrong.Id].IsCorrect, rows[wrong.Id].AwardedPoints, rows[wrong.Id].MaxPoints));
        Assert.Equal((false, false, 0m, 2m), (rows[skipped.Id].IsAnswered, rows[skipped.Id].IsCorrect, rows[skipped.Id].AwardedPoints, rows[skipped.Id].MaxPoints));
        Assert.Empty(_context.QuizAttempts); // kept apart from the exams
    }

    [Fact]
    public async Task AfterSubmitting_TheRunShowsItsResult_AndNothingChangesIt()
    {
        var quiz = await QuizAsync(2);
        var run = await RunAsync(quiz.Id);
        var all = run.Questions.ToDictionary(q => q.Id, Right);
        await _service.SubmitAsync(run.SessionId, Student, all);
        _context.ChangeTracker.Clear();

        var save = await _service.SaveAsync(run.SessionId, Student, new Dictionary<int, SubmittedAnswer>());
        var again = await _service.SubmitAsync(run.SessionId, Student, new Dictionary<int, SubmittedAnswer>());

        Assert.Equal(PracticeSaveState.Submitted, save.Value);
        Assert.Equal(4m, again.Value!.Score);
        var back = await RunAsync(quiz.Id);
        Assert.NotNull(back.SubmittedOn);
        Assert.Equal(4m, back.Result!.Score);
        Assert.All(back.Result.Questions, q => Assert.True(q.IsChosen(q.CorrectOptionId!.Value)));
    }

    [Fact]
    public async Task EditingAQuestion_KeepsTheSavedPick_AndTheStoredResult()
    {
        var quiz = await QuizAsync(1);
        var run = await RunAsync(quiz.Id);
        var question = run.Questions[0];
        await _service.SubmitAsync(run.SessionId, Student, new Dictionary<int, SubmittedAnswer> { [question.Id] = Right(question) });
        _context.ChangeTracker.Clear();

        // The teacher makes another option the right one and the question worth more
        var ids = question.Options.OrderBy(o => o.Order).Select(o => (int?)o.Id).ToList();
        var edit = await new QuestionBankService(_context).UpdateAsync(question.Id,
            new QuestionInput("Променен", new[] { "а", "б", "в", "г", "д" }, 1, 5, OptionIds: ids), Teacher, false);

        Assert.True(edit.Succeeded);
        var result = Assert.Single((await RunAsync(quiz.Id)).Result!.Questions);
        Assert.Equal("Променен", result.Question.Text);
        Assert.Equal(ids[0], result.SelectedOptionId);
        Assert.Equal((2m, 2, true), (result.AwardedPoints, result.Question.Points, result.IsCorrect));
    }

    [Fact]
    public async Task ASolvedPractice_DoesNotStopTheTeacherFromDeletingAQuestionOrTheQuiz()
    {
        var quiz = await QuizAsync(1);
        var run = await RunAsync(quiz.Id);
        await _service.SubmitAsync(run.SessionId, Student, run.Questions.ToDictionary(q => q.Id, Right));
        _context.ChangeTracker.Clear();

        Assert.True((await new QuestionBankService(_context).DeleteAsync(run.Questions[0].Id, Teacher, false)).Succeeded);
        Assert.True((await _quizzes.DeleteAsync(quiz.Id, Teacher, false)).Succeeded);
    }

    // ---------- programs ----------

    private static readonly CodeTestInput[] Tests = { new("2 3", "5") };

    private async Task<(PracticeService Service, Quiz Quiz, Question Code)> CodeQuizAsync(CodeRunResult result)
    {
        var runner = new Mock<ICodeRunner>();
        runner.Setup(r => r.RunAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);
        var quiz = (await _quizzes.CreateAsync(new QuizInput("Код", null, QuizMode.Practice, null), Teacher)).Value!;
        var code = (await _quizzes.AddQuestionAsync(quiz.Id,
            QuestionInput.CodeQuestion("Сбор", CodeLanguages.Python, Tests, points: 4, checkPenaltyPercent: 10), Teacher, false)).Value!;
        await _quizzes.SetPublishedAsync(quiz.Id, true, Teacher, false);
        _context.ChangeTracker.Clear();
        return (new PracticeService(_context, new QuizItemService(_context), new CodeGrader(runner.Object)), quiz, code);
    }

    private static Dictionary<int, SubmittedAnswer> Program(int questionId) => new() { [questionId] = SubmittedAnswer.Program("print(5)", "python3") };

    [Fact]
    public async Task Submit_AProgram_TakesThePenalty_AndKeepsHowItRan()
    {
        var (service, quiz, code) = await CodeQuizAsync(
            new CodeRunResult(CodeRunStatus.Completed, new List<CodeTestOutput> { new("5", "", 0, false) }));
        var run = (await service.GetOrStartAsync(quiz.Id, Student)).Value!;

        var result = (await service.SubmitAsync(run.SessionId, Student, Program(code.Id), new Dictionary<int, int> { [code.Id] = 2 })).Value!;

        Assert.Equal(3.2m, result.Score); // 4 points less 2 x 10%
        _context.ChangeTracker.Clear();
        var back = Assert.Single((await service.GetOrStartAsync(quiz.Id, Student)).Value!.Result!.Questions);
        Assert.Equal((3.2m, "print(5)"), (back.AwardedPoints, back.TypedText));
        Assert.Equal(2, back.CodeResults!.WrongChecks);
        Assert.True(Assert.Single(back.CodeResults.Tests).Passed);
    }

    [Fact]
    public async Task Submit_WhenTheSandboxIsDown_SavesTheAnswersButLeavesTheRunOpen()
    {
        var (service, quiz, code) = await CodeQuizAsync(CodeRunResult.Failed(CodeRunStatus.Unavailable, "down"));
        var run = (await service.GetOrStartAsync(quiz.Id, Student)).Value!;

        var result = await service.SubmitAsync(run.SessionId, Student, Program(code.Id));

        Assert.Equal(ServiceError.Conflict, result.Error);
        _context.ChangeTracker.Clear();
        var back = (await service.GetOrStartAsync(quiz.Id, Student)).Value!;
        Assert.Null(back.SubmittedOn);
        Assert.Equal("print(5)", back.Answers[code.Id].Text);
    }

    // ---------- starting over ----------

    [Fact]
    public async Task Restart_ArchivesTheRun_AndStartsAnother()
    {
        var quiz = await QuizAsync();
        var run = await RunAsync(quiz.Id);
        await _service.SaveAsync(run.SessionId, Student, run.Questions.ToDictionary(q => q.Id, Right));
        _context.ChangeTracker.Clear();

        var next = (await _service.RestartAsync(quiz.Id, Student)).Value!;

        Assert.NotEqual(run.SessionId, next.SessionId);
        Assert.Empty(next.Answers);
        Assert.Equal(next.SessionId, (await RunAsync(quiz.Id)).SessionId);
        var old = _context.PracticeSessions.AsNoTracking().Single(s => s.Id == run.SessionId);
        Assert.NotNull(old.ArchivedOn);
        Assert.NotNull(old.Answers);

        // A page still open on the old run can neither save nor submit it
        _context.ChangeTracker.Clear();
        var none = new Dictionary<int, SubmittedAnswer>();
        Assert.Equal(PracticeSaveState.Archived, (await _service.SaveAsync(run.SessionId, Student, none)).Value);
        Assert.Equal(ServiceError.Conflict, (await _service.SubmitAsync(run.SessionId, Student, none)).Error);
    }

    // ---------- hard and new questions ----------

    private async Task<PracticeRun> RestartAsync(int quizId, PracticeKind kind = PracticeKind.Full)
    {
        _context.ChangeTracker.Clear();
        return (await _service.RestartAsync(quizId, Student, kind)).Value!;
    }

    [Fact]
    public async Task Restart_DrawsHalfHardQuestions_AndTheRestNeverAnswered()
    {
        var quiz = await QuizAsync(4); // of 12
        var run = await RunAsync(quiz.Id);
        // Two wrong, one right, one skipped
        await _service.SubmitAsync(run.SessionId, Student, new Dictionary<int, SubmittedAnswer>
        {
            [run.Questions[0].Id] = Wrong(run.Questions[0]), [run.Questions[1].Id] = Wrong(run.Questions[1]),
            [run.Questions[2].Id] = Right(run.Questions[2])
        });

        Assert.Equal(2, (await RunAsync(quiz.Id)).HardCount);
        var next = (await RestartAsync(quiz.Id)).Questions.Select(q => q.Id).ToList();

        Assert.Equal(4, next.Count);
        Assert.Contains(run.Questions[0].Id, next);
        Assert.Contains(run.Questions[1].Id, next);
        Assert.DoesNotContain(run.Questions[2].Id, next); // known; the skipped one may come again, as new
    }

    [Fact]
    public async Task Restart_HardOnly_GivesOnlyTheHardQuestions_AlsoWhenTheyArePinned()
    {
        var quiz = (await _quizzes.CreateAsync(new QuizInput("Закачени", null, QuizMode.Practice, null), Teacher)).Value!;
        for (var i = 0; i < 4; i++)
        {
            await _quizzes.AddQuestionAsync(quiz.Id, new QuestionInput("В" + i, new[] { "да", "не" }, 0), Teacher, false);
        }
        await _quizzes.SetPublishedAsync(quiz.Id, true, Teacher, false);
        var run = await RunAsync(quiz.Id);
        var hard = run.Questions[1];
        await _service.SubmitAsync(run.SessionId, Student,
            run.Questions.ToDictionary(q => q.Id, q => q.Id == hard.Id ? Wrong(q) : Right(q)));

        // Right once: still hard; right twice in a row: no longer
        for (var i = 0; i < 2; i++)
        {
            var next = await RestartAsync(quiz.Id, PracticeKind.HardOnly);
            Assert.Equal(PracticeKind.HardOnly, next.Kind);
            Assert.Equal(hard.Id, Assert.Single(next.Questions).Id);
            await _service.SubmitAsync(next.SessionId, Student, next.Questions.ToDictionary(q => q.Id, Right));
        }

        var current = await RunAsync(quiz.Id);
        Assert.Equal(0, current.HardCount);
        _context.ChangeTracker.Clear();
        var refused = await _service.RestartAsync(quiz.Id, Student, PracticeKind.HardOnly);
        Assert.Equal(ServiceError.Conflict, refused.Error);
        Assert.Equal(current.SessionId, (await RunAsync(quiz.Id)).SessionId); // left as it was
        Assert.Equal(4, (await RestartAsync(quiz.Id)).Questions.Count); // the whole practice again
    }

    [Fact]
    public async Task HardQuestions_AreThoseOfThisStudent_AndOnlyWhatTheQuizCanServe()
    {
        var quiz = await QuizAsync(4);
        var other = await RunAsync(quiz.Id, "student-2");
        await _service.SubmitAsync(other.SessionId, "student-2", other.Questions.ToDictionary(q => q.Id, Wrong));
        var elsewhere = await QuizAsync(4); // a quiz on another section
        var run = await RunAsync(elsewhere.Id);
        await _service.SubmitAsync(run.SessionId, Student, run.Questions.ToDictionary(q => q.Id, Wrong));
        _context.ChangeTracker.Clear();

        Assert.Equal(ServiceError.Conflict, (await _service.RestartAsync(quiz.Id, Student, PracticeKind.HardOnly)).Error);
        Assert.Equal(4, (await RunAsync(elsewhere.Id)).HardCount);
    }

    [Fact]
    public async Task AProgramThatWasNotChecked_IsNotHard()
    {
        var (_, quiz, code) = await CodeQuizAsync(new CodeRunResult(CodeRunStatus.Completed, new List<CodeTestOutput>()));
        var run = await RunAsync(quiz.Id); // _service has no sandbox server
        await _service.SubmitAsync(run.SessionId, Student, Program(code.Id));

        Assert.Equal(0, (await RunAsync(quiz.Id)).HardCount);
    }

    [Fact]
    public async Task Restart_DropsARunWithoutAnswers()
    {
        var quiz = await QuizAsync();
        var run = await RunAsync(quiz.Id);
        _context.ChangeTracker.Clear();

        var next = (await _service.RestartAsync(quiz.Id, Student)).Value!;

        Assert.Equal(next.SessionId, Assert.Single(_context.PracticeSessions.AsNoTracking()).Id);
        Assert.NotEqual(run.SessionId, next.SessionId);
    }

    [Fact]
    public async Task Restart_KeepsOnlyTheNewestArchivedRuns_OfThisStudentAndQuiz()
    {
        var quiz = await QuizAsync();
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        PracticeSession Old(int day, string user) => new()
        {
            UserId = user, QuizId = quiz.Id, StartedOn = start.AddDays(day), ArchivedOn = start.AddDays(day), Answers = "{}"
        };
        _context.PracticeSessions.AddRange(Enumerable.Range(0, PracticeService.MaxArchived).Select(d => Old(d, Student)));
        _context.PracticeSessions.Add(Old(0, "student-2"));
        await _context.SaveChangesAsync();
        var run = await RunAsync(quiz.Id);
        await _service.SubmitAsync(run.SessionId, Student, new Dictionary<int, SubmittedAnswer>());
        _context.ChangeTracker.Clear();

        await _service.RestartAsync(quiz.Id, Student);

        var archived = _context.PracticeSessions.AsNoTracking().Where(s => s.ArchivedOn != null).ToList();
        Assert.Equal(PracticeService.MaxArchived, archived.Count(s => s.UserId == Student));
        Assert.DoesNotContain(archived, s => s.UserId == Student && s.StartedOn == start); // the oldest
        Assert.Contains(archived, s => s.Id == run.SessionId);
        Assert.Contains(archived, s => s.UserId == "student-2");
    }

    // ---------- the student's own list ----------

    private async Task<PagedResult<PracticeQuizItem>> OwnAsync(string user = Student, int page = 1, int pageSize = 10)
    {
        _context.ChangeTracker.Clear();
        return await _service.GetOwnAsync(user, page, pageSize);
    }

    [Fact]
    public async Task Own_ListsTheRunsOfAQuiz_TheNewestFirst_WithTheResults()
    {
        var quiz = await QuizAsync();
        var first = await RunAsync(quiz.Id);
        await _service.SubmitAsync(first.SessionId, Student, first.Questions.ToDictionary(q => q.Id, Right));
        var second = await RestartAsync(quiz.Id);
        await _service.SubmitAsync(second.SessionId, Student, new Dictionary<int, SubmittedAnswer>
        {
            [second.Questions[0].Id] = Right(second.Questions[0]), [second.Questions[1].Id] = Wrong(second.Questions[1])
        });
        var hard = await RestartAsync(quiz.Id, PracticeKind.HardOnly);
        await _service.SaveAsync(hard.SessionId, Student, hard.Questions.ToDictionary(q => q.Id, Right));

        var item = Assert.Single((await OwnAsync()).Items);

        Assert.Equal(("Дроби", true, 1), (item.Title, item.IsOpen, item.HardCount));
        Assert.Equal(new[] { hard.SessionId, second.SessionId, first.SessionId }, item.Runs.Select(r => r.SessionId));
        Assert.Equal((4, 2, 25), (item.Last!.Questions, item.Last.Answered, item.Last.Percent));
        Assert.Equal(first.SessionId, item.Best!.SessionId);
        Assert.Equal((PracticeKind.HardOnly, 1, 1), (item.Unfinished!.Kind, item.Unfinished.Questions, item.Unfinished.Answered));
    }

    [Fact]
    public async Task Own_LeavesOutWhatWasOnlyOpened_AndOtherStudents()
    {
        var quiz = await QuizAsync();
        await RunAsync(quiz.Id);
        var other = await RunAsync(quiz.Id, "student-2");
        await _service.SubmitAsync(other.SessionId, "student-2", new Dictionary<int, SubmittedAnswer>());

        Assert.Empty((await OwnAsync()).Items);
        Assert.Single((await OwnAsync("student-2")).Items);
    }

    [Fact]
    public async Task Own_PagesByQuiz_TheLatestPractisedFirst_AndClampsThePage()
    {
        var ids = new List<int>();
        foreach (var _ in Enumerable.Range(0, 3))
        {
            var run = await RunAsync((await QuizAsync()).Id);
            await _service.SubmitAsync(run.SessionId, Student, new Dictionary<int, SubmittedAnswer>());
            ids.Add(run.Quiz.Id);
        }

        var last = await OwnAsync(page: 9, pageSize: 2);

        Assert.Equal((3, 2), (last.TotalCount, last.Page));
        Assert.Equal(ids[0], Assert.Single(last.Items).QuizId);
        Assert.Equal(new[] { ids[2], ids[1] }, (await OwnAsync(page: -1, pageSize: 2)).Items.Select(i => i.QuizId));
    }

    [Fact]
    public async Task AQuizTakenDown_StaysListed_ButItsRunsDoNotOpen()
    {
        var quiz = await QuizAsync();
        var run = await RunAsync(quiz.Id);
        await _service.SubmitAsync(run.SessionId, Student, run.Questions.ToDictionary(q => q.Id, Wrong));
        await _quizzes.SetPublishedAsync(quiz.Id, false, Teacher, false);

        var item = Assert.Single((await OwnAsync()).Items);

        Assert.Equal((false, 0, 1), (item.IsOpen, item.HardCount, item.Runs.Count));
        Assert.Equal(ServiceError.NotFound, (await _service.GetRunAsync(run.SessionId, Student)).Error);
    }

    [Fact]
    public async Task GetRun_OpensAnArchivedResult_OnlyForItsStudent()
    {
        var quiz = await QuizAsync();
        var run = await RunAsync(quiz.Id);
        await _service.SubmitAsync(run.SessionId, Student, run.Questions.ToDictionary(q => q.Id, Right));
        await RestartAsync(quiz.Id);
        _context.ChangeTracker.Clear();

        var archived = (await _service.GetRunAsync(run.SessionId, Student)).Value!;

        Assert.NotNull(archived.ArchivedOn);
        Assert.Equal(8m, archived.Result!.Score);
        Assert.Equal(Shape(run), Shape(archived));
        Assert.Equal(ServiceError.NotFound, (await _service.GetRunAsync(run.SessionId, "student-2")).Error);
    }

    [Fact]
    public async Task GetRun_NeverSubmitted_ShowsTheAnswersOnlyOnceArchived()
    {
        var quiz = await QuizAsync();
        var run = await RunAsync(quiz.Id);
        var question = run.Questions[0];
        await _service.SaveAsync(run.SessionId, Student, new Dictionary<int, SubmittedAnswer> { [question.Id] = Right(question) });

        Assert.Null((await _service.GetRunAsync(run.SessionId, Student)).Value!.Result); // still being solved

        await RestartAsync(quiz.Id);
        _context.ChangeTracker.Clear();
        var archived = (await _service.GetRunAsync(run.SessionId, Student)).Value!;

        Assert.Null(archived.SubmittedOn);
        Assert.Equal(question.Id, Assert.Single(archived.Result!.Questions, q => q.IsCorrect).Question.Id);
        Assert.Equal(1, Assert.Single(Assert.Single((await OwnAsync()).Items).Runs).Answered);
    }

    [Fact]
    public async Task GetRun_NeverSubmittedProgram_IsShownWithoutRunningIt()
    {
        var (service, quiz, code) = await CodeQuizAsync(CodeRunResult.Failed(CodeRunStatus.Unavailable, "down"));
        var run = (await service.GetOrStartAsync(quiz.Id, Student)).Value!;
        await service.SaveAsync(run.SessionId, Student, Program(code.Id));
        await service.RestartAsync(quiz.Id, Student);
        _context.ChangeTracker.Clear();

        var shown = Assert.Single((await service.GetRunAsync(run.SessionId, Student)).Value!.Result!.Questions);

        Assert.Equal("print(5)", shown.TypedText);
        Assert.Null(shown.CodeResults);
    }
}
