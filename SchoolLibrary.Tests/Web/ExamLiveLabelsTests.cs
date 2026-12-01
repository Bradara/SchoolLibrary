using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The labels on the teacher's page for watching an exam.</summary>
public class ExamLiveLabelsTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, true)]
    [InlineData(75, true)]
    [InlineData(76, false)]
    public void IsActive_WithinTheWindow(int secondsAgo, bool expected)
        => Assert.Equal(expected, ExamLiveLabels.IsActive(Now.AddSeconds(-secondsAgo), Now));

    [Fact]
    public void IsActive_NeverSeen_IsFalse()
        => Assert.False(ExamLiveLabels.IsActive(null, Now));

    [Theory]
    [InlineData(2, "сега")]
    [InlineData(20, "преди 20 сек.")]
    [InlineData(190, "преди 3 мин.")]
    [InlineData(7300, "преди 2 ч.")]
    public void LastSeen_SaysHowLongAgo(int secondsAgo, string expected)
        => Assert.Equal(expected, ExamLiveLabels.LastSeen(Now.AddSeconds(-secondsAgo), Now));

    [Fact]
    public void LastSeen_NeverSeen()
        => Assert.Equal("няма връзка", ExamLiveLabels.LastSeen(null, Now));

    [Theory]
    [InlineData(40, "остават 40 сек.")]
    [InlineData(61, "остават 2 мин.")]
    [InlineData(600, "остават 10 мин.")]
    [InlineData(0, "времето изтече")]
    [InlineData(-30, "времето изтече")]
    public void Remaining_UntilTheDeadline(int secondsLeft, string expected)
        => Assert.Equal(expected, ExamLiveLabels.Remaining(Now.AddSeconds(secondsLeft), Now));

    [Fact]
    public void Remaining_WithoutATimeLimit_IsNull()
        => Assert.Null(ExamLiveLabels.Remaining(null, Now));
}
