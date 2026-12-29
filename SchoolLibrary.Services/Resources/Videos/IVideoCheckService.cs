namespace SchoolLibrary.Services.Resources.Videos;

/// <summary>What a round of checks leaves behind.</summary>
public enum VideoCheckOutcome
{
    /// <summary>Nothing more is due now.</summary>
    Done,

    /// <summary>More videos wait.</summary>
    More,

    /// <summary>YouTube did not answer: worth trying again later.</summary>
    Outage
}

/// <summary>A resource whose video no longer works.</summary>
public record UnavailableVideo(int ResourceId, string Title, DateTime Since);

/// <summary>
/// Asks YouTube about the videos of the resources: whether they still work, their picture, title and channel.
/// </summary>
public interface IVideoCheckService
{
    /// <summary>
    /// Deletes what is kept for too long, then checks the videos that were never checked and those whose data is old.
    /// Without an API key it only deletes.
    /// </summary>
    Task<VideoCheckOutcome> CheckDueAsync(int max, CancellationToken cancellationToken = default);

    /// <summary>The resources whose video is deleted, private or not allowed on other sites, by title.</summary>
    Task<IReadOnlyList<UnavailableVideo>> GetUnavailableAsync(CancellationToken cancellationToken = default);
}
