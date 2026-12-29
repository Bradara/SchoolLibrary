using SchoolLibrary.Data.Common;
using SchoolLibrary.Services.Resources.Pictures;

namespace SchoolLibrary.Services.Resources.Videos;

/// <summary>
/// The picture of a video, for the button on the page of the resource. New videos are not queued for it: the check of
/// the videos (<see cref="IVideoCheckService"/>) brings their pictures and keeps them fresh.
/// </summary>
public class YouTubePictureSource : IResourcePictureSource
{
    private readonly YouTubeVideos _videos;

    public YouTubePictureSource(YouTubeVideos videos)
    {
        _videos = videos;
    }

    public bool Handles(string url) => _videos.IsConfigured && YouTubeVideos.ParseId(UrlNormalizer.Normalize(url)) != null;

    public async Task<FoundPicture?> FindAsync(string url, CancellationToken cancellationToken)
    {
        if (YouTubeVideos.ParseId(UrlNormalizer.Normalize(url)) is not { } id
            || !(await _videos.GetAsync(new[] { id }, cancellationToken)).TryGetValue(id, out var video))
        {
            return null;
        }

        var content = await _videos.DownloadPictureAsync(video, cancellationToken);
        return content == null ? null : new FoundPicture(content, video.Credit);
    }
}
