using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

public class QuestionHistoryTests
{
    // "+" is a full-credit answer, "-" any other, the oldest first
    [Theory]
    [InlineData("-", true)]
    [InlineData("+", false)]
    [InlineData("+-", true)]
    [InlineData("-+", true)]
    [InlineData("-++", false)]
    [InlineData("-+-+", true)]
    [InlineData("-++-", true)]
    public void AQuestion_IsHardAfterAWrongAnswer_UntilTwoRightOnesInARow(string answers, bool hard)
    {
        var history = QuestionHistory.From(answers.Select(a => (1, a == '+')));

        Assert.Equal(hard, history.Hard.Contains(1));
        Assert.Contains(1, history.Answered);
    }

    private static List<Question> Pool(params int[] ids) => ids.Select(id => new Question { Id = id }).ToList();

    private static int[] Draw(QuestionHistory history, int count, int seed, params int[] pool)
        => history.Draw(Pool(pool), count, new Random(seed)).Select(q => q.Id).Order().ToArray();

    [Fact]
    public void Draw_TakesHalfHard_ThenNew_AndLeavesTheKnownOut()
    {
        // 1-4 hard, 5-6 known, 7-10 new
        var history = QuestionHistory.From(new[] { (1, false), (2, false), (3, false), (4, false), (5, true), (6, true) });

        for (var seed = 0; seed < 20; seed++)
        {
            var drawn = Draw(history, 4, seed, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);

            Assert.Equal(2, drawn.Count(id => id <= 4));
            Assert.Equal(2, drawn.Count(id => id >= 7));
        }
    }

    [Fact]
    public void Draw_FillsUp_WithTheOtherHardOnes_AndThenWithTheKnown()
    {
        var history = QuestionHistory.From(new[] { (1, false), (2, false), (3, false), (4, true), (5, true) });

        Assert.Equal(new[] { 1, 2, 3, 6 }, Draw(history, 4, 7, 1, 2, 3, 4, 5, 6)); // one new, so all three hard
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, Draw(history, 6, 7, 1, 2, 3, 4, 5, 6));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, Draw(history, 50, 7, 1, 2, 3, 4, 5, 6));
    }

    [Fact]
    public void Draw_WithoutAnyHistory_IsJustRandom()
    {
        var history = QuestionHistory.From(Array.Empty<(int, bool)>());

        Assert.Equal(3, Draw(history, 3, 1, 1, 2, 3, 4, 5).Length);
        Assert.NotEqual(Draw(history, 3, 1, 1, 2, 3, 4, 5, 6, 7, 8), Draw(history, 3, 2, 1, 2, 3, 4, 5, 6, 7, 8));
    }
}
