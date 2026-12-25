using Microsoft.EntityFrameworkCore;
using System.Text;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Tests.Services;

public class ResourceUploadServiceTests
{
    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly FakeFileStorage _storage = new();
    private readonly ResourceUploadService _service;

    private readonly Category _math;
    private readonly GradeLevel _grade5;
    private readonly License _license;

    public ResourceUploadServiceTests()
    {
        _service = new ResourceUploadService(_context, _storage);

        _math = new Category { Name = "Математика" };
        _grade5 = new GradeLevel { Number = 5 };
        _license = new License { Name = "CC BY 4.0" };
        _context.Categories.Add(_math);
        _context.GradeLevels.Add(_grade5);
        _context.Licenses.Add(_license);
        _context.SaveChanges();
    }

    // ---------- helpers ----------

    private ResourceInput Input() => new()
    {
        Title = "Моят материал",
        Author = "Иван Петров",
        Source = "Собствен",
        Description = "Описание",
        LicenseId = _license.Id,
        CategoryIds = new List<int> { _math.Id },
        GradeLevelIds = new List<int> { _grade5.Id }
    };

    private static UploadedFile File(string name, byte[] bytes, long? declaredLength = null) =>
        new(name, null, declaredLength ?? bytes.Length, new MemoryStream(bytes));

