using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;

namespace SchoolLibrary.Tests.Services.Assignments;

public class SubmissionServiceTests
{
    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly SubmissionService _service;
    private readonly Course _course;
    private readonly CourseItem _item;
    private readonly Assignment _assignment;

    public SubmissionServiceTests()
    {
        _service = new SubmissionService(_context, _storage);
        _course = new Course { Title = "Курс", OwnerId = "owner", CreatedOn = DateTime.UtcNow, Access = CourseAccess.Public };
        foreach (var (user, role, status) in new[]
        {
            ("co", CourseRole.Teacher, CourseMemberStatus.Active),
            ("student", CourseRole.Student, CourseMemberStatus.Active),
            ("other", CourseRole.Student, CourseMemberStatus.Active),
            ("pending", CourseRole.Student, CourseMemberStatus.Pending)
        })
        {
            _course.Members.Add(new CourseMember { UserId = user, Role = role, Status = status, JoinedOn = DateTime.UtcNow });
        }

        _assignment = new Assignment { Course = _course, Title = "Домашно", AcceptsText = true, AcceptsFiles = true, AllowLate = true, IsOpen = true, CreatedOn = DateTime.UtcNow };
        _item = new CourseItem { Topic = new CourseTopic { Course = _course, Title = "Тема", Order = 1 }, Assignment = _assignment, Order = 1 };
        _context.CourseItems.Add(_item);
        _context.SaveChanges();
    }

    private static ResourceViewer Student => TestViewers.Student("student");
    private static ResourceViewer Owner => TestViewers.Teacher("owner");
    private int Id => _assignment.Id;

