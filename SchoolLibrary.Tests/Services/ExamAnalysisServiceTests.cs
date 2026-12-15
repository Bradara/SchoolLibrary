using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

/// <summary>The analysis of a class exam: topics, questions and students below the threshold.</summary>
public class ExamAnalysisServiceTests : IDisposable
{
    private const string Owner = "teacher-1";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly QuizService _quizzes;
    private readonly ExamAnalysisService _service;
    private ExamAssignment _exam = null!;

    public ExamAnalysisServiceTests()
    {
        _quizzes = new QuizService(_context, new QuizItemService(_context));
        _service = new ExamAnalysisService(_context);
    }

    public void Dispose() => _context.Dispose();

    // A class exam with the given questions: a section name puts one in the bank, null straight in the quiz
    private async Task<List<Question>> ExamAsync(params (string? Section, QuestionInput Input)[] questions)
    {
        var quiz = (await _quizzes.CreateAsync(new QuizInput("Дроби", null, QuizMode.Practice, null), Owner)).Value!;
        var root = new Section { Name = "Математика", OwnerId = Owner, CreatedOn = DateTime.UtcNow };
        _context.Sections.Add(root);
        await _context.SaveChangesAsync();
        var bank = new QuestionBankService(_context);
        var ids = new List<int>();
        foreach (var (name, input) in questions)
        {
            if (name == null)
            {
                await _quizzes.AddQuestionAsync(quiz.Id, input, Owner, false);
                ids.Add(_context.Questions.Max(q => q.Id));
                continue;
            }

            var section = _context.Sections.FirstOrDefault(s => s.Name == name);
            if (section == null)
            {
                section = new Section { Name = name, ParentId = root.Id, OwnerId = Owner, CreatedOn = DateTime.UtcNow };
                _context.Sections.Add(section);
                await _context.SaveChangesAsync();
            }

            var question = (await bank.CreateAsync(section.Id, input, Owner, false)).Value!;
            _context.QuizItems.Add(new QuizItem { QuizId = quiz.Id, QuestionId = question.Id, Order = ids.Count + 1 });
            await _context.SaveChangesAsync();
            ids.Add(question.Id);
        }

        var schoolClass = (await new SchoolClassService(_context).CreateAsync("5А", Owner)).Value!;
        _exam = (await new ExamAssignmentService(_context).CreateAsync(
            new ExamAssignmentInput(quiz.Id, schoolClass.Id, null, null), Owner, false)).Value!;
        _context.ChangeTracker.Clear();
        var loaded = await _context.Questions.AsNoTracking().Include(q => q.Options).ToListAsync();
        return ids.Select(id => loaded.Single(q => q.Id == id)).ToList();
    }

    private async Task SolveAsync(string name, string number, params (Question Question, SubmittedAnswer Answer)[] answers)
    {
        _context.ChangeTracker.Clear();
        var attempt = (await _quizzes.StartExamAsync(_exam.Code, name, number)).Value!;
        Assert.True((await _quizzes.SubmitExamAsync(attempt.Token, answers.ToDictionary(a => a.Question.Id, a => a.Answer))).Succeeded);
        _context.ChangeTracker.Clear();
    }

    private async Task<ExamAnalysis> AnalyseAsync() => (await _service.GetAsync(_exam.Id, Owner, false)).Value!;

    private static SubmittedAnswer Pick(Question q, string text) => SubmittedAnswer.Choice(q.Options.Single(o => o.Text == text).Id);

    private static QuestionInput Choice(string text, int points = 1) => new(text, new[] { "да", "не", "може би" }, 0, points);

    [Fact]
    public async Task Topics_AreTheBankSections_TheWeakestFirst_WithTheWeakStudents()
    {
        var q = await ExamAsync(("Събиране", Choice("A")), ("Делене", Choice("B", 3)), (null, Choice("C")),
            (null, QuestionInput.Description("Прочетете")));
        await SolveAsync("Мария", "10", (q[0], Pick(q[0], "да")), (q[1], Pick(q[1], "не")), (q[2], Pick(q[2], "да")));
        await SolveAsync("Иван", "2", (q[0], Pick(q[0], "да")), (q[1], Pick(q[1], "не")), (q[2], Pick(q[2], "не")));

        var result = await AnalyseAsync();

        Assert.Equal(new[] { "Математика > Делене", "Без тема", "Математика > Събиране" }, result.Topics.Select(t => t.Path));
        Assert.Equal(new[] { 0, 50, 100 }, result.Topics.Select(t => t.Result.Percent));
        Assert.Equal(new[] { true, false, false }, result.Topics.Select(t => t.Result.IsWeak)); // 50% is not weak
        Assert.Equal(new[] { 2, 1, 0 }, result.Topics.Select(t => t.WeakStudents));
        Assert.Equal((1, 2), (result.Topics[0].Questions, result.Topics[0].Students));
        Assert.Null(result.Topics[1].SectionId);

        Assert.Equal(new[] { "Иван", "Мария" }, result.Students.Select(s => s.Name)); // by class number: 2, 10
        Assert.Equal(new[] { 20, 40 }, result.Students.Select(s => s.Result.Percent));
        Assert.Equal(30, result.AveragePercent);
        Assert.Equal(0, result.Students[0].Topics[0].Percent);
        Assert.Equal(3, result.Questions.Count); // the description is not a question
    }

