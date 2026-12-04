using SchoolLibrary.Data.Enums;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

/// <summary>A question text on one line of plain text (drop-downs, the list of a quiz's questions).</summary>
public class QuestionSummaryTests
{
    [Fact]
    public void Plain_IsOneLine_WithPictureMarkersNamed()
    {
        Assert.Equal("Виж [изображение] и **отговори**",
            QuestionSummary.Of("Виж [[img:1]]\nи   **отговори**", TextFormat.Plain));
    }

    [Fact]
    public void Markdown_LosesFormattingMarks()
    {
        Assert.Equal("Кое е вярно? а б",
            QuestionSummary.Of("## Кое е **вярно**?\n\n- а\n- б", TextFormat.Markdown));
    }

    [Fact]
    public void Markdown_KeepsFormulaSource()
    {
        Assert.Equal("Пресметнете $\\frac{1}{2}$.", QuestionSummary.Of("Пресметнете $\\frac{1}{2}$.", TextFormat.Markdown));
    }

    [Theory]
    [InlineData("```mermaid\nflowchart LR\n A --> B\n```", "[диаграма]")]
    [InlineData("```graph\ny = x^2\n```", "[графика]")]
    [InlineData("~~~geometry\nA = (0; 0)\n~~~", "[чертеж]")]
    public void Markdown_FiguresAreNamed(string block, string name)
    {
        Assert.Equal($"Схема: {name} край",
            QuestionSummary.Of($"Схема:\n\n{block}\n\nкрай", TextFormat.Markdown));
    }

    [Fact]
    public void Markdown_UnclosedFigure_TakesTheRest()
    {
        Assert.Equal("Схема: [графика]", QuestionSummary.Of("Схема:\n\n```graph\ny = x\nкрай", TextFormat.Markdown));
    }

    [Fact]
    public void Empty_IsEmpty()
    {
        Assert.Equal(string.Empty, QuestionSummary.Of(null, TextFormat.Markdown));
    }
}
