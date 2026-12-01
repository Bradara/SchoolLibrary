using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SchoolLibrary.BackgroundJobs;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Web;

/// <summary>The background job that hands in exam attempts whose time ran out while the page was closed.</summary>
public class ExpiredExamsWorkerTests
{
    private static ExpiredExamsWorker Worker(Mock<IQuizService> quizzes, TimeProvider? time = null)
    {
        var provider = new ServiceCollection().AddScoped(_ => quizzes.Object).BuildServiceProvider();
        return new ExpiredExamsWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExpiredExamsWorker>.Instance, time);
    }

    [Theory]
    [InlineData(0, 30)]                                // nothing expired: wait
    [InlineData(3, 30)]                                // a few handed in: wait
    [InlineData(ExpiredExamsWorker.BatchSize, 0)]      // a full round: there may be more, go on at once
    public async Task Round_SaysHowLongToWait(int submitted, int seconds)
    {
        var quizzes = new Mock<IQuizService>();
        quizzes.Setup(q => q.SubmitExpiredAsync(It.IsAny<DateTime>(), ExpiredExamsWorker.BatchSize)).ReturnsAsync(submitted);

        Assert.Equal(TimeSpan.FromSeconds(seconds), await Worker(quizzes).RunRoundAsync());
    }

    [Fact]
    public async Task Round_PassesTheCurrentUtcTime()
    {
        var now = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var time = new Mock<TimeProvider>();
        time.Setup(t => t.GetUtcNow()).Returns(now);
        var quizzes = new Mock<IQuizService>();

        await Worker(quizzes, time.Object).RunRoundAsync();

        quizzes.Verify(q => q.SubmitExpiredAsync(now.UtcDateTime, ExpiredExamsWorker.BatchSize), Times.Once);
    }

    [Fact]
    public async Task Round_Failure_WaitsAndTriesAgainLater()
    {
        var quizzes = new Mock<IQuizService>();
        quizzes.Setup(q => q.SubmitExpiredAsync(It.IsAny<DateTime>(), It.IsAny<int>()))
            .ThrowsAsync(new InvalidOperationException("database down"));

        Assert.Equal(ExpiredExamsWorker.RetryWait, await Worker(quizzes).RunRoundAsync());
    }

    [Fact]
    public async Task Worker_ChecksWhenStarted_AndStopsCleanly()
    {
        var quizzes = new Mock<IQuizService>();
        var called = new TaskCompletionSource();
        quizzes.Setup(q => q.SubmitExpiredAsync(It.IsAny<DateTime>(), It.IsAny<int>()))
            .Callback(() => called.TrySetResult())
            .ReturnsAsync(0);
        var worker = Worker(quizzes);

        await worker.StartAsync(CancellationToken.None);
        await called.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(CancellationToken.None);
    }
}
