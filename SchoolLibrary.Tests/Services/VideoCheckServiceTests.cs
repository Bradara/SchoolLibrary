using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Resources.Pictures;
using SchoolLibrary.Services.Resources.Videos;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Tests.Services;

/// <summary>The checks of the videos on YouTube, with fake answers of the API.</summary>
public class VideoCheckServiceTests
{
    private const string A = "videoAAAA01", B = "videoBBBB02";
    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 1 };
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1 };

    private sealed class FakeYouTube : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<string, object> Videos { get; } = new();
        public List<HttpRequestMessage> Asked { get; } = new();
        public List<string> Pictures { get; } = new();
        public string? Answer { get; set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode PictureStatus { get; set; } = HttpStatusCode.OK;
        public Func<Task>? OnPicture { get; set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Host.EndsWith("ytimg.com"))
            {
                Pictures.Add(request.RequestUri.AbsoluteUri);
                if (OnPicture != null)
                {
                    await OnPicture();
                }

                return new HttpResponseMessage(PictureStatus) { Content = new ByteArrayContent(Jpeg) };
            }

            Asked.Add(request);
            var ids = Uri.UnescapeDataString(request.RequestUri.Query).Split("&id=")[1].Split(',');
            var body = Answer ?? JsonSerializer.Serialize(new { items = ids.Where(Videos.ContainsKey).Select(id => Videos[id]) });
            return new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly FakeYouTube _youTube = new();

    private VideoCheckService Service(string? key = "test-key") => new(_context, _storage, new YouTubeVideos(_youTube, key));

    private void Video(string id, string title = "Дроби", string channel = "Канал", string privacy = "public", bool embeddable = true,
        string? size = "maxres", string host = "i.ytimg.com") =>
        _youTube.Videos[id] = new
        {
            id,
            snippet = new
            {
                title,
                channelTitle = channel,
                thumbnails = new Dictionary<string, object>
                {
                    ["high"] = new { url = $"https://{host}/vi/{id}/hqdefault.jpg" },
                    [size ?? "standard"] = new { url = $"https://{host}/vi/{id}/{size}.jpg" }
                }
            },
            status = new { privacyStatus = privacy, embeddable }
        };

    private Resource Add(string id = A, string title = "Мой урок", string author = "Автор", string? url = null)
    {
        url ??= "https://youtu.be/" + id;
        var resource = new Resource { Title = title, Author = author, Url = url, NormalizedUrl = UrlNormalizer.Normalize(url) };
        _context.Resources.Add(resource);
        _context.SaveChanges();
        return resource;
    }

    private async Task AgeAsync(Resource resource, int days)
    {
        resource.Video!.CheckedOn = DateTime.UtcNow.AddDays(-days);
        await _context.SaveChangesAsync();
    }

    [Fact]
    public async Task ANewVideo_GetsItsPicture_WithTheChannelAndYouTube()
    {
        Video(A);
        var resource = Add();
        var other = Add(url: "https://example.com/watch?v=" + A);

        Assert.Equal(VideoCheckOutcome.Done, await Service().CheckDueAsync(25));

        Assert.Equal(Jpeg, _storage.Files[resource.PictureKey!]);
        Assert.Equal(new PictureCredit("Канал", "YouTube", null, "https://www.youtube.com/watch?v=" + A), resource.PictureCredit);
        Assert.True(resource.PictureCredit!.IsYouTube);
        Assert.Equal(("Дроби", "Канал", null), (resource.Video!.Title, resource.Video.Channel, resource.Video.UnavailableSince));
        Assert.Equal(("Мой урок", "Автор"), (resource.Title, resource.Author));
        Assert.Null(other.Video);
        // The largest 16:9 one, and the key is not in the address
        Assert.Equal($"https://i.ytimg.com/vi/{A}/maxres.jpg", Assert.Single(_youTube.Pictures));
        var request = Assert.Single(_youTube.Asked);
        Assert.DoesNotContain("test-key", request.RequestUri!.AbsoluteUri);
        Assert.Equal("test-key", Assert.Single(request.Headers.GetValues("X-Goog-Api-Key")));

        await Service().CheckDueAsync(25);
        Assert.Single(_youTube.Asked);
    }

    [Theory]
    [InlineData("medium", "i.ytimg.com", true)]
    [InlineData(null, "i.ytimg.com", false)] // only with black bars
    [InlineData("maxres", "ytimg.com.evil.example", false)]
    [InlineData("maxres", "127.0.0.1", false)]
    public async Task ThePicture_IsOnlyA16To9One_FromYouTube(string? size, string host, bool taken)
    {
        Video(A, size: size, host: host);
        var resource = Add();

        await Service().CheckDueAsync(25);

        Assert.Equal(taken, resource.PictureKey != null);
        Assert.Equal(taken ? 1 : 0, _youTube.Pictures.Count);
        Assert.Null(resource.Video!.UnavailableSince);
    }

    [Fact]
    public async Task SeveralVideos_AreAskedAboutAtOnce_UpToTheLimit()
    {
        Video(A);
        Video(B);
        Add();
        Add();
        Add(B);

        Assert.Equal(VideoCheckOutcome.More, await Service().CheckDueAsync(2));
        Assert.Contains("&id=" + A, _youTube.Asked.Single().RequestUri!.Query);
        Assert.DoesNotContain("%2C", _youTube.Asked.Single().RequestUri!.Query);
        Assert.Equal(VideoCheckOutcome.Done, await Service().CheckDueAsync(2));
        Assert.Equal(3, _storage.Files.Count);
    }

    [Theory]
    [InlineData("private", true, false)]
    [InlineData("public", false, false)]
    [InlineData("unlisted", true, true)]
    [InlineData(null, true, false)] // deleted
    public async Task AVideoThatDoesNotWork_IsListed(string? privacy, bool embeddable, bool works)
    {
        if (privacy != null)
        {
            Video(A, privacy: privacy, embeddable: embeddable);
        }

        var resource = Add();

        await Service().CheckDueAsync(25);

        Assert.Equal(works, resource.PictureKey != null);
        Assert.Equal(works, resource.Video!.Title != null);
        Assert.Equal(works ? Array.Empty<int>() : new[] { resource.Id }, (await Service().GetUnavailableAsync()).Select(v => v.ResourceId));
    }

    [Fact]
    public async Task AnAddressThatIsNotOfAVideo_IsListed_WithoutAskingYouTube()
    {
        Add(url: "https://youtu.be/x");

        await Service().CheckDueAsync(25);

        Assert.Empty(_youTube.Asked);
        Assert.Single(await Service().GetUnavailableAsync());
    }

    [Fact]
    public async Task ADeletedVideo_LosesItsPicture_AndGetsItBackWhenItWorksAgain()
    {
        Video(A);
        var resource = Add();
        await Service().CheckDueAsync(25);
        await AgeAsync(resource, 23);
        _youTube.Videos.Clear();

        await Service().CheckDueAsync(25);

        Assert.Equal((null, null), (resource.PictureKey, resource.PictureCredit));
        Assert.Equal((null, null), (resource.Video!.Title, resource.Video.Channel));
        Assert.Empty(_storage.Files);
        var since = resource.Video.UnavailableSince;
        Assert.NotNull(since);

        await AgeAsync(resource, 8);
        await Service().CheckDueAsync(25);
        Assert.Equal(since, resource.Video.UnavailableSince);

        Video(A);
        await AgeAsync(resource, 8);
        await Service().CheckDueAsync(25);
        Assert.NotNull(resource.PictureKey);
        Assert.Empty(await Service().GetUnavailableAsync());
    }

    [Theory]
    [InlineData(21, 1)]
    [InlineData(23, 2)]
    public async Task APicture_IsTakenAgain_BeforeItGetsTooOld(int days, int pictures)
    {
        Video(A);
        var resource = Add();
        await Service().CheckDueAsync(25);
        var key = resource.PictureKey;
        await AgeAsync(resource, days);

        await Service().CheckDueAsync(25);

        Assert.Equal(pictures, _youTube.Pictures.Count);
        Assert.Equal(pictures == 1, key == resource.PictureKey);
        Assert.Equal(resource.PictureKey, Assert.Single(_storage.Files).Key);
    }

    [Fact]
    public async Task TheTeachersPicture_AndATakenOffOne_StayAsTheyAre()
    {
        Video(A);
        Video(B);
        var own = Add();
        (own.PictureKey, own.PictureContentType) = ("pictures/own.png", "image/png");
        _storage.Files["pictures/own.png"] = Png;
        var removed = Add(B);
        await Service().CheckDueAsync(25);
        removed.OwnerId = "teacher";
        var taken = await new ResourcePictureService(_context, _storage, Array.Empty<IResourcePictureSource>())
            .RemoveAsync(removed.Id, "teacher", false);
        Assert.True(taken.Succeeded && removed.PictureKey == null);
        await AgeAsync(own, 23);
        await AgeAsync(removed, 23);

        await Service().CheckDueAsync(25);

        Assert.Equal(("pictures/own.png", null), (own.PictureKey, own.PictureCredit));
        Assert.Null(removed.PictureKey);
        Assert.True(own.Video!.CheckedOn > DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public async Task TheTitleAndTheAuthor_FollowYouTube_OnlyWhileTheyAreItsOwn()
    {
        Video(A, "Дроби", "Канал");
        Video(B, "Дроби", "Канал");
        var same = Add(title: "Дроби", author: "Канал");
        var own = Add(B);
        await Service().CheckDueAsync(25);
        await AgeAsync(same, 23);
        await AgeAsync(own, 23);
        Video(A, "Обикновени дроби", "Нов канал");
        Video(B, "Обикновени дроби", "Нов канал");

        await Service().CheckDueAsync(25);

        Assert.Equal(("Обикновени дроби", "Нов канал"), (same.Title, same.Author));
        Assert.Equal(("Мой урок", "Автор"), (own.Title, own.Author));
        Assert.Equal("Нов канал", own.PictureCredit!.Author);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, null)] // a wrong key or no quota left
    [InlineData(HttpStatusCode.OK, "<html>")]
    [InlineData(HttpStatusCode.OK, "{}")]
    public async Task WithoutAnAnswer_NothingChanges_UntilTheDataIsTooOld(HttpStatusCode status, string? answer)
    {
        Video(A);
        var resource = Add();
        await Service().CheckDueAsync(25);
        await AgeAsync(resource, 28);
        (_youTube.Status, _youTube.Answer) = (status, answer);

        Assert.Equal(VideoCheckOutcome.Outage, await Service().CheckDueAsync(25));
        Assert.NotNull(resource.PictureKey);
        Assert.Empty(await Service().GetUnavailableAsync());

        await AgeAsync(resource, 30);
        Assert.Equal(VideoCheckOutcome.Outage, await Service().CheckDueAsync(25));
        Assert.Null(resource.PictureKey);
        Assert.Empty(_context.ResourceVideos);
        Assert.Empty(_storage.Files);

        // It comes back by itself
        (_youTube.Status, _youTube.Answer) = (HttpStatusCode.OK, null);
        await Service().CheckDueAsync(25);
        Assert.NotNull(resource.PictureKey);
    }

    [Fact]
    public async Task WhenThePictureCannotBeTaken_TheVideoStaysDue()
    {
        Video(A);
        var resource = Add();
        _youTube.PictureStatus = HttpStatusCode.ServiceUnavailable;
        Assert.Equal(VideoCheckOutcome.Outage, await Service().CheckDueAsync(25));
        Assert.Null(resource.Video);

        _youTube.PictureStatus = HttpStatusCode.OK;
        await Service().CheckDueAsync(25);
        Assert.NotNull(resource.PictureKey);
    }

    [Fact]
    public async Task WithoutAKey_NothingIsAsked_AndOldDataIsDeleted()
    {
        Video(A);
        var fresh = Add();
        var old = Add();
        await Service().CheckDueAsync(25);
        await AgeAsync(old, 30);
        var neverChecked = Add(B);
        neverChecked.PictureCredit = fresh.PictureCredit;
        (neverChecked.PictureKey, neverChecked.PictureContentType) = ("pictures/x.jpg", "image/jpeg");
        await _context.SaveChangesAsync();
        _youTube.Asked.Clear();

        Assert.Equal(VideoCheckOutcome.Done, await Service(key: " ").CheckDueAsync(25));

        Assert.Empty(_youTube.Asked);
        Assert.NotNull(fresh.PictureKey);
        Assert.Null(old.PictureKey);
        Assert.Null(neverChecked.PictureKey);
    }

    [Fact]
    public async Task ANewAddress_IsCheckedAnew_AndAnotherSiteEndsTheChecks()
    {
        Video(A);
        Video(B, channel: "Друг канал");
        var resource = Add();
        await Service().CheckDueAsync(25);
        resource.NormalizedUrl = UrlNormalizer.Normalize("https://youtu.be/" + B);
        await _context.SaveChangesAsync();

        await Service().CheckDueAsync(25);
        Assert.Equal("Друг канал", resource.PictureCredit!.Author);
        Assert.Single(_storage.Files);

        resource.NormalizedUrl = "https://example.com";
        await _context.SaveChangesAsync();
        await Service().CheckDueAsync(25);
        Assert.Null(resource.PictureKey);
        Assert.Empty(_context.ResourceVideos);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatTheTeacherDidMeanwhile_Wins(bool ownPicture)
    {
        Video(A);
        var resource = Add();
        _youTube.OnPicture = async () =>
        {
            if (ownPicture)
            {
                (resource.PictureKey, resource.PictureContentType) = ("pictures/own.png", "image/png");
            }
            else
            {
                resource.NormalizedUrl = "https://example.com";
            }

            await _context.SaveChangesAsync();
        };

        await Service().CheckDueAsync(25);

        Assert.Equal(ownPicture ? "pictures/own.png" : null, resource.PictureKey);
        Assert.Null(resource.PictureCredit);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task TheButton_TakesThePictureOfTheVideo_OnlyWithAKey()
    {
        Video(A);
        var resource = Add();
        resource.OwnerId = "teacher";
        ResourcePictureService Pictures(string? key) =>
            new(_context, _storage, new[] { new YouTubePictureSource(new YouTubeVideos(_youTube, key)) });

        Assert.False(Pictures(null).CanLookUp(resource));
        Assert.True(Pictures("k").CanLookUp(resource));
        Assert.True((await Pictures("k").LookUpAsync(resource.Id, "teacher", false)).Succeeded);
        Assert.True(resource.PictureCredit!.IsYouTube);
        Assert.Null(await new YouTubePictureSource(new YouTubeVideos(_youTube, "k")).FindAsync("https://youtu.be/" + B, default));
        var found = await new YouTubePictureSource(new YouTubeVideos(_youTube, "k")).FindAsync(resource.Url, default);
        Assert.Equal(Jpeg, found!.Content);
        // The background job for the other sites leaves the videos alone
        Assert.False(ResourcePictureSources.Handles(resource.Url));
    }
}
