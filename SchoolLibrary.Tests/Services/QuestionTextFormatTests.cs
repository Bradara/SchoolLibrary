using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Services;

/// <summary>The format of a question's text: plain text (every older question) or Markdown.</summary>
public class QuestionTextFormatTests
{
    private const string Owner = "teacher-1";

    private static QuestionInput Single(string text = "Колко е $\\frac{1}{2} + \\frac{1}{4}$?") =>
        new(text, new[] { "3/4", "2/6" }, 0);

    [Fact]
    public void Apply_KeepsTheFormat()
    {
        var question = new Question();

        QuestionContent.Apply(question, Single() with { Format = TextFormat.Markdown });

        Assert.Equal(TextFormat.Markdown, question.TextFormat);
    }

    [Fact]
    public void Apply_PlainByDefault_AndUnknownBecomesPlain()
    {
        var plain = new Question();
        var unknown = new Question();

        QuestionContent.Apply(plain, Single());
        QuestionContent.Apply(unknown, Single() with { Format = (TextFormat)7 });

        Assert.Equal(TextFormat.Plain, plain.TextFormat);
        Assert.Equal(TextFormat.Plain, unknown.TextFormat);
    }

    [Fact]
    public void ApplyInPlace_ChangesTheFormat()
    {
        var question = new Question();
        QuestionContent.Apply(question, Single());
        var id = 1;
        foreach (var option in question.Options)
        {
            option.Id = id++;
        }

        QuestionContent.ApplyInPlace(question, Single() with { Format = TextFormat.Markdown, OptionIds = new int?[] { 1, 2 } });

        Assert.Equal(TextFormat.Markdown, question.TextFormat);
    }

    [Fact]
    public void Validate_TextUpTo4000_IsAccepted()
    {
        Assert.Null(QuizService.ValidateQuestion(Single(new string('а', Question.TextMaxLength))));
        Assert.Equal("Въпросът не може да бъде по-дълъг от 4000 символа.",
            QuizService.ValidateQuestion(Single(new string('а', Question.TextMaxLength + 1))));
    }

    [Fact]
    public void Form_CarriesTheFormatBothWays()
    {
        var question = new Question { Type = QuestionType.SingleChoice, Text = "**Кое** е вярно?", TextFormat = TextFormat.Markdown, Points = 1 };
        question.Options.Add(new AnswerOption { Id = 5, Text = "А", Fraction = AnswerOption.FullCredit, Order = 1 });
        question.Options.Add(new AnswerOption { Id = 6, Text = "Б", Order = 2 });

        var form = QuestionFormViewModel.FromQuestion(question);

        Assert.Equal(TextFormat.Markdown, form.TextFormat);
        Assert.Equal(TextFormat.Markdown, form.ToInput().Format);
        Assert.Equal(TextFormat.Plain, new QuestionFormViewModel { Text = "x", Options = { "а", "б" }, CorrectIndex = 0 }.ToInput().Format);
    }

    [Theory]
    [InlineData(QuestionType.TrueFalse)]
    [InlineData(QuestionType.Description)]
    [InlineData(QuestionType.Code)]
    public void Form_EveryTypeCarriesTheFormat(QuestionType type)
    {
        var form = new QuestionFormViewModel { Type = type, Text = "Текст", TextFormat = TextFormat.Markdown };

        Assert.Equal(TextFormat.Markdown, form.ToInput().Format);
    }

    [Fact]
    public async Task Bank_SavesAndEditsTheFormat()
    {
        using var context = TestDbContextFactory.Create();
        var section = new Section { Name = "Дроби", OwnerId = Owner, CreatedOn = DateTime.UtcNow };
        context.Sections.Add(section);
        await context.SaveChangesAsync();
        var service = new QuestionBankService(context);

        var created = (await service.CreateAsync(section.Id, Single() with { Format = TextFormat.Markdown }, Owner, false)).Value!;
        Assert.Equal(TextFormat.Markdown, context.Questions.Single(q => q.Id == created.Id).TextFormat);

        var optionIds = created.Options.OrderBy(o => o.Order).Select(o => (int?)o.Id).ToList();
        var updated = await service.UpdateAsync(created.Id, Single() with { OptionIds = optionIds }, Owner, false);

        Assert.True(updated.Succeeded);
        Assert.Equal(TextFormat.Plain, context.Questions.Single(q => q.Id == created.Id).TextFormat);
    }
}