    [Fact]
    public async Task Questions_TellSkippedFromWrong_AndCountTheCommonMistakes()
    {
        var q = await ExamAsync(("Т", Choice("A")));
        await SolveAsync("А", "1", (q[0], Pick(q[0], "да")));
        await SolveAsync("Б", "2", (q[0], Pick(q[0], "може би")));
        await SolveAsync("В", "3", (q[0], Pick(q[0], "не")));
        await SolveAsync("Г", "4", (q[0], Pick(q[0], "може би")));
        await SolveAsync("Д", "5");

        var question = Assert.Single((await AnalyseAsync()).Questions);

        Assert.Equal((1, 0, 3, 1, 5), (question.Correct, question.Partial, question.Wrong, question.Skipped, question.Answers));
        Assert.Equal(20, question.Result.Percent);
        Assert.Equal(new[] { new CommonMistake("може би", 2), new CommonMistake("не", 1) }, question.Mistakes);
    }

    [Fact]
    public async Task Mistakes_OfTheOtherTypes_SayWhatWasWrong()
    {
        var q = await ExamAsync(
            ("Т", QuestionInput.MultipleChoice("М", new[] { "a", "b", "c" }, new[] { 0, 1 }, 2)),
            ("Т", QuestionInput.ShortAnswer("К", new[] { "Париж" })),
            ("Т", QuestionInput.Matching("С", new[] { ("куче", "бау"), ("котка", "мяу") }, 2)));
        SubmittedAnswer Ticked(params string[] texts)
            => SubmittedAnswer.Choices(q[0].Options.Where(o => texts.Contains(o.Text)).Select(o => o.Id));
        SubmittedAnswer Matched(string dog, string cat) => SubmittedAnswer.Matched(new Dictionary<int, string?>
        {
            [q[2].Options.Single(o => o.Text == "куче").Id] = dog, [q[2].Options.Single(o => o.Text == "котка").Id] = cat
        });
        await SolveAsync("А", "1", (q[0], Ticked("a")), (q[1], SubmittedAnswer.Typed("  Лондон ")), (q[2], Matched("мяу", "мяу")));
        await SolveAsync("Б", "2", (q[0], Ticked("a", "b", "c")), (q[1], SubmittedAnswer.Typed("лондон")), (q[2], Matched("бау", "мяу")));

        var questions = (await AnalyseAsync()).Questions.ToDictionary(a => a.Question.Id);

        Assert.Equal(new[] { new CommonMistake("отметнат: c", 1), new CommonMistake("пропуснат: b", 1) }, questions[q[0].Id].Mistakes);
        var typed = Assert.Single(questions[q[1].Id].Mistakes); // the same answer in another case
        Assert.Equal(("лондон", 2), (typed.Text.ToLowerInvariant(), typed.Count));
        Assert.Equal(new CommonMistake("куче → мяу", 1), Assert.Single(questions[q[2].Id].Mistakes));
        Assert.Equal((1, 1), (questions[q[2].Id].Correct, questions[q[2].Id].Partial));
    }

    [Fact]
    public async Task TheTeachersPointsCount_AndAProgramNotCheckedYetIsLeftOut()
    {
        var q = await ExamAsync(("Т", Choice("A", 2)), ("К", Choice("B", 4)));
        await SolveAsync("А", "1", (q[0], Pick(q[0], "не")), (q[1], Pick(q[1], "не")));
        (await _context.AttemptAnswers.SingleAsync(a => a.QuestionId == q[0].Id)).ManualPoints = 2;
        (await _context.AttemptAnswers.SingleAsync(a => a.QuestionId == q[1].Id)).CodeCheckPending = true;
        await _context.SaveChangesAsync();

        var result = await AnalyseAsync();

        Assert.Equal(1, result.PendingCode);
        var question = Assert.Single(result.Questions);
        Assert.Equal((1, 100), (question.Correct, question.Result.Percent));
        Assert.Empty(question.Mistakes);
        Assert.Equal(100, Assert.Single(result.Students).Result.Percent);
    }

    [Fact]
    public async Task UnfinishedAttempts_AreOnlyCounted()
    {
        await ExamAsync(("Т", Choice("A")));
        await _quizzes.StartExamAsync(_exam.Code, "А", "1");

        var result = await AnalyseAsync();

        Assert.Equal(1, result.UnfinishedCount);
        Assert.Empty(result.Students);
        Assert.Empty(result.Topics);
        Assert.Equal(0, result.AveragePercent);
    }

    [Fact]
    public async Task OnlyTheTeacherOfTheClassOrAnAdministrator()
    {
        await ExamAsync(("Т", Choice("A")));

        Assert.Equal(ServiceError.Forbidden, (await _service.GetAsync(_exam.Id, "teacher-2", false)).Error);
        Assert.True((await _service.GetAsync(_exam.Id, "admin", true)).Succeeded);
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(999, Owner, false)).Error);
    }
}
