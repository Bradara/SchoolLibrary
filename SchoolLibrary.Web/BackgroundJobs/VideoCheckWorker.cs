using SchoolLibrary.Services.Resources.Videos;

namespace SchoolLibrary.BackgroundJobs
{
    /// <summary>
    /// Asks YouTube about the videos of the resources: the pictures of new ones, and again before what is kept gets too
    /// old. It runs without an API key too, to delete what may no longer be kept.
    /// </summary>
    public class VideoCheckWorker : BackgroundService
    {
        /// <summary>Videos per round: one request to the API, then their pictures one after another.</summary>
        public const int BatchSize = 25;

        public static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(2);
        public static readonly TimeSpan RetryWait = TimeSpan.FromHours(1);

        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<VideoCheckWorker> _logger;

        public VideoCheckWorker(IServiceScopeFactory scopes, ILogger<VideoCheckWorker> logger)
        {
            _scopes = scopes;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(await RunRoundAsync(stoppingToken), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        /// <summary>Checks one round of videos and says how long to wait before the next round.</summary>
        public async Task<TimeSpan> RunRoundAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var videos = scope.ServiceProvider.GetRequiredService<IVideoCheckService>();
                switch (await videos.CheckDueAsync(BatchSize, cancellationToken))
                {
                    case VideoCheckOutcome.More:
                        return BusyWait;
                    case VideoCheckOutcome.Outage:
                        _logger.LogWarning("YouTube did not answer as expected (check YouTube:ApiKey and its quota). Trying again in an hour.");
                        return RetryWait;
                    default:
                        return IdleWait;
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Checking the videos failed.");
                return RetryWait;
            }
        }
    }
}
