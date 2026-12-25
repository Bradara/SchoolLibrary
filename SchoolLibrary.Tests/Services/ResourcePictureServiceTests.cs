using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services;

public class ResourcePictureServiceTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2 };
    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 3, 4 };

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly ResourcePictureService _service;

    public ResourcePictureServiceTests()
    {
        _service = new ResourcePictureService(_context, _storage);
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
}
