using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SchoolLibrary.BackgroundJobs;
using SchoolLibrary.Services.Resources.Videos;

namespace SchoolLibrary.Tests.Web;

/// <summary>The background job that checks the videos on YouTube.</summary>
public class VideoCheckWorkerTests
{
    private readonly Mock<IVideoCheckService> _videos = new();

    private VideoCheckWorker Worker()
    {
        var provider = new ServiceCollection().AddScoped(_ => _videos.Object).BuildServiceProvider();
        return new VideoCheckWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<VideoCheckWorker>.Instance);
    }

    [Fact]
    public async Task Round_SaysHowLongToWait()
    {
        _videos.SetupSequence(p => p.CheckDueAsync(VideoCheckWorker.BatchSize, It.IsAny<CancellationToken>()))
            .ReturnsAsync(VideoCheckOutcome.Done)
            .ReturnsAsync(VideoCheckOutcome.More)
            .ReturnsAsync(VideoCheckOutcome.Outage)
            .ThrowsAsync(new InvalidOperationException("database down"));

        Assert.Equal(VideoCheckWorker.IdleWait, await Worker().RunRoundAsync());
        Assert.Equal(VideoCheckWorker.BusyWait, await Worker().RunRoundAsync());
        Assert.Equal(VideoCheckWorker.RetryWait, await Worker().RunRoundAsync());
        Assert.Equal(VideoCheckWorker.RetryWait, await Worker().RunRoundAsync());
    }

    [Fact]
    public async Task Worker_StopsCleanly_InTheMiddleOfALookup()
    {
        var called = new TaskCompletionSource();
        _videos.Setup(p => p.CheckDueAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async (int _, CancellationToken token) =>
            {
                called.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return VideoCheckOutcome.Done;
            });
        var worker = Worker();

        await worker.StartAsync(CancellationToken.None);
        await called.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
    }
}
