using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

public class QuizSolvingTests
{
    private const string Owner = "teacher-1";

    // A quiz built by hand (no database), for the pure grading logic.
    private static Quiz TwoQuestionQuiz()
        => new()
        {
            Questions = new List<Question>
            {
                new()
                {
                    Id = 1, Order = 1,
                    Options = new List<AnswerOption> { new() { Id = 10, IsCorrect = true }, new() { Id = 11 } }
                },
                new()
                {
                    Id = 2, Order = 2,
                    Options = new List<AnswerOption> { new() { Id = 20 }, new() { Id = 21, IsCorrect = true } }
                }
            }
        };

    // ---------- QuizGrading (pure) ----------

    [Fact]
    public void Grade_AllCorrect_GivesTheFullScore()
    {
        var answers = new Dictionary<int, int?> { [1] = 10, [2] = 21 };

        var result = QuizGrading.Grade(TwoQuestionQuiz(), SubmittedAnswer.FromChoices(answers));

        Assert.Equal(2, result.Score);
        Assert.Equal(2, result.MaxScore);
        Assert.All(result.Questions, q => Assert.True(q.IsCorrect));
    }

    [Fact]
    public void Grade_ReportsWrongAndUnansweredPerQuestion()
    {
        // Q1 wrong (picked 11, correct 10); Q2 left unanswered
        var answers = new Dictionary<int, int?> { [1] = 11 };

        var result = QuizGrading.Grade(TwoQuestionQuiz(), SubmittedAnswer.FromChoices(answers));

        Assert.Equal(0, result.Score);

        var q1 = result.Questions[0];
        Assert.False(q1.IsCorrect);
        Assert.Equal(11, q1.SelectedOptionId);
        Assert.Equal(10, q1.CorrectOptionId);

        var q2 = result.Questions[1];
        Assert.False(q2.IsCorrect);
        Assert.Null(q2.SelectedOptionId);
        Assert.Equal(21, q2.CorrectOptionId);
    }

    [Fact]
    public void Grade_KeepsTheQuestionOrder()
    {
        var result = QuizGrading.Grade(TwoQuestionQuiz(), SubmittedAnswer.FromChoices(new Dictionary<int, int?>()));

        Assert.Equal(new[] { 1, 2 }, result.Questions.Select(q => q.Question.Id));
    }

    [Fact]
    public void Grade_WeighsEachQuestionByItsPoints()
    {
        var quiz = new Quiz
        {
            Questions = new List<Question>
            {
                new()
                {
                    Id = 1, Order = 1, Points = 2,
                    Options = new List<AnswerOption> { new() { Id = 10, IsCorrect = true }, new() { Id = 11 } }
                },
                new()
                {
                    Id = 2, Order = 2, Points = 3,
                    Options = new List<AnswerOption> { new() { Id = 20 }, new() { Id = 21, IsCorrect = true } }
                }
            }
        };

        // First question right (2 pts), second wrong (0 of 3)
        var result = QuizGrading.Grade(quiz, SubmittedAnswer.FromChoices(new Dictionary<int, int?> { [1] = 10, [2] = 20 }));

        Assert.Equal(2, result.Score);
        Assert.Equal(5, result.MaxScore);
        Assert.Equal(40, result.Percent);
        Assert.Equal(3, result.Grade);
        Assert.Equal("Среден", result.GradeLabel);
    }

    // ---------- QuizGradeScale (pure) ----------

    [Theory]
    [InlineData(0, 10, 2)]    // 0%
    [InlineData(2, 10, 2)]    // 20% -> below 30
    [InlineData(3, 10, 3)]    // 30% -> exactly the 3 threshold
    [InlineData(5, 10, 4)]    // 50% -> the 4 threshold
    [InlineData(7, 10, 5)]    // 70% -> the 5 threshold
    [InlineData(85, 100, 6)]  // 85% -> the 6 threshold
    [InlineData(10, 10, 6)]   // 100%
    public void GradeScale_MapsPercentageToGrade(int score, int maxScore, int expectedGrade)
    {
        Assert.Equal(expectedGrade, QuizGradeScale.Grade(score, maxScore));
    }

    [Theory]
    [InlineData(2.99, 10, 2)]   // 29.9% -> just below the 3 threshold
    [InlineData(4.5, 9, 4)]     // 50% with a half point
    [InlineData(8.49, 10, 5)]   // 84.9% -> just below the 6 threshold
    [InlineData(8.5, 10, 6)]    // 85% exactly
    public void GradeScale_WithFractionalPoints_ComparesTheExactRatio(double score, int maxScore, int expectedGrade)
    {
        Assert.Equal(expectedGrade, QuizGradeScale.Grade((decimal)score, maxScore));
    }

