using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Discovery;
using SchoolLibrary.Services.Resources.Pictures;

namespace SchoolLibrary.Services.Resources.Videos;

/// <summary>A video that can be watched on other sites.</summary>
/// <param name="PictureUrl">The largest picture with the shape of the video (16:9), or null.</param>
public record YouTubeVideo(string Id, string Title, string Channel, string? PictureUrl)
{
    /// <summary>YouTube asks for its name and a link to the video next to the picture.</summary>
    public PictureCredit Credit => new(Channel, PictureCredit.YouTube, null, PictureCredit.YouTubeVideoPrefix + Id);
}

/// <summary>
/// Reads videos by their id with the YouTube Data API v3 (one unit of the daily quota for up to 50 videos).
/// Without an API key nothing is asked.
/// </summary>
public partial class YouTubeVideos
{
    /// <summary>The API answers for at most this many videos at once.</summary>
    public const int MaxIds = 50;

    private const string VideosUrl = "https://www.googleapis.com/youtube/v3/videos";

    private readonly IHttpClientFactory _httpFactory;
    private readonly string? _apiKey;

    public YouTubeVideos(IHttpClientFactory httpFactory, string? apiKey)
    {
        _httpFactory = httpFactory;
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
    }

    public bool IsConfigured => _apiKey != null;

    /// <summary>The id of the video in a normalized address, or null when it is not of a video.</summary>
    public static string? ParseId(string? normalizedUrl)
    {
        if (normalizedUrl == null || !normalizedUrl.StartsWith(ResourceVideo.AddressPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var id = normalizedUrl[ResourceVideo.AddressPrefix.Length..];
        return VideoId().IsMatch(id) ? id : null;
    }

    /// <summary>The videos by id; those that are deleted, private or not allowed on other sites are missing.</summary>
    /// <exception cref="HttpRequestException">YouTube did not answer as expected (also for a wrong key or a used up quota).</exception>
    public async Task<IReadOnlyDictionary<string, YouTubeVideo>> GetAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, YouTubeVideo>(StringComparer.Ordinal);
        if (_apiKey == null || ids.Count == 0)
        {
            return result;
        }

        using var http = _httpFactory.CreateClient(YouTubeSourceProvider.HttpClientName);
        // The key goes in a header, so that it does not end up in request logs
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{VideosUrl}?part=snippet,status&maxResults={MaxIds}&id={Uri.EscapeDataString(string.Join(',', ids))}");
        request.Headers.Add("X-Goog-Api-Key", _apiKey);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        JsonDocument answer;
        try
        {
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            answer = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new HttpRequestException("YouTube did not answer with JSON.", ex);
        }

        using (answer)
        {
            // Without a list the answer says nothing about the videos: they must not be taken for deleted
            if (answer.RootElement.ValueKind != JsonValueKind.Object
                || !answer.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                throw new HttpRequestException("The answer of YouTube has no list of videos.");
            }

            foreach (var item in items.EnumerateArray())
            {
                if (Read(item) is { } video)
                {
                    result[video.Id] = video;
                }
            }
        }

        return result;
    }

    /// <summary>The bytes of the picture as YouTube gives them; null when there is none.</summary>
    /// <exception cref="HttpRequestException">The picture could not be taken now.</exception>
    public async Task<byte[]?> DownloadPictureAsync(YouTubeVideo video, CancellationToken cancellationToken)
    {
        if (video.PictureUrl == null)
        {
            return null;
        }

        using var http = _httpFactory.CreateClient(ResourcePictureSources.HttpClientName);
        return await ResourcePictureSources.DownloadAsync(http, video.PictureUrl, cancellationToken);
    }

    private static YouTubeVideo? Read(JsonElement item)
    {
        if (Text(item, "id") is not { } id || !VideoId().IsMatch(id)
            || !item.TryGetProperty("status", out var status) || !item.TryGetProperty("snippet", out var snippet)
            // An unlisted video still plays for those who have the link
            || Text(status, "privacyStatus") is not ("public" or "unlisted")
            || !status.TryGetProperty("embeddable", out var embeddable) || embeddable.ValueKind != JsonValueKind.True)
        {
            return null;
        }

        var channel = DiscoveryText.Clean(Text(snippet, "channelTitle"), ResourceVideo.TextMaxLength - 1);
        return new YouTubeVideo(id,
            DiscoveryText.Clean(Text(snippet, "title"), ResourceVideo.TextMaxLength - 1),
            channel.Length > 0 ? channel : PictureCredit.YouTube,
            PictureOf(snippet));
    }

    // The other sizes are 4:3, with black bars above and below, and the picture may not be cropped
    private static string? PictureOf(JsonElement snippet)
    {
        if (!snippet.TryGetProperty("thumbnails", out var pictures) || pictures.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var size in new[] { "maxres", "medium" })
        {
            if (pictures.TryGetProperty(size, out var picture) && Text(picture, "url") is { } url
                && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                && uri.Host.EndsWith(".ytimg.com", StringComparison.Ordinal))
            {
                return url;
            }
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    [GeneratedRegex(@"^[A-Za-z0-9_-]{11}\z")]
    private static partial Regex VideoId();
}
