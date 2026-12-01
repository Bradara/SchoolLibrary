using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.BackgroundJobs
{
    /// <summary>
    /// Hands in exam attempts whose time ran out while the page was closed, with the answers saved as a draft.
    /// The page submits by itself when its clock reaches zero; this only catches the ones that never came back.
    /// </summary>
    public class ExpiredExamsWorker : BackgroundService
    {
        /// <summary>Attempts handed in per round.</summary>
        public const int BatchSize = 20;

        public static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan RetryWait = TimeSpan.FromSeconds(120);

        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<ExpiredExamsWorker> _logger;
        private readonly TimeProvider _time;

        public ExpiredExamsWorker(IServiceScopeFactory scopes, ILogger<ExpiredExamsWorker> logger, TimeProvider? time = null)
        {
            _scopes = scopes;
            _logger = logger;
            _time = time ?? TimeProvider.System;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(await RunRoundAsync(), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        /// <summary>Hands in one round of expired attempts and says how long to wait before the next round.</summary>
        public async Task<TimeSpan> RunRoundAsync()
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var quizzes = scope.ServiceProvider.GetRequiredService<IQuizService>();
                var submitted = await quizzes.SubmitExpiredAsync(_time.GetUtcNow().UtcDateTime, BatchSize);
                if (submitted > 0)
                {
                    _logger.LogInformation("Submitted {Count} exam attempt(s) whose time ran out.", submitted);
                }

                // A full round may have left more: go on at once
                return submitted >= BatchSize ? TimeSpan.Zero : IdleWait;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Submitting the expired exam attempts failed.");
                return RetryWait;
            }
        }
    }
}