    [Theory]
    [InlineData(1, 3, 33)]
    [InlineData(2, 3, 67)]
    [InlineData(2.5, 10, 25)]
    [InlineData(0.5, 200, 0)]   // 0.25% rounds down
    [InlineData(1, 200, 1)]     // 0.5% rounds away from zero
    public void GradeScale_Percent_RoundsFractionalPoints(double score, int maxScore, int expected)
    {
        Assert.Equal(expected, QuizGradeScale.Percent((decimal)score, maxScore));
    }

    // ---------- QuizPoints (pure) ----------

    [Theory]
    [InlineData(5, "5")]
    [InlineData(0, "0")]
    [InlineData(2.5, "2,5")]
    [InlineData(3.333, "3,33")]
    [InlineData(0.125, "0,13")]   // rounds away from zero
    [InlineData(-1.5, "-1,5")]
    public void Points_FormatWithADecimalCommaAndNoTrailingZeros(double points, string expected)
    {
        Assert.Equal(expected, QuizPoints.Format((decimal)points));
    }

    [Fact]
    public void Points_IgnoreTheStoredScale()
    {
        // PostgreSQL returns numeric(7,2) as 5.00; it must still read as a whole number
        Assert.Equal("5", QuizPoints.Format(5.00m));
    }

    [Fact]
    public void GradeScale_WithNothingToGrade_IsTheLowestGrade()
    {
        Assert.Equal(2, QuizGradeScale.Grade(0, 0));
        Assert.Equal(0, QuizGradeScale.Percent(0, 0));
    }

    [Theory]
    [InlineData(2, "Слаб")]
    [InlineData(3, "Среден")]
    [InlineData(4, "Добър")]
    [InlineData(5, "Много добър")]
    [InlineData(6, "Отличен")]
    public void GradeScale_LabelsEachGrade(int grade, string expected)
    {
        Assert.Equal(expected, QuizGradeScale.Label(grade));
    }

    // ---------- Service: solving a practice quiz ----------

    private static async Task<Quiz> PublishedPracticeAsync(QuizService service, int questions = 2)
    {
        var quiz = (await service.CreateAsync(new QuizInput("Упражнение", null, QuizMode.Practice, null), Owner)).Value!;
        for (var i = 0; i < questions; i++)
        {
            await service.AddQuestionAsync(quiz.Id, new QuestionInput("Въпрос " + i, new[] { "верен", "грешен" }, 0), Owner, false);
        }

        await service.SetPublishedAsync(quiz.Id, true, Owner, false);
        return quiz;
    }

