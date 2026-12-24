using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>A course copied by its teachers: the content goes along, nothing about the students does.</summary>
public class CourseCopyServiceTests
{
    private const string Owner = "owner";
    private const string CoTeacher = "co-teacher";
    private const string Student = "student";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly License _license = new() { Name = "CC BY 4.0" };
    private readonly Category _math = new() { Name = "Математика" };
    private readonly GradeLevel _fifth = new() { Number = 5 };
    private readonly Course _course;
    private readonly CourseTopic _topic;

    public CourseCopyServiceTests()
    {
        _course = new Course
        {
            Title = "Дроби", Description = "**Описание**", Access = CourseAccess.Public, License = _license, OwnerId = Owner,
            EnrollCode = "ABCDEFGH", RequireApproval = true, CreatedOn = DateTime.UtcNow.AddYears(-1)
        };
        _course.Categories.Add(_math);
        _course.GradeLevels.Add(_fifth);
        _course.Members.Add(new CourseMember { UserId = CoTeacher, Role = CourseRole.Teacher, JoinedOn = DateTime.UtcNow });
        _course.Members.Add(new CourseMember { UserId = Student, Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        _course.Topics.Add(new CourseTopic { Order = 1, Title = "Новини", IsAnnouncements = true });
        _course.Announcements.Add(new CourseAnnouncement { Text = "Утре е контролното", CreatedOn = DateTime.UtcNow });
        _topic = new CourseTopic { Order = 2, Title = "Събиране", Summary = "Накратко" };
        _course.Topics.Add(_topic);
        _context.Courses.Add(_course);
        _context.SaveChanges();
    }

    private CourseCopyService Service(IFileStorage? storage = null) => new(_context, storage ?? _storage);

    private Resource AddResource(string title, bool own = true, ResourceKind kind = ResourceKind.External,
        string? owner = Owner, ResourceAudience audience = ResourceAudience.Everyone)
    {
        var resource = new Resource
        {
            Title = title, Author = "Автор", Source = "Източник", Description = "Описание", Kind = kind, Audience = audience,
            Url = kind == ResourceKind.Upload ? "" : "https://example.com/" + title,
            NormalizedUrl = kind == ResourceKind.Upload ? null : "example.com/" + title,
            OwnerId = owner, CourseId = own ? _course.Id : null, LicenseId = _license.Id, CreatedOn = DateTime.UtcNow.AddYears(-1)
        };
        resource.Categories.Add(_math);
        resource.GradeLevels.Add(_fifth);
        _context.Resources.Add(resource);
        _context.SaveChanges();
        return resource;
    }

    private Resource AddUpload(string title, bool cover = false)
    {
        var resource = AddResource(title, kind: ResourceKind.Upload);
        resource.File = new ResourceFile
        {
            StorageKey = $"resources/{title}.pdf", FileName = title + ".pdf", ContentType = "application/pdf", SizeBytes = 3,
            Sha256 = "abc", UploadedOn = DateTime.UtcNow.AddYears(-1),
            CoverKey = cover ? $"covers/{title}.jpg" : null, CoverContentType = cover ? "image/jpeg" : null
        };
        _storage.Files[$"resources/{title}.pdf"] = new byte[] { 1, 2, 3 };
        if (cover)
        {
            _storage.Files[$"covers/{title}.jpg"] = new byte[] { 9 };
        }

        _context.SaveChanges();
        return resource;
    }

    private CourseItem AddItem(Resource? resource = null, Quiz? quiz = null, bool hidden = false, DateTime? from = null, string? note = null)
    {
        var item = new CourseItem
        {
            TopicId = _topic.Id, Order = _context.CourseItems.Count() + 1, ResourceId = resource?.Id, QuizId = quiz?.Id,
            IsHidden = hidden, VisibleFrom = from, Note = note
        };
        _context.CourseItems.Add(item);
        _context.SaveChanges();
        return item;
    }

    private Quiz AddQuiz(bool own)
    {
        var quiz = new Quiz { Title = "Упражнение", OwnerId = Owner, IsPublished = true, CourseId = own ? _course.Id : null, CreatedOn = DateTime.UtcNow };
        _context.Quizzes.Add(quiz);
        _context.SaveChanges();
        return quiz;
    }

    private async Task<(CourseCopy Result, Course Course)> CopyAsync(string userId = Owner)
    {
        // A fresh state, as in a request of its own
        _context.ChangeTracker.Clear();
        var result = await Service().CopyAsync(_course.Id, TestViewers.Teacher(userId));
        Assert.True(result.Succeeded, result.Message);
        _context.ChangeTracker.Clear();
        var course = await _context.Courses.AsNoTracking()
            .Include(c => c.Members).Include(c => c.Announcements).Include(c => c.Categories).Include(c => c.GradeLevels)
            .Include(c => c.Topics.OrderBy(t => t.Order)).ThenInclude(t => t.Items.OrderBy(i => i.Order)).ThenInclude(i => i.Resource).ThenInclude(r => r!.File)
            .SingleAsync(c => c.Id == result.Value!.CourseId);
        return (result.Value!, course);
    }

    [Theory]
    [InlineData(Owner)]
    [InlineData(CoTeacher)]
    public async Task TheCopy_IsAPrivateCourseOfTheOneWhoCopies_WithoutTheStudentsAndTheCode(string userId)
    {
        var (result, copy) = await CopyAsync(userId);

        Assert.NotEqual(_course.Id, copy.Id);
        Assert.Equal("Копие на Дроби", copy.Title);
        Assert.Equal(result.Title, copy.Title);
        Assert.Equal((userId, CourseAccess.Private, null), (copy.OwnerId, copy.Access, copy.EnrollCode));
        Assert.Equal(("**Описание**", _license.Id, true), (copy.Description, copy.LicenseId!.Value, copy.RequireApproval));
        Assert.True(copy.CreatedOn > DateTime.UtcNow.AddMinutes(-1));
        Assert.Empty(copy.Members);
        Assert.Empty(copy.Announcements);
        Assert.Equal(_math.Id, Assert.Single(copy.Categories).Id);
        Assert.Equal(_fifth.Id, Assert.Single(copy.GradeLevels).Id);
        Assert.Equal(new[] { "Новини", "Събиране" }, copy.Topics.Select(t => t.Title));
        Assert.Equal(new[] { true, false }, copy.Topics.Select(t => t.IsAnnouncements));
        Assert.Equal("Накратко", copy.Topics.Last().Summary);

        // The original stays as it was
        var original = await _context.Courses.Include(c => c.Members).Include(c => c.Topics).SingleAsync(c => c.Id == _course.Id);
        Assert.Equal((2, 2, "ABCDEFGH"), (original.Members.Count, original.Topics.Count, original.EnrollCode));
    }

    [Fact]
    public async Task OwnMaterials_AreCopied_AndCatalogOnes_StayLinks()
    {
        var own = AddResource("own");
        var catalog = AddResource("catalog", own: false);
        AddItem(own, note: "Прочетете");
        AddItem(catalog, hidden: true);

        var (result, copy) = await CopyAsync(CoTeacher);

        var items = copy.Topics.Last().Items.ToList();
        Assert.Equal(2, items.Count);
        var copied = items[0].Resource!;
        Assert.NotEqual(own.Id, copied.Id);
        Assert.Equal((copy.Id, CoTeacher, "own", own.Url, own.NormalizedUrl), (copied.CourseId!.Value, copied.OwnerId, copied.Title, copied.Url, copied.NormalizedUrl));
        Assert.Equal(("Автор", "Източник", "Описание", _license.Id), (copied.Author, copied.Source, copied.Description, copied.LicenseId!.Value));
        Assert.Equal(("Прочетете", false), (items[0].Note, items[0].IsHidden));
        Assert.Equal((catalog.Id, true), (items[1].ResourceId!.Value, items[1].IsHidden));
        Assert.Equal(3, await _context.Resources.CountAsync());
        Assert.Equal(1, await _context.Resources.CountAsync(r => r.Id == copied.Id && r.Categories.Any() && r.GradeLevels.Any()));
        Assert.Equal((0, 0), (result.MissingFiles.Count, result.Unavailable));
    }

    [Fact]
    public async Task AMaterialInTwoTopics_IsCopiedOnce_AndOneOutsideTheTopics_IsCopiedToo()
    {
        var own = AddResource("twice");
        AddResource("aside");
        AddItem(own);
        var second = new CourseTopic { CourseId = _course.Id, Order = 3, Title = "Преговор" };
        second.Items.Add(new CourseItem { Order = 1, ResourceId = own.Id });
        _context.CourseTopics.Add(second);
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync();

        Assert.Equal(2, await _context.Resources.CountAsync(r => r.CourseId == copy.Id));
        Assert.Single(copy.Topics.SelectMany(t => t.Items).Select(i => i.ResourceId).Distinct());
    }

    [Fact]
    public async Task Files_AndCovers_GetKeysOfTheirOwn()
    {
        AddItem(AddUpload("book", cover: true));

        var (_, copy) = await CopyAsync();

        var file = copy.Topics.Last().Items.Single().Resource!.File!;
        Assert.Matches("^resources/[0-9a-f]{32}\\.pdf$", file.StorageKey);
        Assert.Matches("^covers/[0-9a-f]{32}\\.jpg$", file.CoverKey);
        Assert.Equal(("book.pdf", "application/pdf", 3L, "abc", "image/jpeg"),
            (file.FileName, file.ContentType, file.SizeBytes, file.Sha256, file.CoverContentType));
        Assert.Equal(new byte[] { 1, 2, 3 }, _storage.Files[file.StorageKey]);
        Assert.Equal(new byte[] { 9 }, _storage.Files[file.CoverKey!]);

        // Deleting the old course leaves the copy whole
        await new CourseService(_context, _storage).DeleteAsync(_course.Id, TestViewers.Teacher(Owner));
        Assert.Equal(new[] { file.CoverKey!, file.StorageKey }, _storage.Files.Keys.Order());
    }

    [Fact]
    public async Task AFileThatIsGone_LeavesItsMaterialOut_AndNamesIt()
    {
        AddItem(AddUpload("gone"));
        AddItem(AddResource("own"));
        _storage.Files.Clear();

        var (result, copy) = await CopyAsync();

        Assert.Equal(new[] { "gone" }, result.MissingFiles);
        var item = Assert.Single(copy.Topics.Last().Items);
        Assert.Equal(("own", 1), (item.Resource!.Title, item.Order));
    }

    [Fact]
    public async Task ACoverThatIsGone_DoesNotStopTheFile()
    {
        AddItem(AddUpload("book", cover: true));
        _storage.Files.Remove("covers/book.jpg");

        var (_, copy) = await CopyAsync();

        var file = copy.Topics.Last().Items.Single().Resource!.File!;
        Assert.Equal((null, null), (file.CoverKey, file.CoverContentType));
    }

    [Fact]
    public async Task LessonSteps_PointToTheCopies_AndToTheCatalog()
    {
        var lesson = AddResource("lesson", kind: ResourceKind.Lesson);
        var own = AddResource("own");
        var catalog = AddResource("catalog", own: false);
        var quiz = AddQuiz(own: false);
        _context.LessonItems.AddRange(
            new LessonItem { LessonId = lesson.Id, Order = 1, ResourceId = own.Id, Note = "Първо" },
            new LessonItem { LessonId = lesson.Id, Order = 2, ResourceId = catalog.Id },
            new LessonItem { LessonId = lesson.Id, Order = 3, QuizId = quiz.Id });
        AddItem(lesson);

        var (_, copy) = await CopyAsync();

        var copiedLesson = copy.Topics.Last().Items.Single().ResourceId;
        var steps = await _context.LessonItems.Include(s => s.Resource).Where(s => s.LessonId == copiedLesson).OrderBy(s => s.Order).ToListAsync();
        Assert.Equal(3, steps.Count);
        Assert.Equal((copy.Id, "own", "Първо"), (steps[0].Resource!.CourseId!.Value, steps[0].Resource!.Title, steps[0].Note));
        Assert.Equal((catalog.Id, quiz.Id), (steps[1].ResourceId!.Value, steps[2].QuizId!.Value));
        Assert.Equal(3, await _context.LessonItems.CountAsync(s => s.LessonId == lesson.Id));
    }

    [Fact]
    public async Task ACatalogResourceTheViewerMayNotSee_IsLeftOut_AndTheOrderHasNoGap()
    {
        AddItem(AddResource("hidden", own: false, owner: Owner, audience: ResourceAudience.None));
        AddItem(AddResource("own"));

        var (result, copy) = await CopyAsync(CoTeacher);

        Assert.Equal(1, result.Unavailable);
        var item = Assert.Single(copy.Topics.Last().Items);
        Assert.Equal(("own", 1), (item.Resource!.Title, item.Order));
    }

    [Fact]
    public async Task WhatWaitedForAChosenTime_IsHiddenInTheCopy()
    {
        AddItem(AddResource("later"), from: DateTime.UtcNow.AddDays(3));
        AddItem(AddResource("now"));
        _topic.VisibleFrom = DateTime.UtcNow.AddDays(-3);
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync();

        var topic = copy.Topics.Last();
        Assert.Equal((true, null), (topic.IsHidden, topic.VisibleFrom));
        Assert.Equal(new[] { true, false }, topic.Items.Select(i => i.IsHidden));
        Assert.All(topic.Items, i => Assert.Null(i.VisibleFrom));
        Assert.False(copy.Topics.First().IsHidden);
    }

    [Fact]
    public async Task ALongTitle_IsCut_AndAnArchivedCourse_IsCopiedAsAnActiveOne()
    {
        _course.Title = new string('а', Course.MaxTitleLength);
        _course.ArchivedOn = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var (_, copy) = await CopyAsync();

        Assert.True(copy.Title.Length <= Course.MaxTitleLength);
        Assert.StartsWith("Копие на аа", copy.Title);
        Assert.Null(copy.ArchivedOn);
    }

    [Fact]
    public async Task ACopyOfACopy_KeepsTheTitle()
    {
        _course.Title = "Копие на Дроби";
        await _context.SaveChangesAsync();

        Assert.Equal("Копие на Дроби", (await CopyAsync()).Result.Title);
    }

    [Fact]
    public async Task OnlyTheCoursesTeachers_MayCopy()
    {
        var service = Service();

        async Task<ServiceError?> ErrorFor(ResourceViewer viewer) => (await service.CopyAsync(_course.Id, viewer)).Error;

        Assert.Equal(ServiceError.Forbidden, await ErrorFor(TestViewers.Student(Student)));
        Assert.Equal(ServiceError.Forbidden, await ErrorFor(TestViewers.Teacher("stranger")));
        Assert.Equal(ServiceError.Forbidden, await ErrorFor(TestViewers.Administrator()));
        Assert.Equal(ServiceError.Forbidden, await ErrorFor(ResourceViewer.Anonymous));
        // In the course as a teacher, but no longer a teacher in the library
        Assert.Equal(ServiceError.Forbidden, await ErrorFor(TestViewers.Student(CoTeacher)));

        _course.Access = CourseAccess.Private;
        await _context.SaveChangesAsync();
        Assert.Equal(ServiceError.NotFound, await ErrorFor(TestViewers.Teacher("stranger")));
        Assert.Equal(ServiceError.NotFound, (await service.CopyAsync(999, TestViewers.Teacher(Owner))).Error);
        Assert.Single(_context.Courses);
    }

    [Fact]
    public async Task AFailedCopy_LeavesNoCourseAndNoFiles()
    {
        AddItem(AddUpload("first", cover: true));
        AddItem(AddUpload("second"));
        var before = _storage.Files.Keys.Order().ToList();

        // The third write fails, after the first file and its cover are already stored
        await Assert.ThrowsAsync<IOException>(() =>
            Service(new FailingStorage(_storage, failOnSave: 3)).CopyAsync(_course.Id, TestViewers.Teacher(Owner)));

        Assert.Equal(before, _storage.Files.Keys.Order());
        _context.ChangeTracker.Clear();
        Assert.Single(_context.Courses);
        Assert.Equal(2, _context.Resources.Count());
    }

    private sealed class FailingStorage(InMemoryFileStorage inner, int failOnSave) : IFileStorage
    {
        private int _saves;

        public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken = default) =>
            ++_saves == failOnSave ? throw new IOException("full") : inner.SaveAsync(key, content, cancellationToken);

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default) => inner.OpenReadAsync(key, cancellationToken);

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => inner.DeleteAsync(key, cancellationToken);

        public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default) => inner.ExistsAsync(key, cancellationToken);
    }
}
