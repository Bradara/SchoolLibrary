using System.Text;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services;

public class DocumentImageServiceTests
{
    private const string Teacher = "teacher-1";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly FixedTime _time = new(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
    private readonly DocumentImageService _service;

    public DocumentImageServiceTests()
    {
        _service = new DocumentImageService(_context, _storage, _time);
    }

    // ---------- helpers ----------

    private static byte[] Png(int length = 64)
    {
        var bytes = new byte[length];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        return bytes;
    }

    private static UploadedFile File(string name, byte[] bytes, long? declaredLength = null) =>
        new(name, "image/png", declaredLength ?? bytes.Length, new MemoryStream(bytes));

    private Task<ServiceResult<DocumentImage>> UploadAsync(string name, byte[] bytes) =>
        _service.UploadAsync(File(name, bytes), Teacher);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    // ---------- upload ----------

    [Fact]
    public async Task UploadAsync_Png_StoresTheBytesAndTheRow()
    {
        var bytes = Png();

        var result = await UploadAsync("C:\\Снимки\\схема.PNG", bytes);

        Assert.True(result.Succeeded);
        var image = result.Value!;
        Assert.StartsWith(DocumentImageService.KeyPrefix, image.StorageKey);
        Assert.EndsWith(".png", image.StorageKey);
        Assert.Equal("схема.png", image.FileName);
        Assert.Equal("image/png", image.ContentType);
        Assert.Equal(bytes.Length, image.SizeBytes);
        Assert.Equal(Teacher, image.OwnerId);
        Assert.Equal(_time.Now.UtcDateTime, image.UploadedOn);
        Assert.Equal(bytes, _storage.Files[image.StorageKey]);
        Assert.Equal(1, await _context.DocumentImages.CountAsync());
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 }, "image/jpeg", ".jpg")]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00 }, "image/gif", ".gif")]
    public async Task UploadAsync_OtherPictureTypes_AreRecognizedFromTheBytes(byte[] bytes, string type, string extension)
    {
        // The name says .png: the bytes decide
        var result = await UploadAsync("x.png", bytes);

        Assert.Equal(type, result.Value!.ContentType);
        Assert.EndsWith(extension, result.Value.StorageKey);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("<html><body>hi</body></html>")]
    [InlineData("%PDF-1.5")]
    public async Task UploadAsync_NotAPicture_IsRefused(string content)
    {
        var result = await UploadAsync("picture.png", Encoding.UTF8.GetBytes(content));

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("PNG, JPEG, GIF и WebP", result.Message);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_Empty_IsRefused()
    {
        var result = await UploadAsync("a.png", Array.Empty<byte>());

        Assert.Equal("Изберете изображение.", result.Message);
    }

    [Fact]
    public async Task UploadAsync_DeclaredTooLarge_IsRefusedWithoutReading()
    {
        var result = await _service.UploadAsync(File("big.png", Png(), DocumentImage.MaxSizeBytes + 1L), Teacher);

        Assert.Equal("Изображението е по-голямо от 2 МБ.", result.Message);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_LargerThanDeclared_IsRefused()
    {
        // The declared length is small, the stream is not
        var result = await _service.UploadAsync(File("big.png", Png(DocumentImage.MaxSizeBytes + 10), 100), Teacher);

        Assert.Equal("Изображението е по-голямо от 2 МБ.", result.Message);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_ExactlyTheLimit_IsAccepted()
    {
        var result = await UploadAsync("max.png", Png(DocumentImage.MaxSizeBytes));

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task UploadAsync_MoreThanTheDailyLimit_IsRefused()
    {
        for (var i = 0; i < DocumentImage.MaxPerUserPerDay; i++)
        {
            _context.DocumentImages.Add(new DocumentImage
            {
                StorageKey = $"documents/{i}.png", FileName = "a.png", ContentType = "image/png", SizeBytes = 1,
                OwnerId = Teacher, UploadedOn = _time.Now.UtcDateTime.AddHours(-23)
            });
        }
        await _context.SaveChangesAsync();

        var refused = await UploadAsync("one-more.png", Png());

        Assert.Equal(ServiceError.Invalid, refused.Error);
        Assert.Contains("100 изображения", refused.Message);

        // Another teacher is not affected, and the next day the teacher may upload again
        Assert.True((await _service.UploadAsync(File("other.png", Png()), "teacher-2")).Succeeded);
        _time.Now = _time.Now.AddHours(2);
        Assert.True((await UploadAsync("tomorrow.png", Png())).Succeeded);
    }

    [Fact]
    public async Task UploadAsync_WhenTheDatabaseFails_RemovesTheStoredFile()
    {
        var failing = new FailingSaveContext();
        var service = new DocumentImageService(failing, _storage, _time);

        await Assert.ThrowsAsync<DbUpdateException>(() => service.UploadAsync(File("a.png", Png()), Teacher));

        Assert.Empty(_storage.Files);
    }

    private sealed class FailingSaveContext() : ApplicationDbContext(
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options)
    {
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("write failed");
    }

    // ---------- open ----------

    [Fact]
    public async Task OpenAsync_ReturnsTheBytesAndTheType()
    {
        var bytes = Png();
        var image = (await UploadAsync("a.png", bytes)).Value!;
        var fileId = DocumentImageService.FileIdOf(image.StorageKey)!.Value;

        var opened = await _service.OpenAsync(fileId);

        Assert.NotNull(opened);
        Assert.Equal("image/png", opened.ContentType);
        using var copy = new MemoryStream();
        await opened.Content.CopyToAsync(copy);
        Assert.Equal(bytes, copy.ToArray());
    }

    [Fact]
    public async Task OpenAsync_UnknownId_IsNull()
    {
        await UploadAsync("a.png", Png());

        Assert.Null(await _service.OpenAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task OpenAsync_FileMissingFromTheStorage_IsNull()
    {
        var image = (await UploadAsync("a.png", Png())).Value!;
        _storage.Files.Clear();

        Assert.Null(await _service.OpenAsync(DocumentImageService.FileIdOf(image.StorageKey)!.Value));
    }

    [Theory]
    [InlineData("documents/0f8fad5bd9cb469fa16570867728950e.png", true)]
    [InlineData("questions/0f8fad5bd9cb469fa16570867728950e.png", false)]
    [InlineData("documents/not-a-guid.png", false)]
    public void FileIdOf_KnowsOnlyDocumentKeys(string key, bool expected)
    {
        Assert.Equal(expected, DocumentImageService.FileIdOf(key).HasValue);
    }
}