    private static byte[] Pdf() => Encoding.ASCII.GetBytes("%PDF-1.5\nтест съдържание");
    private static byte[] Epub() => new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00 };
    private static byte[] Markdown() => Encoding.UTF8.GetBytes("# Заглавие\n\nНякакъв **текст**.");

    private async Task<ServiceResult<Resource>> UploadAsync(string name, byte[] bytes, ResourceInput? input = null) =>
        await _service.UploadAsync(input ?? Input(), File(name, bytes), ownerId: "teacher-1");

    // ---------- success ----------

    [Fact]
    public async Task UploadAsync_ValidPdf_CreatesUploadResourceWithFileAndStoresBytes()
    {
        var bytes = Pdf();

        var result = await UploadAsync("lesson.pdf", bytes);

        Assert.True(result.Succeeded);
        var resource = _context.Resources.Single();
        Assert.Equal(ResourceKind.Upload, resource.Kind);
        Assert.Equal("teacher-1", resource.OwnerId);
        Assert.Equal(string.Empty, resource.Url);
        Assert.Null(resource.NormalizedUrl);

        var file = _context.ResourceFiles.Single();
        Assert.Equal(resource.Id, file.ResourceId);
        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal("lesson.pdf", file.FileName);
        Assert.Equal(bytes.Length, file.SizeBytes);
        Assert.Equal(64, file.Sha256.Length);

        // The bytes landed in storage under the file's key
        Assert.True(_storage.Files.ContainsKey(file.StorageKey));
        Assert.Equal(bytes, _storage.Files[file.StorageKey]);
    }

    [Fact]
    public async Task UploadAsync_KeepsTheChosenAudience_WithoutUnknownFlags()
    {
        var input = Input();
        input.Audience = ResourceAudience.Teachers | (ResourceAudience)64;

        var result = await UploadAsync("lesson.pdf", Pdf(), input);

        Assert.True(result.Succeeded);
        Assert.Equal(ResourceAudience.Teachers, _context.Resources.Single().Audience);
    }

    [Fact]
    public async Task UploadAsync_ValidEpub_IsSavedWithEpubContentType()
    {
        var result = await UploadAsync("book.epub", Epub());

        Assert.True(result.Succeeded);
        Assert.Equal("application/epub+zip", _context.ResourceFiles.Single().ContentType);
    }

    [Fact]
    public async Task UploadAsync_ValidMarkdown_IsSavedWithMarkdownContentType()
    {
        var result = await UploadAsync("notes.md", Markdown());

        Assert.True(result.Succeeded);
        Assert.StartsWith("text/markdown", _context.ResourceFiles.Single().ContentType);
    }

    // ---------- type and content checks ----------

    [Fact]
    public async Task UploadAsync_PdfExtensionButWrongMagic_IsRejected()
    {
        var result = await UploadAsync("fake.pdf", Encoding.ASCII.GetBytes("not really a pdf"));

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Empty(_context.Resources);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_DisallowedExtension_IsRejected()
    {
        var result = await UploadAsync("program.exe", Pdf());

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("PDF, EPUB", result.Message);
    }

    [Fact]
    public async Task UploadAsync_BinaryDisguisedAsMarkdown_IsRejected()
    {
        var result = await UploadAsync("evil.md", new byte[] { 0x4D, 0x00, 0x5A, 0x00 });

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Empty(_context.Resources);
    }

    // ---------- size ----------

    [Fact]
    public async Task UploadAsync_EmptyFile_IsRejected()
    {
        var result = await UploadAsync("empty.pdf", Array.Empty<byte>());

        Assert.Equal(ServiceError.Invalid, result.Error);
    }

    [Fact]
    public async Task UploadAsync_FileLargerThanTheLimit_IsRejected_WithoutReadingIt()
    {
        // A tiny stream but a declared length over the limit: rejected before the bytes are read
        var file = File("big.pdf", Pdf(), declaredLength: UploadConstraints.MaxFileSizeBytes + 1);

        var result = await _service.UploadAsync(Input(), file, ownerId: "teacher-1");

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("по-голям", result.Message);
        Assert.Empty(_storage.Files);
    }

    // ---------- duplicates ----------

    [Fact]
    public async Task UploadAsync_SameFileTwice_SecondIsConflict_AndNothingIsDuplicated()
    {
        await UploadAsync("a.pdf", Pdf());

        var second = await UploadAsync("copy.pdf", Pdf());

        Assert.Equal(ServiceError.Conflict, second.Error);
        Assert.Single(_context.Resources);
        Assert.Single(_context.ResourceFiles);
        Assert.Single(_storage.Files);
    }

    // ---------- field validation ----------

    [Fact]
    public async Task UploadAsync_MissingLicense_IsRejected_AndFileIsNotStored()
    {
        var input = Input();
        input.LicenseId = null;

        var result = await UploadAsync("lesson.pdf", Pdf(), input);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("лиценз", result.Message);
        Assert.Empty(_context.Resources);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_NoSubjectSelected_IsRejected()
    {
        var input = Input();
        input.CategoryIds = new List<int>();

        var result = await UploadAsync("lesson.pdf", Pdf(), input);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("предмет", result.Message);
    }

    [Fact]
    public async Task UploadAsync_NonexistentSubject_IsRejected()
    {
        var input = Input();
        input.CategoryIds = new List<int> { 999 };

        var result = await UploadAsync("lesson.pdf", Pdf(), input);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("несъществуващ предмет", result.Message);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_NonexistentGrade_IsRejected()
    {
        var input = Input();
        input.GradeLevelIds = new List<int> { 999 };

        var result = await UploadAsync("lesson.pdf", Pdf(), input);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("несъществуващ клас", result.Message);
    }

    [Fact]
    public async Task UploadAsync_NonexistentLicense_IsRejected()
    {
        var input = Input();
        input.LicenseId = 999;

        var result = await UploadAsync("lesson.pdf", Pdf(), input);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("несъществуващ лиценз", result.Message);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_LongFileName_IsTruncatedToTheColumnLimit()
    {
        var longName = new string('a', 300) + ".pdf";

        var result = await UploadAsync(longName, Pdf());

        Assert.True(result.Succeeded);
        Assert.Equal(ResourceFile.FileNameMaxLength, _context.ResourceFiles.Single().FileName.Length);
    }

    [Fact]
    public async Task UploadAsync_PositiveDeclaredLengthButEmptyContent_IsRejected()
    {
        var file = File("x.pdf", Array.Empty<byte>(), declaredLength: 10);

        var result = await _service.UploadAsync(Input(), file, ownerId: "teacher-1");

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Empty(_context.Resources);
    }

    // A simple in-memory file storage that records what was saved
    // ---------- covers ----------

    [Fact]
    public async Task UploadAsync_BookWithCover_StoresTheCoverAndRecordsIt()
    {
        var result = await UploadAsync("book.epub", TestEpubs.Book(TestEpubs.JpegCover));

        Assert.True(result.Succeeded);
        var file = _context.ResourceFiles.Single();
        Assert.StartsWith(ResourceCovers.KeyPrefix, file.CoverKey);
        Assert.EndsWith(".jpg", file.CoverKey);
        Assert.Equal("image/jpeg", file.CoverContentType);
        Assert.Equal(TestEpubs.JpegCover, _storage.Files[file.CoverKey!]);
    }

    [Fact]
    public async Task UploadAsync_BookWithoutCover_HasNoCover()
    {
        var result = await UploadAsync("book.epub", TestEpubs.Book(cover: null));

        Assert.True(result.Succeeded);
        var file = _context.ResourceFiles.Single();
        Assert.Null(file.CoverKey);
        Assert.Null(file.CoverContentType);
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_PdfWithoutAPicture_HasNoCover()
    {
        await UploadAsync("lesson.pdf", Pdf());

        Assert.Null(_context.ResourceFiles.Single().CoverKey);
    }

    // ---------- the first page of a PDF, drawn by the browser ----------

    private static readonly byte[] JpegPicture = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4 };
    private static readonly byte[] PngPicture = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13 };

    private Task<ServiceResult<Resource>> UploadWithPictureAsync(string name, byte[] bytes, byte[] picture, long? declared = null) =>
        _service.UploadAsync(Input(), File(name, bytes), "teacher-1", File("cover.jpg", picture, declared));

    [Theory]
    [MemberData(nameof(AcceptedPictures))]
    public async Task UploadAsync_PdfWithAPicture_KeepsItAsTheCover(byte[] picture, string contentType, string extension)
    {
        var result = await UploadWithPictureAsync("lesson.pdf", Pdf(), picture);

        Assert.True(result.Succeeded);
        var file = _context.ResourceFiles.Single();
        Assert.StartsWith(ResourceCovers.KeyPrefix, file.CoverKey);
        Assert.EndsWith(extension, file.CoverKey);
        Assert.Equal(contentType, file.CoverContentType);
        Assert.Equal(picture, _storage.Files[file.CoverKey!]);
    }

    public static TheoryData<byte[], string, string> AcceptedPictures() => new()
    {
        { JpegPicture, "image/jpeg", ".jpg" },
        { PngPicture, "image/png", ".png" },
        { "RIFF\0\0\0\0WEBPVP8 "u8.ToArray(), "image/webp", ".webp" }
    };

    [Theory]
    [MemberData(nameof(RefusedPictures))]
    public async Task UploadAsync_PdfWithAPictureThatIsNotAccepted_IsUploadedWithoutACover(byte[] picture)
    {
        var result = await UploadWithPictureAsync("lesson.pdf", Pdf(), picture);

        Assert.True(result.Succeeded);
        Assert.Null(_context.ResourceFiles.Single().CoverKey);
        Assert.Single(_storage.Files);
    }

    public static TheoryData<byte[]> RefusedPictures() => new()
    {
        "GIF89a\u0001\0"u8.ToArray(),
        "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(),
        "<html><script>alert(1)</script>"u8.ToArray(),
        JpegPicture.Concat(new byte[ResourceCovers.MaxDrawnCoverBytes]).ToArray()
    };

    [Fact]
    public async Task UploadAsync_PictureLargerThanItSays_IsNotKept()
    {
        var large = JpegPicture.Concat(new byte[ResourceCovers.MaxDrawnCoverBytes]).ToArray();

        var result = await UploadWithPictureAsync("lesson.pdf", Pdf(), large, declared: 100);

        Assert.True(result.Succeeded);
        Assert.Null(_context.ResourceFiles.Single().CoverKey);
    }

    [Fact]
    public async Task UploadAsync_PictureOfMaxSize_IsKept()
    {
        var picture = JpegPicture.Concat(new byte[ResourceCovers.MaxDrawnCoverBytes - JpegPicture.Length]).ToArray();

        await UploadWithPictureAsync("lesson.pdf", Pdf(), picture);

        Assert.NotNull(_context.ResourceFiles.Single().CoverKey);
    }

    [Fact]
    public async Task UploadAsync_PictureForAnEpub_IsIgnored()
    {
        await UploadWithPictureAsync("book.epub", TestEpubs.Book(cover: null), JpegPicture);

        Assert.Null(_context.ResourceFiles.Single().CoverKey);
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_PictureForMarkdown_IsItsCover()
    {
        await UploadWithPictureAsync("notes.md", Markdown(), JpegPicture);

        Assert.Equal(JpegPicture, _storage.Files[_context.ResourceFiles.Single().CoverKey!]);
    }

    [Fact]
    public async Task UploadAsync_WhenTheDatabaseWriteFails_RemovesThePdfCoverToo()
    {
        var context = new FailingSaveContext();
        var license = new License { Name = "CC BY 4.0" };
        var subject = new Category { Name = "Литература" };
        var grade = new GradeLevel { Number = 9 };
        context.AddRange(license, subject, grade);
        context.SaveWorks = true;
        await context.SaveChangesAsync();
        context.SaveWorks = false;
        var input = Input();
        input.LicenseId = license.Id;
        input.CategoryIds = new List<int> { subject.Id };
        input.GradeLevelIds = new List<int> { grade.Id };

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            new ResourceUploadService(context, _storage).UploadAsync(
                input, File("lesson.pdf", Pdf()), "teacher-1", File("cover.jpg", JpegPicture)));

        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task UploadAsync_WhenTheDatabaseWriteFails_RemovesTheCoverToo()
    {
        var context = new FailingSaveContext();
        var license = new License { Name = "CC BY 4.0" };
        var subject = new Category { Name = "Литература" };
        var grade = new GradeLevel { Number = 9 };
        context.AddRange(license, subject, grade);
        context.SaveWorks = true;
        await context.SaveChangesAsync();
        context.SaveWorks = false;
        var input = Input();
        input.LicenseId = license.Id;
        input.CategoryIds = new List<int> { subject.Id };
        input.GradeLevelIds = new List<int> { grade.Id };

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            new ResourceUploadService(context, _storage).UploadAsync(input, File("book.epub", TestEpubs.Book(TestEpubs.JpegCover)), ownerId: "teacher-1"));

        Assert.Empty(_storage.Files);
    }

    // ---------- ReplaceFileAsync ----------

    private static byte[] OtherPdf() => Encoding.ASCII.GetBytes("%PDF-1.7\nnew version");

    private async Task<Resource> UploadedAsync(string name, byte[] bytes, byte[]? picture = null)
    {
        var result = await _service.UploadAsync(Input(), File(name, bytes), "teacher-1",
            picture == null ? null : File("cover.jpg", picture));
        Assert.True(result.Succeeded);
        return result.Value!;
    }

    private Task<ServiceResult<Resource>> ReplaceAsync(
        int id, string name, byte[] bytes, string user = "teacher-1", bool admin = false, byte[]? picture = null) =>
        _service.ReplaceFileAsync(id, File(name, bytes), user, admin, picture == null ? null : File("cover.jpg", picture));

    [Fact]
    public async Task ReplaceFileAsync_PutsTheNewFileInPlaceAndRemovesTheOldOne()
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf());
        var oldKey = _context.ResourceFiles.Single().StorageKey;

        var result = await ReplaceAsync(resource.Id, "version2.pdf", OtherPdf());

        Assert.True(result.Succeeded);
        var file = _context.ResourceFiles.Single();
        Assert.NotEqual(oldKey, file.StorageKey);
        Assert.Equal("version2.pdf", file.FileName);
        Assert.Equal(OtherPdf().Length, file.SizeBytes);
        Assert.Equal(OtherPdf(), _storage.Files[file.StorageKey]);
        Assert.False(_storage.Files.ContainsKey(oldKey));
        Assert.Single(_storage.Files);
        // the details of the resource stay
        Assert.Equal("Моят материал", _context.Resources.Single().Title);
    }

    [Fact]
    public async Task ReplaceFileAsync_CanChangeTheTypeOfTheFile()
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf());

        var result = await ReplaceAsync(resource.Id, "book.epub", TestEpubs.Book(TestEpubs.JpegCover));

        Assert.True(result.Succeeded);
        var file = _context.ResourceFiles.Single();
        Assert.Equal("application/epub+zip", file.ContentType);
        Assert.EndsWith(".epub", file.StorageKey);
        Assert.Equal("image/jpeg", file.CoverContentType);
        Assert.Equal(TestEpubs.JpegCover, _storage.Files[file.CoverKey!]);
    }

    [Fact]
    public async Task ReplaceFileAsync_RemovesTheOldCoverAndTakesTheNewOne()
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf(), JpegPicture);
        var oldCover = _context.ResourceFiles.Single().CoverKey!;

        var result = await ReplaceAsync(resource.Id, "v2.pdf", OtherPdf(), picture: PngPicture);

        Assert.True(result.Succeeded);
        var file = _context.ResourceFiles.Single();
        Assert.Equal("image/png", file.CoverContentType);
        Assert.Equal(PngPicture, _storage.Files[file.CoverKey!]);
        Assert.False(_storage.Files.ContainsKey(oldCover));
        Assert.Equal(2, _storage.Files.Count);
    }

    [Fact]
    public async Task ReplaceFileAsync_WithoutANewCover_LeavesNoCover()
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf(), JpegPicture);

        await ReplaceAsync(resource.Id, "v2.pdf", OtherPdf());

        var file = _context.ResourceFiles.Single();
        Assert.Null(file.CoverKey);
        Assert.Null(file.CoverContentType);
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task ReplaceFileAsync_TheSameFile_IsRefused()
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf());
        var key = _context.ResourceFiles.Single().StorageKey;

        var result = await ReplaceAsync(resource.Id, "again.pdf", Pdf());

        Assert.Equal(ServiceError.Conflict, result.Error);
        Assert.Contains("същият файл", result.Message);
        Assert.Equal(key, _context.ResourceFiles.Single().StorageKey);
        Assert.True(_storage.Files.ContainsKey(key));
    }

    [Fact]
    public async Task ReplaceFileAsync_AFileOfAnotherResource_IsRefused()
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf());
        await UploadedAsync("other.pdf", OtherPdf());

        var result = await ReplaceAsync(resource.Id, "copy.pdf", OtherPdf());

        Assert.Equal(ServiceError.Conflict, result.Error);
        Assert.Equal(2, _storage.Files.Count);
    }

    [Theory]
    [InlineData("virus.exe")]
    [InlineData("fake.pdf")]
    public async Task ReplaceFileAsync_AFileThatIsNotAllowed_IsRefusedAndKeepsTheOldOne(string name)
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf());
        var key = _context.ResourceFiles.Single().StorageKey;

        var result = await ReplaceAsync(resource.Id, name, Encoding.ASCII.GetBytes("MZ not a pdf"));

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal(key, _context.ResourceFiles.Single().StorageKey);
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task ReplaceFileAsync_TooLargeFile_IsRefused()
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf());

        var result = await _service.ReplaceFileAsync(resource.Id,
            File("big.pdf", OtherPdf(), declaredLength: UploadConstraints.MaxFileSizeBytes + 1), "teacher-1", false);

        Assert.Equal(ServiceError.Invalid, result.Error);
    }

    [Fact]
    public async Task ReplaceFileAsync_ByAnotherTeacher_IsForbidden()
    {
        var resource = await UploadedAsync("lesson.pdf", Pdf());

        var result = await ReplaceAsync(resource.Id, "v2.pdf", OtherPdf(), user: "teacher-2");

        Assert.Equal(ServiceError.Forbidden, result.Error);
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task ReplaceFileAsync_ResourceWithALink_IsNotFound()
    {
        var link = new Resource { Title = "Връзка", Author = "А", Url = "https://example.com", Kind = ResourceKind.Lesson, OwnerId = "teacher-1" };
        _context.Resources.Add(link);
        await _context.SaveChangesAsync();

        var result = await ReplaceAsync(link.Id, "v2.pdf", OtherPdf());

        Assert.Equal(ServiceError.NotFound, result.Error);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task ReplaceFileAsync_MissingResource_IsNotFound()
    {
        var result = await ReplaceAsync(999, "v2.pdf", OtherPdf());

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task ReplaceFileAsync_WhenTheDatabaseWriteFails_KeepsTheOldFileAndRemovesTheNewOne()
    {
        var context = new FailingSaveContext();
        var license = new License { Name = "CC BY 4.0" };
        var subject = new Category { Name = "Литература" };
        var grade = new GradeLevel { Number = 9 };
        context.AddRange(license, subject, grade);
        context.SaveWorks = true;
        await context.SaveChangesAsync();
        var input = Input();
        input.LicenseId = license.Id;
        input.CategoryIds = new List<int> { subject.Id };
        input.GradeLevelIds = new List<int> { grade.Id };
        var service = new ResourceUploadService(context, _storage);
        var resource = (await service.UploadAsync(input, File("lesson.pdf", Pdf()), "teacher-1")).Value!;
        var oldKey = _storage.Files.Keys.Single();
        context.SaveWorks = false;

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            service.ReplaceFileAsync(resource.Id, File("v2.pdf", OtherPdf()), "teacher-1", false, File("c.jpg", JpegPicture)));

        Assert.Equal(new[] { oldKey }, _storage.Files.Keys);
    }

    // ---------- documents written in the editor ----------

    [Fact]
    public async Task CreateDocumentAsync_SavesTheTextAsAMarkdownFileNamedAfterTheTitle()
    {
        var input = Input();
        input.Title = "Дроби: събиране и изваждане";

        var result = await _service.CreateDocumentAsync(input, "# Дроби\r\n\r\n$\\frac{1}{2}$", "teacher-1");

        Assert.True(result.Succeeded);
        var file = result.Value!.File!;
        Assert.Equal("Дроби събиране и изваждане.md", file.FileName);
        Assert.StartsWith("text/markdown", file.ContentType);
        Assert.Equal(ResourceKind.Upload, result.Value.Kind);
        Assert.Equal("teacher-1", result.Value.OwnerId);

        // Stored as UTF-8 without a byte order mark, with LF line endings
        var stored = _storage.Files[file.StorageKey];
        Assert.Equal("# Дроби\n\n$\\frac{1}{2}$", Encoding.UTF8.GetString(stored));
        Assert.NotEqual(0xEF, stored[0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n\n  ")]
    public async Task CreateDocumentAsync_Empty_IsRefused(string? markdown)
    {
        var result = await _service.CreateDocumentAsync(Input(), markdown, "teacher-1");

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal("Документът е празен.", result.Message);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task CreateDocumentAsync_TooLong_IsRefused()
    {
        var result = await _service.CreateDocumentAsync(Input(), new string('а', MarkdownDocument.MaxLength + 1), "teacher-1");

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("по-дълъг", result.Message);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task CreateDocumentAsync_SameTextTwice_IsADuplicate()
    {
        await _service.CreateDocumentAsync(Input(), "# Урок\n\nТекст", "teacher-1");

        // Only the line endings differ: the normalized text is the same file
        var result = await _service.CreateDocumentAsync(Input(), "# Урок\r\n\r\nТекст", "teacher-1");

        Assert.Equal(ServiceError.Conflict, result.Error);
    }

    [Fact]
    public async Task CreateDocumentAsync_InvalidFields_AreRefusedWithoutStoringAnything()
    {
        var input = Input();
        input.CategoryIds = new List<int>();

        var result = await _service.CreateDocumentAsync(input, "# Урок", "teacher-1");

        Assert.False(result.Succeeded);
        Assert.Empty(_storage.Files);
    }

    // ---------- editing a document's text ----------

    [Fact]
    public async Task Document_KeepsTheDrawnPicture_AndANewTextBringsANewOne()
    {
        var document = (await _service.CreateDocumentAsync(Input(), "# Урок", "teacher-1", File("cover.jpg", JpegPicture))).Value!;
        var first = document.File!.CoverKey!;
        Assert.Equal(JpegPicture, _storage.Files[first]);

        await _service.UpdateDocumentAsync(document.Id, "# Нов урок", "teacher-1", false, File("cover.jpg", PngPicture));

        Assert.Equal(PngPicture, _storage.Files[document.File.CoverKey!]);
        Assert.Equal("image/png", document.File.CoverContentType);
        Assert.DoesNotContain(first, _storage.Files.Keys);

        // Without a picture the old one goes too: it does not show the new text
        await _service.UpdateDocumentAsync(document.Id, "# Трети", "teacher-1", false);
        Assert.Null(document.File.CoverKey);
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task UpdateDocumentAsync_SameText_OnlyAddsAMissingPicture()
    {
        var document = await DocumentAsync("# Урок");
        var key = document.File!.StorageKey;

        await _service.UpdateDocumentAsync(document.Id, "# Урок", "teacher-1", false, File("cover.jpg", "GIF89a"u8.ToArray()));
        Assert.Null(document.File.CoverKey);

        await _service.UpdateDocumentAsync(document.Id, "# Урок", "teacher-1", false, File("cover.jpg", JpegPicture));
        var cover = document.File.CoverKey!;
        await _service.UpdateDocumentAsync(document.Id, "# Урок", "teacher-1", false, File("cover.jpg", PngPicture));

        Assert.Equal((key, cover), (document.File.StorageKey, document.File.CoverKey));
        Assert.Equal(JpegPicture, _storage.Files[cover]);
        Assert.Equal(2, _storage.Files.Count);
    }

    private async Task<Resource> DocumentAsync(string text = "# Урок\n\nТекст", string title = "Урок")
    {
        var input = Input();
        input.Title = title;
        return (await _service.CreateDocumentAsync(input, text, "teacher-1")).Value!;
    }

    [Fact]
    public async Task GetDocumentTextAsync_Owner_GetsTheText()
    {
        var document = await DocumentAsync("# Урок\n\n$x^2$");

        var result = await _service.GetDocumentTextAsync(document.Id, "teacher-1", isAdministrator: false);

        Assert.True(result.Succeeded);
        Assert.Equal(new DocumentText(document.Id, "Урок", "# Урок\n\n$x^2$"), result.Value);
    }

    [Fact]
    public async Task GetDocumentTextAsync_Administrator_MayNotEditAnotherTeachersText()
    {
        // As for every resource: the administrator may delete another teacher's document, not change it
        var document = await DocumentAsync();

        var result = await _service.GetDocumentTextAsync(document.Id, "admin-1", isAdministrator: true);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task GetDocumentTextAsync_AnotherTeacher_IsForbidden()
    {
        var document = await DocumentAsync();

        var result = await _service.GetDocumentTextAsync(document.Id, "teacher-2", isAdministrator: false);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task GetDocumentTextAsync_UploadedFileWithAByteOrderMarkAndCrLf_IsCleanText()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("# Заглавие\r\n\r\nТекст")).ToArray();
        var uploaded = (await UploadAsync("урок.md", bytes)).Value!;

        var result = await _service.GetDocumentTextAsync(uploaded.Id, "teacher-1", false);

        Assert.Equal("# Заглавие\n\nТекст", result.Value!.Text);
    }

    [Fact]
    public async Task GetDocumentTextAsync_NotMarkdownOrUnknownOrMissingFile_IsNotFound()
    {
        var pdf = (await UploadAsync("урок.pdf", Pdf())).Value!;
        var document = await DocumentAsync();
        _storage.Files.Remove(document.File!.StorageKey);

        Assert.Equal(ServiceError.NotFound, (await _service.GetDocumentTextAsync(pdf.Id, "teacher-1", false)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetDocumentTextAsync(9999, "teacher-1", false)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetDocumentTextAsync(document.Id, "teacher-1", false)).Error);
    }

    [Fact]
    public async Task UpdateDocumentAsync_NewText_ReplacesTheFileAndKeepsItsName()
    {
        var document = await DocumentAsync(title: "Дроби");
        var oldKey = document.File!.StorageKey;

        var result = await _service.UpdateDocumentAsync(document.Id, "# Дроби\r\n\r\nНов текст", "teacher-1", false);

        Assert.True(result.Succeeded);
        var file = result.Value!.File!;
        Assert.NotEqual(oldKey, file.StorageKey);
        Assert.Equal("Дроби.md", file.FileName);
        Assert.Equal("# Дроби\n\nНов текст", Encoding.UTF8.GetString(_storage.Files[file.StorageKey]));
        Assert.False(_storage.Files.ContainsKey(oldKey));
    }

    [Fact]
    public async Task UpdateDocumentAsync_SameText_ChangesNothing()
    {
        var document = await DocumentAsync("# Урок\n\nТекст");
        var key = document.File!.StorageKey;

        // Only the line endings differ: it is the same text
        var result = await _service.UpdateDocumentAsync(document.Id, "# Урок\r\n\r\nТекст", "teacher-1", false);

        Assert.True(result.Succeeded);
        Assert.Equal(key, result.Value!.File!.StorageKey);
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task UpdateDocumentAsync_EmptyText_IsRefused()
    {
        var document = await DocumentAsync();

        var result = await _service.UpdateDocumentAsync(document.Id, "   ", "teacher-1", false);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal("Документът е празен.", result.Message);
    }

    [Fact]
    public async Task UpdateDocumentAsync_AnotherTeacher_IsForbiddenAndTheFileStays()
    {
        var document = await DocumentAsync();
        var key = document.File!.StorageKey;

        var result = await _service.UpdateDocumentAsync(document.Id, "# Чужд текст", "teacher-2", false);

        Assert.Equal(ServiceError.Forbidden, result.Error);
        Assert.Equal(new[] { key }, _storage.Files.Keys);
    }

    [Fact]
    public async Task UpdateDocumentAsync_TextOfAnotherDocument_IsADuplicate()
    {
        await DocumentAsync("# Първи", "Първи");
        var second = await DocumentAsync("# Втори", "Втори");

        var result = await _service.UpdateDocumentAsync(second.Id, "# Първи", "teacher-1", false);

        Assert.Equal(ServiceError.Conflict, result.Error);
    }

    [Fact]
    public async Task UpdateDocumentAsync_OfAPdf_IsNotFound()
    {
        var pdf = (await UploadAsync("урок.pdf", Pdf())).Value!;

        Assert.Equal(ServiceError.NotFound, (await _service.UpdateDocumentAsync(pdf.Id, "# Текст", "teacher-1", false)).Error);
    }

    [Theory]
    [InlineData("Урок 1", "Урок 1.md")]
    [InlineData("  a/b\\c:d*e?f\"g<h>i|j  ", "a b c d e f g h i j.md")]
    [InlineData("Глава   две\tи\nтри", "Глава две и три.md")]
    [InlineData("Край...", "Край.md")]
    [InlineData("", "документ.md")]
    [InlineData(null, "документ.md")]
    [InlineData("???", "документ.md")]
    public void FileNameFor_MakesASafeName(string? title, string expected)
    {
        Assert.Equal(expected, MarkdownDocument.FileNameFor(title));
    }

    [Fact]
    public void FileNameFor_LongTitle_FitsTheColumn()
    {
        var name = MarkdownDocument.FileNameFor(new string('я', 400));

        Assert.Equal(ResourceFile.FileNameMaxLength, name.Length);
        Assert.EndsWith(".md", name);
    }

    // An in-memory database whose writes fail on demand
    private sealed class FailingSaveContext() : ApplicationDbContext(
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options)
    {
        public bool SaveWorks { get; set; }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            SaveWorks ? base.SaveChangesAsync(cancellationToken) : throw new DbUpdateException("write failed");
    }

    private sealed class FakeFileStorage : IFileStorage
    {
        public Dictionary<string, byte[]> Files { get; } = new();

        public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken = default)
        {
            using var buffer = new MemoryStream();
            content.CopyTo(buffer);
            Files[key] = buffer.ToArray();
            return Task.CompletedTask;
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream?>(Files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
        {
            Files.Remove(key);
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Files.ContainsKey(key));
    }
}
