using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.BackgroundJobs
{
    /// <summary>
    /// Finds pictures for the cards of new resources from Wikipedia and PhET, so that adding a resource does not wait
    /// for another site.
    /// </summary>
    public class ResourcePictureWorker : BackgroundService
    {
        /// <summary>Resources looked up per round, one after another: the other sites are not flooded.</summary>
        public const int BatchSize = 5;

        public static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(2);
        public static readonly TimeSpan RetryWait = TimeSpan.FromMinutes(5);

        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<ResourcePictureWorker> _logger;

        public ResourcePictureWorker(IServiceScopeFactory scopes, ILogger<ResourcePictureWorker> logger)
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

        /// <summary>Looks up one round of pictures and says how long to wait before the next round.</summary>
        public async Task<TimeSpan> RunRoundAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var pictures = scope.ServiceProvider.GetRequiredService<IResourcePictureService>();
                return await pictures.LookUpDueAsync(BatchSize, cancellationToken) >= BatchSize ? BusyWait : IdleWait;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Looking up the pictures of new resources failed.");
                return RetryWait;
            }
        }
    }
}