    [Fact]
    public async Task GetPracticeSetAsync_ReturnsPublishedPracticeWithQuestionsAndOptions()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));
        var quiz = await PublishedPracticeAsync(service);

        var result = await service.GetPracticeSetAsync(quiz.Id);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Value!.Questions.Count);
        Assert.All(result.Value.Questions, q => Assert.Equal(2, q.Options.Count));
    }

    [Fact]
    public async Task GetPracticeSetAsync_FailsAsNotFound_ForUnpublishedQuiz()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));
        var quiz = (await service.CreateAsync(new QuizInput("Чернова", null, QuizMode.Practice, null), Owner)).Value!;
        await service.AddQuestionAsync(quiz.Id, new QuestionInput("В", new[] { "а", "б" }, 0), Owner, false);
        // not published

        Assert.Equal(ServiceError.NotFound, (await service.GetPracticeSetAsync(quiz.Id)).Error);
    }

    [Fact]
    public async Task GetPracticeSetAsync_FailsAsNotFound_ForAnExam()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));
        var quiz = (await service.CreateAsync(new QuizInput("Изпит", null, QuizMode.Exam, 30), Owner)).Value!;
        await service.AddQuestionAsync(quiz.Id, new QuestionInput("В", new[] { "а", "б" }, 0), Owner, false);
        await service.SetPublishedAsync(quiz.Id, true, Owner, false);

        Assert.Equal(ServiceError.NotFound, (await service.GetPracticeSetAsync(quiz.Id)).Error);
    }

    [Fact]
    public async Task GetPracticeSetAsync_FailsAsNotFound_WhenMissing()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));

        Assert.Equal(ServiceError.NotFound, (await service.GetPracticeSetAsync(999)).Error);
    }

    [Fact]
    public async Task GradePracticeAsync_GradesThePickedAnswers()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));
        var quiz = await PublishedPracticeAsync(service);
        var set = (await service.GetPracticeSetAsync(quiz.Id)).Value!;
        var questionIds = set.Questions.Select(q => q.Id).ToList();

        // Answer the first question correctly (the option marked correct), skip the second
        var first = set.Questions.First();
        var correctId = first.Options.Single(o => o.IsCorrect).Id;
        var answers = new Dictionary<int, int?> { [first.Id] = correctId };

        var result = await service.GradePracticeAsync(quiz.Id, questionIds, SubmittedAnswer.FromChoices(answers));

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Value!.Score);
        Assert.Equal(2, result.Value!.MaxScore);
    }

    [Fact]
    public async Task GradePracticeAsync_Unpublished_FailsAsNotFound()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));
        var quiz = (await service.CreateAsync(new QuizInput("Чернова", null, QuizMode.Practice, null), Owner)).Value!;

        var result = await service.GradePracticeAsync(quiz.Id, new List<int>(), new Dictionary<int, SubmittedAnswer>());

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task GetPracticeSetAsync_WithItems_ResolvesTheRandomDraw()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));
        var quiz = (await service.CreateAsync(new QuizInput("Упражнение", null, QuizMode.Practice, null), Owner)).Value!;

        var section = new Section { Name = "Раздел", OwnerId = Owner, CreatedOn = DateTime.UtcNow };
        context.Sections.Add(section);
        await context.SaveChangesAsync();
        for (var i = 1; i <= 5; i++)
        {
            context.Questions.Add(new Question
            {
                SectionId = section.Id,
                Text = "Банка " + i,
                Points = 1,
                Options = new List<AnswerOption>
                {
                    new() { Text = "верен", IsCorrect = true, Order = 1 },
                    new() { Text = "грешен", Order = 2 }
                }
            });
        }
        await context.SaveChangesAsync();
        await new QuizItemService(context).AddRandomSectionAsync(quiz.Id, section.Id, 2, Owner, false);
        await service.SetPublishedAsync(quiz.Id, true, Owner, false);

        var set = (await service.GetPracticeSetAsync(quiz.Id)).Value!;

        Assert.Equal(2, set.Questions.Count);
    }

    [Fact]
    public async Task GetPracticeSetAsync_WithASeed_RepeatsTheDrawAndTheOrder()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));
        var quiz = (await service.CreateAsync(new QuizInput("Упражнение", null, QuizMode.Practice, null), Owner)).Value!;
        var section = new Section { Name = "Раздел", OwnerId = Owner, CreatedOn = DateTime.UtcNow };
        context.Sections.Add(section);
        await context.SaveChangesAsync();
        for (var i = 1; i <= 20; i++)
        {
            context.Questions.Add(new Question
            {
                SectionId = section.Id,
                Text = "Банка " + i,
                Options = Enumerable.Range(1, 5).Select(o => new AnswerOption { Text = "О" + o, IsCorrect = o == 1, Order = o }).ToList()
            });
        }
        await context.SaveChangesAsync();
        await new QuizItemService(context).AddRandomSectionAsync(quiz.Id, section.Id, 8, Owner, false);
        await service.SetPublishedAsync(quiz.Id, true, Owner, false);

        async Task<string> DrawAsync(int seed) => string.Join(";", (await service.GetPracticeSetAsync(quiz.Id, seed)).Value!.Questions
            .Select(q => $"{q.Id}:{string.Join(",", q.Options.Select(o => o.Id))}"));

        var first = await DrawAsync(42);

        Assert.Equal(first, await DrawAsync(42));
        Assert.NotEqual(first, await DrawAsync(43));
    }

    // ---------- Service: browsing practice quizzes ----------

    [Fact]
    public async Task GetPublishedPracticeAsync_ReturnsOnlyPublishedPractice_WithQuestionCounts()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));

        var published = await PublishedPracticeAsync(service, questions: 3);

        // an unpublished practice quiz and a published exam must not appear
        await service.CreateAsync(new QuizInput("Чернова", null, QuizMode.Practice, null), Owner);
        var exam = (await service.CreateAsync(new QuizInput("Изпит", null, QuizMode.Exam, 30), Owner)).Value!;
        await service.AddQuestionAsync(exam.Id, new QuestionInput("В", new[] { "а", "б" }, 0), Owner, false);
        await service.SetPublishedAsync(exam.Id, true, Owner, false);

        var page = await service.GetPublishedPracticeAsync(1, 10);

        var item = Assert.Single(page.Items);
        Assert.Equal(published.Id, item.Quiz.Id);
        Assert.Equal(3, item.QuestionCount);
    }

    [Fact]
    public async Task GetPublishedPracticeAsync_OrdersByTitleAndPaginates()
    {
        using var context = TestDbContextFactory.Create();
        var service = new QuizService(context, new QuizItemService(context));
        foreach (var title in new[] { "Веднъж", "Алфа", "Бета" })
        {
            var quiz = (await service.CreateAsync(new QuizInput(title, null, QuizMode.Practice, null), Owner)).Value!;
            await service.AddQuestionAsync(quiz.Id, new QuestionInput("В", new[] { "а", "б" }, 0), Owner, false);
            await service.SetPublishedAsync(quiz.Id, true, Owner, false);
        }

        var firstPage = await service.GetPublishedPracticeAsync(page: 1, pageSize: 2);

        Assert.Equal(3, firstPage.TotalCount);
        Assert.Equal(new[] { "Алфа", "Бета" }, firstPage.Items.Select(i => i.Quiz.Title));
    }
}
