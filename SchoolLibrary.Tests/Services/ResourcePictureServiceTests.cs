using System.Net.Http;
using Moq;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Resources.Pictures;

namespace SchoolLibrary.Tests.Services;

public class ResourcePictureServiceTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2 };
    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 3, 4 };

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly Mock<IResourcePictureSource> _source = new();
    private readonly ResourcePictureService _service;

    public ResourcePictureServiceTests()
    {
        _service = new ResourcePictureService(_context, _storage, new[] { _source.Object });
    }

    private Resource Add(string? owner = "teacher", ResourceAudience audience = ResourceAudience.Everyone, string? coverKey = null)
    {
        var resource = new Resource
        {
            Title = "Видео", Author = "Автор", Url = "https://youtu.be/x", OwnerId = owner, Audience = audience,
            File = coverKey == null ? null : new ResourceFile { StorageKey = "resources/a.pdf", CoverKey = coverKey, CoverContentType = "image/webp" }
        };
        _context.Resources.Add(resource);
        _context.SaveChanges();
        return resource;
    }

    private static UploadedFile File(byte[] bytes, long? length = null) =>
        new("снимка.png", "text/html", length ?? bytes.Length, new MemoryStream(bytes));

    [Fact]
    public async Task Set_StoresThePicture_WithTheTypeFromItsBytes()
    {
        var resource = Add();

        var result = await _service.SetAsync(resource.Id, File(Jpeg), "teacher", false);

        Assert.True(result.Succeeded);
        Assert.Matches("^pictures/[0-9a-f]{32}\\.jpg$", resource.PictureKey);
        Assert.Equal("image/jpeg", resource.PictureContentType);
        Assert.Equal(Jpeg, _storage.Files[resource.PictureKey!]);
        Assert.Equal(Path.GetFileNameWithoutExtension(resource.PictureKey), ResourceCovers.VersionOf(resource));
    }

    [Fact]
    public async Task Set_AgainReplacesThePicture_AndDeletesTheOldFile()
    {
        var resource = Add();
        await _service.SetAsync(resource.Id, File(Jpeg), "teacher", false);

        await _service.SetAsync(resource.Id, File(Png), "teacher", false);

        Assert.Equal(new[] { resource.PictureKey! }, _storage.Files.Keys);
        Assert.Equal("image/png", resource.PictureContentType);
    }

    [Theory]
    [InlineData("other", false, ServiceError.Forbidden)]
    // As with every edit: an administrator does not change the material of a teacher
    [InlineData("admin", true, ServiceError.Forbidden)]
    public async Task OnlyWhoMayEdit_ChangesThePicture(string user, bool administrator, ServiceError expected)
    {
        var resource = Add();
        await _service.SetAsync(resource.Id, File(Jpeg), "teacher", false);
        var key = resource.PictureKey;

        Assert.Equal(expected, (await _service.SetAsync(resource.Id, File(Png), user, administrator)).Error);
        Assert.Equal(expected, (await _service.RemoveAsync(resource.Id, user, administrator)).Error);

        Assert.Equal(key, resource.PictureKey);
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task AResourceWithoutAnOwner_GetsItsPictureFromAnAdministrator() =>
        Assert.True((await _service.SetAsync(Add(owner: null).Id, File(Png), "admin", true)).Succeeded);

    [Fact]
    public async Task AMissingResource_IsNotFound()
    {
        Assert.Equal(ServiceError.NotFound, (await _service.SetAsync(99, File(Png), "teacher", false)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.RemoveAsync(99, "teacher", false)).Error);
    }

    public static TheoryData<byte[], string> Refused => new()
    {
        { "<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(), "PNG, JPEG и WebP" },
        { "<html><script>1</script>"u8.ToArray(), "PNG, JPEG и WebP" },
        { "GIF89a........"u8.ToArray(), "PNG, JPEG и WebP" },
        { Array.Empty<byte>(), "Изберете картинка" },
        { Png.Concat(new byte[Resource.MaxPictureBytes]).ToArray(), "2 МБ" }
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task Set_RefusesOtherFiles_AlsoWhenTheirLengthIsNotTrue(byte[] bytes, string message)
    {
        var resource = Add();

        foreach (var file in new[] { File(bytes), File(bytes, length: 10) })
        {
            var result = await _service.SetAsync(resource.Id, file, "teacher", false);

            Assert.Equal(ServiceError.Invalid, result.Error);
            Assert.Contains(message, result.Message);
        }

        Assert.Null(resource.PictureKey);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task Set_WithoutAFile_AsksForOne() =>
        Assert.Equal(ServiceError.Invalid, (await _service.SetAsync(Add().Id, null, "teacher", false)).Error);

    [Fact]
    public async Task Remove_DeletesThePicture_AndTheCoverShowsAgain()
    {
        var resource = Add(coverKey: "covers/abc.webp");
        _storage.Files["covers/abc.webp"] = new byte[] { 7 };
        await _service.SetAsync(resource.Id, File(Png), "teacher", false);
        Assert.Equal("image/png", (await _service.OpenAsync(resource.Id, ResourceViewer.Anonymous))!.ContentType);

        Assert.True((await _service.RemoveAsync(resource.Id, "teacher", false)).Succeeded);

        Assert.Equal((null, null, "abc"), (resource.PictureKey, resource.PictureContentType, ResourceCovers.VersionOf(resource)));
        Assert.Equal(new[] { "covers/abc.webp" }, _storage.Files.Keys);
        Assert.Equal("image/webp", (await _service.OpenAsync(resource.Id, ResourceViewer.Anonymous))!.ContentType);
        // Nothing to remove the second time: not an error
        Assert.True((await _service.RemoveAsync(resource.Id, "teacher", false)).Succeeded);
    }

    // ---------- Pictures from another site ----------

    private static readonly PictureCredit Credit = new("Ана", "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0", "https://commons.wikimedia.org/wiki/File:A.jpg");

    private Resource AddDue(int hoursOld = 0)
    {
        var resource = Add();
        (resource.Url, resource.CreatedOn, resource.PictureLookupOn) = ("https://wiki/x", DateTime.UtcNow.AddHours(-hoursOld), DateTime.UtcNow.AddMinutes(-1));
        _context.SaveChanges();
        _source.Setup(s => s.Handles("https://wiki/x")).Returns(true);
        return resource;
    }

    private Moq.Language.Flow.ISetup<IResourcePictureSource, Task<FoundPicture?>> Finding() =>
        _source.Setup(s => s.FindAsync("https://wiki/x", It.IsAny<CancellationToken>()));

    [Fact]
    public async Task LookUpDue_KeepsThePictureWithItsCredit_Once()
    {
        var resource = AddDue();
        Finding().ReturnsAsync(new FoundPicture(Jpeg, Credit));

        Assert.Equal(1, await _service.LookUpDueAsync(5));
        Assert.Equal(0, await _service.LookUpDueAsync(5));

        Assert.Equal(Credit, resource.PictureCredit);
        Assert.Equal(("image/jpeg", null), (resource.PictureContentType, resource.PictureLookupOn));
        Assert.Equal(Jpeg, _storage.Files[resource.PictureKey!]);
    }

    [Fact]
    public async Task LookUpDue_LeavesOldResourcesAndLaterOnes_AndKeepsToTheLimit()
    {
        Add();
        var later = AddDue();
        later.PictureLookupOn = DateTime.UtcNow.AddHours(1);
        AddDue();
        AddDue();
        await _context.SaveChangesAsync();

        Assert.Equal(1, await _service.LookUpDueAsync(1));
        Assert.Equal(1, await _service.LookUpDueAsync(5));
        Assert.NotNull(later.PictureLookupOn);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // something that is not a picture
    public async Task LookUpDue_WithoutAPicture_TakesThatOfTheOldAddressAway(bool nothing)
    {
        var resource = AddDue();
        (resource.PictureKey, resource.PictureContentType, resource.PictureCredit) = ("pictures/old.png", "image/png", Credit);
        await _context.SaveChangesAsync();
        _storage.Files["pictures/old.png"] = Png;
        Finding().ReturnsAsync(nothing ? null : new FoundPicture("GIF89a...."u8.ToArray(), Credit));

        await _service.LookUpDueAsync(5);

        Assert.Equal((null, null, null, null), (resource.PictureKey, resource.PictureContentType, resource.PictureCredit, resource.PictureLookupOn));
        Assert.Empty(_storage.Files);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(72, false)]
    public async Task LookUpDue_WhenTheSiteDoesNotAnswer_TriesANewResourceAgainLater(int hoursOld, bool again)
    {
        var resource = AddDue(hoursOld);
        var second = AddDue(hoursOld);
        Finding().ThrowsAsync(hoursOld == 1 ? new HttpRequestException() : new TaskCanceledException());

        Assert.Equal(2, await _service.LookUpDueAsync(5));

        Assert.Equal(again, resource.PictureLookupOn > DateTime.UtcNow.AddMinutes(50));
        Assert.Equal(again, second.PictureLookupOn != null);
        Assert.Null(resource.PictureKey);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LookUpDue_WhatTheTeacherDidMeanwhile_Wins(bool ownPicture)
    {
        var resource = AddDue();
        Finding().Returns(async () =>
        {
            if (ownPicture)
            {
                await _service.SetAsync(resource.Id, File(Png), "teacher", false);
            }
            else
            {
                resource.Url = "https://wiki/other";
                await _context.SaveChangesAsync();
            }

            return new FoundPicture(Jpeg, Credit);
        });

        await _service.LookUpDueAsync(5);

        Assert.Null(resource.PictureCredit);
        Assert.Equal(ownPicture ? "image/png" : null, resource.PictureContentType);
        Assert.Equal(ownPicture, resource.PictureLookupOn == null);
        Assert.Equal(ownPicture ? 1 : 0, _storage.Files.Count);
    }

    private Resource AddLink(string url, string? pictureKey = null, DateTime? lookupOn = null)
    {
        var resource = Add(owner: null);
        (resource.Url, resource.PictureKey, resource.PictureLookupOn) = (url, pictureKey, lookupOn);
        _context.SaveChanges();
        return resource;
    }

    [Fact]
    public async Task QueueMissing_TakesOnlyTheLinksWithoutAPicture_WhoseSiteMayGiveOne()
    {
        var wikipedia = AddLink("https://bg.wikipedia.org/wiki/Рим");
        var capitals = AddLink("https://EN.Wikipedia.org/wiki/Rome");
        var phet = AddLink("https://phet.colorado.edu/sims/html/density/latest/density_all.html");
        var later = DateTime.UtcNow.AddHours(1);
        var waiting = AddLink("https://bg.wikipedia.org/wiki/Спарта", lookupOn: later);
        var others = new[]
        {
            AddLink("https://bg.wikipedia.org/wiki/Атина", pictureKey: "pictures/own.png"),
            AddLink("https://www.youtube.com/watch?v=x"),
            AddLink("https://example.com/?from=bg.wikipedia.org/wiki/Рим"),
            AddLink("https://bg.wikipedia.org/w/index.php?title=Рим")
        };
        Assert.Equal(new MissingPictures(3, 1), await _service.CountMissingAsync());

        Assert.Equal(3, await _service.QueueMissingAsync());

        Assert.All(new[] { wikipedia, capitals, phet }, r => Assert.True(r.PictureLookupOn <= DateTime.UtcNow));
        Assert.All(others, r => Assert.Null(r.PictureLookupOn));
        Assert.Equal(later, waiting.PictureLookupOn);
        Assert.Equal(new MissingPictures(0, 4), await _service.CountMissingAsync());
        Assert.Equal(0, await _service.QueueMissingAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QueueMissing_AnOldLinkWithoutAResult_CanBeQueuedAgain(bool outage)
    {
        const string url = "https://bg.wikipedia.org/wiki/Дроб";
        var resource = AddLink(url);
        resource.CreatedOn = DateTime.UtcNow.AddDays(-30);
        await _service.QueueMissingAsync();
        _source.Setup(s => s.Handles(url)).Returns(true);
        var finding = _source.Setup(s => s.FindAsync(url, It.IsAny<CancellationToken>()));
        if (outage)
        {
            finding.ThrowsAsync(new HttpRequestException());
        }
        else
        {
            finding.ReturnsAsync((FoundPicture?)null);
        }

        Assert.Equal(1, await _service.LookUpDueAsync(5));

        Assert.Equal(new MissingPictures(1, 0), await _service.CountMissingAsync());
        Assert.Equal(1, await _service.QueueMissingAsync());
    }

    [Fact]
    public async Task OwnPicture_AndRemoving_EndTheCreditAndTheWait()
    {
        var resource = AddDue();
        Finding().ReturnsAsync(new FoundPicture(Jpeg, Credit));
        Assert.True((await _service.LookUpAsync(resource.Id, "teacher", false)).Succeeded);
        Assert.Equal((Credit, null), (resource.PictureCredit, resource.PictureLookupOn));

        await _service.SetAsync(resource.Id, File(Png), "teacher", false);
        Assert.Null(resource.PictureCredit);

        await _service.LookUpAsync(resource.Id, "teacher", false);
        await _service.RemoveAsync(resource.Id, "teacher", false);
        Assert.Equal((null, null), (resource.PictureCredit, resource.PictureKey));
        Assert.Empty(_storage.Files);

        // Removed before the background job came to it: it is not looked up any more
        var waiting = AddDue();
        await _service.RemoveAsync(waiting.Id, "teacher", false);
        Assert.Null(waiting.PictureLookupOn);
    }

    [Fact]
    public async Task LookUp_Refused_SaysWhy_AndKeepsThePresentPicture()
    {
        var resource = AddDue();
        await _service.SetAsync(resource.Id, File(Png), "teacher", false);
        var key = resource.PictureKey;

        Finding().ReturnsAsync((FoundPicture?)null);
        Assert.Contains("няма картинка", (await _service.LookUpAsync(resource.Id, "teacher", false)).Message);
        Finding().ThrowsAsync(new HttpRequestException());
        Assert.Contains("не отговори", (await _service.LookUpAsync(resource.Id, "teacher", false)).Message);
        Assert.Equal(ServiceError.Forbidden, (await _service.LookUpAsync(resource.Id, "other", false)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.LookUpAsync(99, "teacher", false)).Error);

        Assert.Equal(key, resource.PictureKey);
    }

    [Fact]
    public async Task Open_FollowsTheVisibilityOfTheResource()
    {
        var resource = Add(audience: ResourceAudience.Teachers);
        await _service.SetAsync(resource.Id, File(Png), "teacher", false);

        Assert.Null(await _service.OpenAsync(resource.Id, ResourceViewer.Anonymous));
        Assert.NotNull(await _service.OpenAsync(resource.Id, TestViewers.Teacher("teacher")));
    }

    [Fact]
    public async Task Open_WithoutAPictureOrItsFile_IsNull()
    {
        var plain = Add();
        var lost = Add();
        await _service.SetAsync(lost.Id, File(Png), "teacher", false);
        _storage.Files.Clear();

        Assert.Null(await _service.OpenAsync(plain.Id, ResourceViewer.Anonymous));
        Assert.Null(await _service.OpenAsync(lost.Id, ResourceViewer.Anonymous));
        Assert.Null(await _service.OpenAsync(99, ResourceViewer.Anonymous));
    }

    // ---------- Pictures of the page of the resource ----------

    private Resource AddPage(string url, ResourceKind kind = ResourceKind.External, License? license = null, string? owner = "teacher")
    {
        var resource = new Resource { Title = "Връзка", Author = "Автор", Url = url, Kind = kind, License = license, OwnerId = owner };
        _context.Resources.Add(resource);
        _context.SaveChanges();
        return resource;
    }

    [Theory]
    [InlineData("https://ivan.github.io/lesson/", "https://ivan.github.io/lesson/")]
    [InlineData("http://bg.wikisource.org/wiki/A", "https://bg.wikisource.org/wiki/A")]
    [InlineData("https://scratch.mit.edu/projects/12/", "https://scratch.mit.edu/projects/12/embed")]
    // Kept out by the terms of the sites
    [InlineData("https://www.youtube.com/watch?v=x", null)]
    [InlineData("https://youtu.be/x", null)]
    [InlineData("https://www.gutenberg.org/cache/epub/11/pg11-images.html", null)]
    [InlineData("https://phet.colorado.edu/sims/html/a/latest/a_bg.html", null)]
    // Not in a frame, or empty in one
    [InlineData("https://sourceforge.net/projects/a/", null)]
    [InlineData("http://example.com/a.html", null)]
    [InlineData("javascript:alert(1)//a.pdf", null)]
    [InlineData("", null)]
    public void PageOf_GivesOnlyPagesThatMayBePhotographed(string url, string? expected) =>
        Assert.Equal(expected, ResourcePageShots.PageOf(new Resource { Url = url, Kind = ResourceKind.External }));

    [Fact]
    public void PageOf_AnUploadedFile_IsNull() =>
        Assert.Null(ResourcePageShots.PageOf(new Resource { Url = "https://a.github.io/", Kind = ResourceKind.Upload }));

    [Fact]
    public async Task SetPageShot_OfSomeoneElsesPage_IsKeptWithItsAuthorAndLicense()
    {
        var resource = AddPage("https://www.geogebra.org/m/abc",
            license: new License { Name = new string('л', 80), Url = "https://www.geogebra.org/license" });

        Assert.True((await _service.SetPageShotAsync(resource.Id, File(Jpeg), "teacher", false)).Succeeded);

        var credit = resource.PictureCredit!;
        Assert.Equal(("Автор", "https://www.geogebra.org/license", "https://www.geogebra.org/m/abc"),
            (credit.Author, credit.LicenseUrl, credit.SourceUrl));
        Assert.Equal(new string('л', 59) + "…", credit.License);
    }

    [Fact]
    public async Task SetPageShot_OfALesson_NeedsNoCredit()
    {
        var resource = AddPage("https://ivan.github.io/lesson/", ResourceKind.Lesson, new License { Name = "Собствен материал" });

        Assert.True((await _service.SetPageShotAsync(resource.Id, File(Jpeg), "teacher", false)).Succeeded);

        Assert.NotNull(resource.PictureKey);
        Assert.Null(resource.PictureCredit);
    }

    [Fact]
    public async Task SetPageShot_IsRefused_ForOthersAndForPagesThatMayNotBePhotographed()
    {
        var page = AddPage("https://ivan.github.io/lesson/");
        var video = AddPage("https://www.youtube.com/watch?v=x");

        Assert.Equal(ServiceError.Forbidden, (await _service.SetPageShotAsync(page.Id, File(Jpeg), "other", false)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.SetPageShotAsync(video.Id, File(Jpeg), "teacher", false)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.SetPageShotAsync(page.Id, File("<svg/>"u8.ToArray()), "teacher", false)).Error);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task GetPagesWithoutPicture_ListsTheLessonsFirst_WithoutThoseThatHaveOrAwaitAPicture()
    {
        var link = AddPage("https://bg.wikisource.org/wiki/A");
        var lesson = AddPage("https://ivan.github.io/lesson/", ResourceKind.Lesson);
        AddPage("https://www.youtube.com/watch?v=x");
        AddPage("https://bg.wikipedia.org/wiki/A").PictureLookupOn = DateTime.UtcNow;
        var ready = AddPage("https://ivan.github.io/other/");
        (ready.PictureKey, ready.PictureContentType) = ("pictures/a.jpg", "image/jpeg");
        _context.SaveChanges();

        Assert.Equal(
            new[]
            {
                new PageWithoutPicture(lesson.Id, "Връзка", "https://ivan.github.io/lesson/"),
                new PageWithoutPicture(link.Id, "Връзка", "https://bg.wikisource.org/wiki/A")
            },
            await _service.GetPagesWithoutPictureAsync());
    }

    [Fact]
    public async Task SetMissingPageShot_FillsAnyTeachersResource_ButNeverReplacesAPicture()
    {
        var resource = AddPage("https://bg.wikisource.org/wiki/A");

        Assert.True((await _service.SetMissingPageShotAsync(resource.Id, File(Jpeg))).Succeeded);
        var key = resource.PictureKey;

        Assert.Equal("условията са в източника", resource.PictureCredit!.License);
        Assert.Equal(ServiceError.Conflict, (await _service.SetMissingPageShotAsync(resource.Id, File(Png))).Error);
        Assert.Equal(key, resource.PictureKey);
        Assert.Equal(ServiceError.NotFound, (await _service.SetMissingPageShotAsync(99, File(Png))).Error);
        Assert.Equal(ServiceError.Invalid,
            (await _service.SetMissingPageShotAsync(AddPage("https://youtu.be/y").Id, File(Png))).Error);
    }
}
