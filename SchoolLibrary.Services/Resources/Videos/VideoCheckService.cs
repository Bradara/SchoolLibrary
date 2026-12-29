using System.Net.Http;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Services.Resources.Videos;

/// <inheritdoc />
public class VideoCheckService : IVideoCheckService
{
    /// <summary>A video is asked about again after this long. Browsers keep a picture for a week more: together under 30 days.</summary>
    public static readonly TimeSpan CheckAfter = TimeSpan.FromDays(22);

    /// <summary>A video that does not work may come back: it is asked about more often.</summary>
    public static readonly TimeSpan CheckUnavailableAfter = TimeSpan.FromDays(7);

    /// <summary>The terms of YouTube allow 30 days; data that could not be refreshed is deleted a little earlier.</summary>
    public static readonly TimeSpan KeepAtMost = TimeSpan.FromDays(29);

    private readonly ApplicationDbContext _context;
    private readonly YouTubeVideos _videos;
    private readonly ResourcePictureStore _pictures;

    public VideoCheckService(ApplicationDbContext context, IFileStorage storage, YouTubeVideos videos)
    {
        _context = context;
        _videos = videos;
        _pictures = new ResourcePictureStore(context, storage);
    }

    public async Task<VideoCheckOutcome> CheckDueAsync(int max, CancellationToken cancellationToken = default)
    {
        await DeleteOldAsync(cancellationToken);
        if (!_videos.IsConfigured)
        {
            return VideoCheckOutcome.Done;
        }

        var now = DateTime.UtcNow;
        DateTime old = now - CheckAfter, oldUnavailable = now - CheckUnavailableAfter;
        max = Math.Clamp(max, 1, YouTubeVideos.MaxIds);
        var due = await _context.Resources.Include(r => r.Video)
            .Where(r => r.NormalizedUrl != null && r.NormalizedUrl.StartsWith(ResourceVideo.AddressPrefix)
                && (r.Video == null || r.Video.Address != r.NormalizedUrl
                    || r.Video.CheckedOn <= (r.Video.UnavailableSince == null ? old : oldUnavailable)))
            .OrderBy(r => r.Video == null ? 0 : 1).ThenBy(r => r.Video!.CheckedOn).ThenBy(r => r.Id)
            .Take(max)
            .ToListAsync(cancellationToken);
        if (due.Count == 0)
        {
            return VideoCheckOutcome.Done;
        }

        IReadOnlyDictionary<string, YouTubeVideo> found;
        try
        {
            var ids = due.Select(r => YouTubeVideos.ParseId(r.NormalizedUrl)).OfType<string>().Distinct().ToList();
            found = await _videos.GetAsync(ids, cancellationToken);
        }
        catch (Exception ex) when (IsOutage(ex, cancellationToken))
        {
            return VideoCheckOutcome.Outage;
        }

        var outage = false;
        foreach (var resource in due)
        {
            var id = YouTubeVideos.ParseId(resource.NormalizedUrl);
            var video = id == null ? null : found.GetValueOrDefault(id);
            outage |= !await ApplyAsync(resource, video, cancellationToken);
        }

        return outage ? VideoCheckOutcome.Outage : due.Count == max ? VideoCheckOutcome.More : VideoCheckOutcome.Done;
    }

    public async Task<IReadOnlyList<UnavailableVideo>> GetUnavailableAsync(CancellationToken cancellationToken = default) =>
        await _context.ResourceVideos
            .Where(v => v.UnavailableSince != null && v.Address == v.Resource.NormalizedUrl)
            .OrderBy(v => v.Resource.Title).ThenBy(v => v.ResourceId)
            .Select(v => new UnavailableVideo(v.ResourceId, v.Resource.Title, v.UnavailableSince!.Value))
            .ToListAsync(cancellationToken);

    // Writes what YouTube said; false when the picture could not be taken now, so the video stays due
    private async Task<bool> ApplyAsync(Resource resource, YouTubeVideo? video, CancellationToken cancellationToken)
    {
        var address = resource.NormalizedUrl!;
        // Missing: it was never checked, has a new address, or works again. A picture that somebody took off stays off.
        var isNew = resource.Video == null || resource.Video.Address != address || resource.Video.UnavailableSince != null;
        byte[]? content = null;
        if (video != null && (resource.PictureKey == null ? isNew : resource.PictureCredit is { IsYouTube: true }))
        {
            try
            {
                content = await _videos.DownloadPictureAsync(video, cancellationToken);
            }
            catch (Exception ex) when (IsOutage(ex, cancellationToken))
            {
                return false;
            }
        }

        // The teacher may have changed or deleted the resource meanwhile: a new address waits its turn
        var entry = _context.Entry(resource);
        await entry.ReloadAsync(cancellationToken);
        if (entry.State == EntityState.Detached || resource.NormalizedUrl != address)
        {
            return true;
        }

        var row = resource.Video ??= new ResourceVideo();
        if (video != null)
        {
            // The title and the author follow YouTube while they are the ones YouTube gave; the teacher's own words stay
            if (row.Address == address && row.Title == resource.Title && video.Title.Length is > 0 and <= 100)
            {
                resource.Title = video.Title;
            }

            if (row.Address == address && row.Channel == resource.Author && video.Channel.Length <= 100)
            {
                resource.Author = video.Channel;
            }
        }

        var now = DateTime.UtcNow;
        row.UnavailableSince = video != null ? null : row.Address == address ? row.UnavailableSince ?? now : now;
        (row.Address, row.Title, row.Channel, row.CheckedOn) = (address, video?.Title, video?.Channel, now);

        // The teacher's own picture stays, also when it was chosen during the download
        var mayStore = resource.PictureKey == null || resource.PictureCredit is { IsYouTube: true };
        if (content != null && mayStore && await _pictures.StoreAsync(resource, content, video!.Credit, cancellationToken))
        {
            return true;
        }

        if (resource.PictureCredit is { IsYouTube: true })
        {
            await _pictures.ClearAsync(resource, cancellationToken);
        }
        else
        {
            await _context.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    // What could not be refreshed in time (YouTube or this site was down, the key was taken away) and what belongs to
    // an address the resource no longer has
    private async Task DeleteOldAsync(CancellationToken cancellationToken)
    {
        var oldest = DateTime.UtcNow - KeepAtMost;
        var rows = await _context.ResourceVideos.Include(v => v.Resource)
            .Where(v => v.CheckedOn < oldest || v.Resource.NormalizedUrl == null
                || !v.Resource.NormalizedUrl.StartsWith(ResourceVideo.AddressPrefix))
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            _context.ResourceVideos.Remove(row);
            if (row.Resource.PictureCredit is { IsYouTube: true })
            {
                await _pictures.ClearAsync(row.Resource, cancellationToken);
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        if (_videos.IsConfigured)
        {
            return;
        }

        // Nobody will refresh a picture whose video was never checked
        var leftovers = await _context.Resources
            .Where(r => r.Video == null && r.PictureSourceUrl != null && r.PictureSourceUrl.StartsWith(PictureCredit.YouTubeVideoPrefix))
            .ToListAsync(cancellationToken);
        foreach (var resource in leftovers)
        {
            await _pictures.ClearAsync(resource, cancellationToken);
        }
    }

    // A request that took too long ends as a canceled one
    private static bool IsOutage(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);
}