    private static readonly byte[] PdfBytes = "%PDF-1.7"u8.ToArray();
    private static readonly byte[] JpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 1];
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] WebpBytes = "RIFF....WEBP"u8.ToArray();

    private static UploadedFile File(byte[] bytes, string name = "a.bin") =>
        new(name, "application/octet-stream", bytes.Length, new MemoryStream(bytes));

    private void Change(Action change)
    {
        change();
        _context.SaveChanges();
    }

    private List<AssignmentSubmission> Rows() =>
        _context.AssignmentSubmissions.AsNoTracking().Include(s => s.Files.OrderBy(f => f.Order)).OrderBy(s => s.Number).ToList();

    private async Task<AssignmentSubmission> HandInAsync(string text = "Решение")
    {
        Assert.True((await _service.SubmitAsync(Id, text, Student)).Succeeded);
        return _context.AssignmentSubmissions.Local.Single(s => s.Status == SubmissionStatus.Submitted);
    }

    private async Task<AssignmentSubmission> HandInAndReviewAsync(SubmissionStatus status)
    {
        var work = await HandInAsync();
        Change(() =>
        {
            work.Status = status;
            work.Points = status == SubmissionStatus.Graded ? 5 : null;
            work.Comment = "Виж пак";
        });
        return work;
    }

    // ---------- The state on the course page ----------

    [Fact]
    public async Task States_AreTheStudentsOwn_WithTheLastWork()
    {
        Assert.Empty(await _service.GetStatesAsync("student", []));
        Assert.Empty(await _service.GetStatesAsync("student", [Id]));

        await _service.SaveTextAsync(Id, "Чернова", Student);
        Assert.Equal(new SubmissionState(true, null, null, _assignment.MaxPoints), (await _service.GetStatesAsync("student", [Id]))[Id]);

        await HandInAndReviewAsync(SubmissionStatus.Returned);
        await _service.StartAsync(Id, Student);
        Assert.Equal(new SubmissionState(true, SubmissionStatus.Returned, null, _assignment.MaxPoints), (await _service.GetStatesAsync("student", [Id]))[Id]);

        await HandInAndReviewAsync(SubmissionStatus.Graded);
        Assert.Equal(new SubmissionState(false, SubmissionStatus.Graded, 5, _assignment.MaxPoints), (await _service.GetStatesAsync("student", [Id]))[Id]);
        Assert.Empty(await _service.GetStatesAsync("other", [Id]));
    }

    // ---------- The draft ----------

    [Fact]
    public async Task SaveText_KeepsOneDraft_OnTheServer()
    {
        await _service.SaveTextAsync(Id, "    код\r\nред 2  \n", Student);
        var saved = await _service.SaveTextAsync(Id, "    код\r\nред 3  \n", Student);

        var draft = Assert.Single(Rows());
        Assert.Equal("    код\nред 3", draft.Text);
        Assert.Equal((1, SubmissionStatus.Draft, saved.Value), (draft.Number, draft.Status, draft.SavedOn));
        var view = (await _service.GetAsync(Id, Student)).Value!;
        Assert.Equal(draft.Id, view.Draft!.Id);
        Assert.Empty(view.Work);
        Assert.True(view.CanWork);
        Assert.False(view.Replaces);
    }

    [Fact]
    public async Task ARefusedInput_LeavesNoEmptyDraft()
    {
        Assert.Equal(ServiceError.Invalid, (await _service.SaveTextAsync(Id, new string('я', 20_001), Student)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.SubmitAsync(Id, new string('я', 20_001), Student)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.AddFileAsync(Id, File("<svg>"u8.ToArray()), Student)).Error);
        Assert.Empty(Rows());
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task WhatTheAssignmentDoesNotAccept_IsRefused()
    {
        Change(() => _assignment.AcceptsText = false);
        Assert.Equal(ServiceError.Invalid, (await _service.SaveTextAsync(Id, "а", Student)).Error);
        Assert.Contains("файл", (await _service.SubmitAsync(Id, "а", Student)).Message);

        Change(() => (_assignment.AcceptsText, _assignment.AcceptsFiles) = (true, false));
        Assert.Equal(ServiceError.Invalid, (await _service.AddFileAsync(Id, File(PdfBytes), Student)).Error);
        Assert.Contains("Напишете", (await _service.SubmitAsync(Id, " ", Student)).Message);
    }

    // ---------- Files ----------

    [Fact]
    public async Task AddFile_TakesOnePdfAndFivePhotos_ByTheirBytes()
    {
        await _service.AddFileAsync(Id, File(PdfBytes, "C:\\дом\\работа.exe"), Student);
        foreach (var photo in new[] { JpegBytes, PngBytes, WebpBytes, JpegBytes, JpegBytes })
        {
            Assert.True((await _service.AddFileAsync(Id, File(photo, "снимка.heic"), Student)).Succeeded);
        }

        Assert.Contains("само един PDF", (await _service.AddFileAsync(Id, File(PdfBytes), Student)).Message);
        Assert.Contains("до 5 снимки", (await _service.AddFileAsync(Id, File(JpegBytes), Student)).Message);
        var files = Assert.Single(Rows()).Files.ToList();
        Assert.Equal([1, 2, 3, 4, 5, 6], files.Select(f => f.Order));
        Assert.Equal(["работа.pdf", "снимка.jpg", "снимка.png", "снимка.webp"], files.Take(4).Select(f => f.FileName));
        Assert.All(files, f => Assert.Matches("^submissions/[0-9a-f]{32}\\.[a-z]+$", f.StorageKey));
        Assert.Equal(6, _storage.Files.Count);
    }

    [Fact]
    public async Task AddFile_RefusesOtherTypes_EmptyAndTooLargeFiles()
    {
        foreach (var file in new[]
        {
            null, File([]), File("GIF89a"u8.ToArray()), File(new byte[SubmissionFile.MaxSizeBytes + 1]),
            new UploadedFile("a.pdf", "application/pdf", 5, new MemoryStream(new byte[SubmissionFile.MaxSizeBytes + 1]))
        })
        {
            Assert.Equal(ServiceError.Invalid, (await _service.AddFileAsync(Id, file, Student)).Error);
        }

        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task RemoveFile_IsOnlyFromTheOwnDraft_AndClosesTheGap()
    {
        var first = (await _service.AddFileAsync(Id, File(JpegBytes), Student)).Value;
        var second = (await _service.AddFileAsync(Id, File(PngBytes), Student)).Value;

        Assert.Equal(ServiceError.NotFound, (await _service.RemoveFileAsync(first, TestViewers.Student("other"))).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.RemoveFileAsync(first, Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.RemoveFileAsync(first, ResourceViewer.Anonymous)).Error);
        Assert.True((await _service.RemoveFileAsync(first, Student)).Succeeded);

        var left = Assert.Single(Rows().Single().Files);
        Assert.Equal((second, 1), (left.Id, left.Order));
        Assert.Equal(left.StorageKey, Assert.Single(_storage.Files).Key);

        await _service.SubmitAsync(Id, null, Student);
        Assert.Equal(ServiceError.Conflict, (await _service.RemoveFileAsync(second, Student)).Error);
    }

    [Fact]
    public async Task OpenFile_ADraftIsTheStudentsOwn_HandedInWorkIsAlsoForTheTeachers()
    {
        var file = (await _service.AddFileAsync(Id, File(JpegBytes, "стр1.jpg"), Student)).Value;
        ResourceViewer[] teachers = [Owner, TestViewers.Teacher("co"), TestViewers.Administrator()];
        ResourceViewer[] never = [TestViewers.Student("other"), TestViewers.Student("pending"), TestViewers.Teacher("stranger"), ResourceViewer.Anonymous];

        Assert.Equal("image/jpeg", (await _service.OpenFileAsync(file, Student)).Value!.ContentType);
        foreach (var viewer in teachers.Concat(never))
        {
            Assert.Equal(ServiceError.NotFound, (await _service.OpenFileAsync(file, viewer)).Error);
        }

        await _service.SubmitAsync(Id, null, Student);
        foreach (var viewer in teachers.Append(Student))
        {
            Assert.Equal("стр1.jpg", (await _service.OpenFileAsync(file, viewer)).Value!.FileName);
        }

        foreach (var viewer in never)
        {
            Assert.Equal(ServiceError.NotFound, (await _service.OpenFileAsync(file, viewer)).Error);
        }
    }

    // ---------- Who ----------

    [Fact]
    public async Task OnlyActiveStudents_WorkOnAVisibleAssignment()
    {
        foreach (var (viewer, error) in new[]
        {
            (Owner, ServiceError.Forbidden), (TestViewers.Administrator(), ServiceError.Forbidden),
            (TestViewers.Student("pending"), ServiceError.NotFound), (TestViewers.Student("visitor"), ServiceError.NotFound),
            (ResourceViewer.Anonymous, ServiceError.NotFound)
        })
        {
            Assert.Equal(error, (await _service.GetAsync(Id, viewer)).Error);
            Assert.Equal(error, (await _service.StartAsync(Id, viewer)).Error);
            Assert.Equal(error, (await _service.SaveTextAsync(Id, "а", viewer)).Error);
            Assert.Equal(error, (await _service.AddFileAsync(Id, File(PdfBytes), viewer)).Error);
            Assert.Equal(error, (await _service.SubmitAsync(Id, "а", viewer)).Error);
        }

        Change(() => _item.IsHidden = true);
        Assert.Equal(ServiceError.NotFound, (await _service.SubmitAsync(Id, "а", Student)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(999, Student)).Error);
        Assert.Empty(Rows());
    }

    [Fact]
    public async Task Get_ShowsOnlyTheOwnWork()
    {
        await HandInAsync();

        var other = (await _service.GetAsync(Id, TestViewers.Student("other"))).Value!;

        Assert.Null(other.Draft);
        Assert.Null(other.Last);
    }

    // ---------- Handing in ----------

    [Fact]
    public async Task Submit_HandsInTheDraft_WithTheTextFromTheForm()
    {
        await _service.SaveTextAsync(Id, "Старо", Student);
        await _service.AddFileAsync(Id, File(PdfBytes), Student);

        Assert.True((await _service.SubmitAsync(Id, "Ново", Student)).Succeeded);

        var work = Assert.Single(Rows());
        Assert.Equal(("Ново", SubmissionStatus.Submitted, 1), (work.Text, work.Status, work.Files.Count));
        Assert.NotNull(work.SubmittedOn);
        Assert.Null(work.LateBySeconds);
    }

    [Fact]
    public async Task Submit_Nothing_IsInvalid()
    {
        var result = await _service.SubmitAsync(Id, "  \n", Student);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.DoesNotContain(Rows(), s => s.Status != SubmissionStatus.Draft);
    }

    [Fact]
    public async Task AfterTheDeadline_WorkIsLate_OrRefused()
    {
        Change(() => _assignment.DueOn = DateTime.UtcNow.AddMinutes(-10));
        var work = await HandInAsync();
        Assert.InRange(work.LateBySeconds!.Value, 600, 660);

        Change(() => _assignment.AllowLate = false);
        var other = TestViewers.Student("other");
        Assert.Equal(ServiceError.Conflict, (await _service.SubmitAsync(Id, "а", other)).Error);
        Assert.Equal(ServiceError.Conflict, (await _service.SaveTextAsync(Id, "а", other)).Error);
        Assert.Contains("Срокът", (await _service.GetAsync(Id, other)).Value!.Refusal);
    }

    [Fact]
    public async Task AClosedAssignment_OrAnArchivedCourse_TakesNothing_ButIsRead()
    {
        Change(() => _assignment.IsOpen = false);
        Assert.Equal(ServiceError.Conflict, (await _service.SubmitAsync(Id, "а", Student)).Error);

        Change(() => (_assignment.IsOpen, _course.ArchivedOn) = (true, DateTime.UtcNow));
        Assert.Equal(ServiceError.Conflict, (await _service.SubmitAsync(Id, "а", Student)).Error);
        Assert.False((await _service.GetAsync(Id, Student)).Value!.CanWork);
    }

    // ---------- Replacing ----------

    [Fact]
    public async Task HandedInWork_StaysUntilTheNewOneTakesItsPlace()
    {
        Change(() => _assignment.DueOn = DateTime.UtcNow.AddDays(1));
        await _service.AddFileAsync(Id, File(PdfBytes), Student);
        var old = await HandInAsync("Първо");

        Assert.True((await _service.StartAsync(Id, Student)).Succeeded);
        var view = (await _service.GetAsync(Id, Student)).Value!;
        Assert.True(view.Replaces);
        Assert.Equal(("Първо", 1), (view.Draft!.Text, view.Draft.Files.Count));
        Assert.Equal(old.Id, view.Last!.Id);
        Assert.Equal(2, _storage.Files.Count);

        Assert.True((await _service.SubmitAsync(Id, "Второ", Student)).Succeeded);
        var work = Assert.Single(Rows());
        Assert.Equal(("Второ", 1, SubmissionStatus.Submitted), (work.Text, work.Number, work.Status));
        Assert.Equal(Assert.Single(work.Files).StorageKey, Assert.Single(_storage.Files).Key);
    }

    [Fact]
    public async Task ADraftThrownAway_LeavesTheHandedInWork()
    {
        await _service.AddFileAsync(Id, File(PdfBytes), Student);
        await HandInAsync("Първо");
        await _service.StartAsync(Id, Student);

        Assert.True((await _service.DiscardDraftAsync(Id, Student)).Succeeded);
        Assert.True((await _service.DiscardDraftAsync(Id, Student)).Succeeded);

        var work = Assert.Single(Rows());
        Assert.Equal(("Първо", SubmissionStatus.Submitted), (work.Text, work.Status));
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task AfterTheDeadline_HandedInWorkIsNotReplaced()
    {
        await HandInAsync();
        await _service.StartAsync(Id, Student);
        Change(() => _assignment.DueOn = DateTime.UtcNow.AddMinutes(-1));

        var result = await _service.SubmitAsync(Id, "Ново", Student);

        Assert.Equal(ServiceError.Conflict, result.Error);
        Assert.Contains("вече не може да се смени", result.Message);
        Assert.Equal("Решение", Rows().Single(s => s.Status == SubmissionStatus.Submitted).Text);
    }

    [Fact]
    public async Task GradedWork_IsFinal()
    {
        await HandInAndReviewAsync(SubmissionStatus.Graded);

        Assert.Equal(ServiceError.Conflict, (await _service.StartAsync(Id, Student)).Error);
        Assert.Contains("оценено", (await _service.SubmitAsync(Id, "Ново", Student)).Message);
        Assert.Single(Rows());
    }

    [Fact]
    public async Task ReturnedWork_StaysWithItsComment_AndTheNextTryIsNotLate_EvenAfterTheDeadline()
    {
        await HandInAndReviewAsync(SubmissionStatus.Returned);
        Change(() => (_assignment.DueOn, _assignment.AllowLate) = (DateTime.UtcNow.AddDays(-1), false));

        Assert.True((await _service.SubmitAsync(Id, "Поправено", Student)).Succeeded);

        var view = (await _service.GetAsync(Id, Student)).Value!;
        Assert.Equal([1, 2], view.Work.Select(s => s.Number));
        Assert.Equal("Виж пак", view.Work[0].Comment);
        Assert.Equal(("Поправено", (int?)null), (view.Last!.Text, view.Last.LateBySeconds));

        // Moving the deadline marks the first try, not the one the teacher asked for
        var teacher = new AssignmentService(_context, _storage);
        await teacher.UpdateAsync(Id, new AssignmentInput("Домашно", DueOn: DateTime.UtcNow.AddDays(-2)), Owner);
        Assert.Equal([true, false], Rows().Select(s => s.LateBySeconds != null));
    }

    [Fact]
    public async Task HandedInWork_IsSeen_AfterTheAssignmentIsHidden()
    {
        await HandInAsync();
        Change(() => _item.IsHidden = true);

        Assert.NotNull((await _service.GetAsync(Id, Student)).Value!.Last);
    }

    // ---------- Two things at once ----------

    [Fact]
    public async Task WorkGradedAtTheSameMoment_IsNotReplaced()
    {
        var old = await HandInAsync("Първо");
        await _service.StartAsync(Id, Student);
        // The request loaded the work as handed in; the teacher has graded it since
        _context.Entry(old).Property(s => s.Status).OriginalValue = SubmissionStatus.Graded;

        var result = await _service.SubmitAsync(Id, "Второ", Student);

        Assert.Equal(ServiceError.Conflict, result.Error);
        Assert.Contains(Rows(), s => s.Id == old.Id && s.Text == "Първо");
    }

    [Fact]
    public async Task AFailedUpload_LeavesNothingBehind()
    {
        var service = new SubmissionService(_context, new BrokenStorage());

        await Assert.ThrowsAsync<IOException>(() => service.AddFileAsync(Id, File(PdfBytes), Student));

        Assert.Empty(_context.SubmissionFiles);
    }

    private sealed class BrokenStorage : IFileStorage
    {
        public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken = default) => throw new IOException();
        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<Stream?>(null);
        public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }
}
