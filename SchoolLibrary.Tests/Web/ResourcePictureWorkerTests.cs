using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SchoolLibrary.BackgroundJobs;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Web;

/// <summary>The background job that finds the pictures of new resources.</summary>
public class ResourcePictureWorkerTests
{
    private readonly Mock<IResourcePictureService> _pictures = new();

    private ResourcePictureWorker Worker()
    {
        var provider = new ServiceCollection().AddScoped(_ => _pictures.Object).BuildServiceProvider();
        return new ResourcePictureWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<ResourcePictureWorker>.Instance);
    }

    [Fact]
    public async Task Round_SaysHowLongToWait()
    {
        _pictures.SetupSequence(p => p.LookUpDueAsync(ResourcePictureWorker.BatchSize, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0)
            .ReturnsAsync(ResourcePictureWorker.BatchSize)
            .ThrowsAsync(new InvalidOperationException("database down"));

        Assert.Equal(ResourcePictureWorker.IdleWait, await Worker().RunRoundAsync());
        Assert.Equal(ResourcePictureWorker.BusyWait, await Worker().RunRoundAsync());
        Assert.Equal(ResourcePictureWorker.RetryWait, await Worker().RunRoundAsync());
    }

    [Fact]
    public async Task Worker_StopsCleanly_InTheMiddleOfALookup()
    {
        var called = new TaskCompletionSource();
        _pictures.Setup(p => p.LookUpDueAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async (int _, CancellationToken token) =>
            {
                called.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            });
        var worker = Worker();

        await worker.StartAsync(CancellationToken.None);
        await called.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
    }
}
