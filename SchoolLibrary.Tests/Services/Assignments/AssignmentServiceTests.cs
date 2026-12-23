using System.Text;
using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Assignments;

public class AssignmentServiceTests
{
    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly InMemoryFileStorage _storage = new();
    private readonly AssignmentService _service;
    private readonly CourseService _courses;
    private readonly Course _course;
    private readonly CourseTopic _topic;

    public AssignmentServiceTests()
    {
        _service = new AssignmentService(_context, _storage);
        _courses = new CourseService(_context, _storage);
        _course = new Course { Title = "Курс", OwnerId = "owner", CreatedOn = DateTime.UtcNow };
        foreach (var (user, role, status) in new[]
        {
            ("co", CourseRole.Teacher, CourseMemberStatus.Active),
            ("student", CourseRole.Student, CourseMemberStatus.Active),
            ("pending", CourseRole.Student, CourseMemberStatus.Pending)
        })
        {
            _course.Members.Add(new CourseMember { UserId = user, Role = role, Status = status, JoinedOn = DateTime.UtcNow });
        }

        _topic = new CourseTopic { Course = _course, Title = "Тема", Order = 1 };
        _context.CourseTopics.Add(_topic);
        _context.SaveChanges();
    }

    private static ResourceViewer Owner => TestViewers.Teacher("owner");
    private static ResourceViewer CoTeacher => TestViewers.Teacher("co");
    private static ResourceViewer Student => TestViewers.Student("student");
    private static ResourceViewer Stranger => TestViewers.Teacher("stranger");
    private static ResourceViewer Admin => TestViewers.Administrator();

    private static AssignmentInput Input(string? title = "Домашно 1") => new(title, "Решете **задача 3**");

    private async Task<int> CreateAsync(AssignmentInput? input = null) =>
        (await _service.CreateAsync(_topic.Id, input ?? Input(), Owner)).Value;

    private static UploadedFile Pdf(string name = "условие.pdf", string content = "%PDF-1.7 test")
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new UploadedFile(name, "application/pdf", bytes.Length, new MemoryStream(bytes));
    }

    private AssignmentSubmission AddWork(int id, SubmissionStatus status, string user = "student", int number = 1,
        decimal? points = null, DateTime? submittedOn = null)
    {
        var work = new AssignmentSubmission
        {
            AssignmentId = id, UserId = user, Number = number, Status = status, Points = points, SavedOn = DateTime.UtcNow,
            SubmittedOn = status == SubmissionStatus.Draft ? null : submittedOn ?? DateTime.UtcNow
        };
        _context.AssignmentSubmissions.Add(work);
        _context.SaveChanges();
        return work;
    }

    private Assignment Stored(int id) => _context.Assignments.AsNoTracking().Single(a => a.Id == id);

    // ---------- Creating ----------

    [Fact]
    public async Task Create_MakesAnOpenAssignment_AtTheEndOfTheTopic()
    {
        await CreateAsync();
        var due = DateTime.UtcNow.AddDays(3);

        var result = await _service.CreateAsync(_topic.Id,
            new AssignmentInput("  Домашно \n 2 ", " Ред 1\r\nРед 2 ", due, false, true, false, 20), CoTeacher);

        var stored = Stored(result.Value);
        Assert.Equal("Домашно 2", stored.Title);
        Assert.Equal("Ред 1\nРед 2", stored.Instructions);
        Assert.Equal(due, stored.DueOn);
        Assert.True(stored.IsOpen && stored.AcceptsText);
        Assert.False(stored.AllowLate || stored.AcceptsFiles || stored.HasGrade);
        Assert.Equal(_course.Id, stored.CourseId);
        Assert.Equal(2, _context.CourseItems.Single(i => i.AssignmentId == stored.Id).Order);
    }

    [Fact]
    public async Task Create_KeepsALocalDeadlineInUtc()
    {
        var local = DateTime.Now.AddDays(1);

        var stored = Stored(await CreateAsync(Input() with { DueOn = DateTime.SpecifyKind(local, DateTimeKind.Unspecified) }));

        Assert.Equal(local.ToUniversalTime(), stored.DueOn);
        Assert.Equal(DateTimeKind.Utc, stored.DueOn!.Value.Kind);
    }

    public static TheoryData<AssignmentInput, string> Invalid => new()
    {
        { Input(" "), "Въведете заглавие" },
        { Input(new string('я', 201)), "до 200" },
        { Input() with { Instructions = new string('я', 20_001) }, "до 20000" },
        { Input() with { AcceptsText = false, AcceptsFiles = false }, "какво предават" },
        { Input() with { MaxPoints = 0 }, "от 1 до 100" },
        { Input() with { MaxPoints = 101 }, "от 1 до 100" },
        { Input() with { DueOn = DateTime.UtcNow.AddMinutes(-1) }, "вече е минал" },
        { Input() with { HasGrade = true, GradingMethod = (GradingMethod)9 }, "начин на оценяване" },
        { Input() with { HasGrade = true, GradeScaleId = 999 }, "една от скалите" }
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task Create_ChecksTheInput(AssignmentInput input, string message)
    {
        var result = await _service.CreateAsync(_topic.Id, input, Owner);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains(message, result.Message);
        Assert.Empty(_context.Assignments);
        Assert.Empty(_context.CourseItems);
    }

    [Fact]
    public async Task EveryChange_IsOnlyForTheCoursesTeachers()
    {
        var id = await CreateAsync();
        var file = (await _service.AddFileAsync(id, Pdf(), Owner)).Value;

        foreach (var (viewer, error) in new[]
        {
            (Student, ServiceError.Forbidden), (Admin, ServiceError.Forbidden), (Stranger, ServiceError.NotFound),
            (ResourceViewer.Anonymous, ServiceError.NotFound)
        })
        {
            // Making something in a topic is asked by the user's id, so an administrator is an outsider there
            Assert.Equal(viewer == Admin ? ServiceError.NotFound : error, (await _service.CreateAsync(_topic.Id, Input(), viewer)).Error);
            Assert.Equal(error, (await _service.UpdateAsync(id, Input(), viewer)).Error);
            Assert.Equal(error, (await _service.SetOpenAsync(id, false, viewer)).Error);
            Assert.Equal(error, (await _service.AddFileAsync(id, Pdf(), viewer)).Error);
            Assert.Equal(error, (await _service.RemoveFileAsync(file, viewer)).Error);
            Assert.Equal(error, (await _service.DeleteAsync(id, viewer)).Error);
        }

        Assert.Equal(ServiceError.NotFound, (await _service.UpdateAsync(999, Input(), Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.RemoveFileAsync(999, Owner)).Error);
    }

    [Fact]
    public async Task AnArchivedCourse_IsReadOnly()
    {
        var id = await CreateAsync();
        _course.ArchivedOn = DateTime.UtcNow;
        _context.SaveChanges();

        Assert.Equal(ServiceError.Conflict, (await _service.UpdateAsync(id, Input(), Owner)).Error);
        Assert.Equal(ServiceError.Conflict, (await _service.DeleteAsync(id, Owner)).Error);
        Assert.False((await _service.GetAsync(id, Owner)).Value!.CanEdit);
    }

    // ---------- Reading ----------

    [Fact]
    public async Task Get_CountsEachStudentsLastWork_AndNoDrafts()
    {
        var id = await CreateAsync();
        AddWork(id, SubmissionStatus.Returned);
        AddWork(id, SubmissionStatus.Submitted, number: 2);
        AddWork(id, SubmissionStatus.Submitted, "s2");
        AddWork(id, SubmissionStatus.Graded, "s2", 2, 5);
        AddWork(id, SubmissionStatus.Draft, "s3");

        var view = (await _service.GetAsync(id, CoTeacher)).Value!;

        Assert.Equal((2, 1), (view.Handed, view.Waiting));
        Assert.True(view.CanEdit);
        Assert.False(view.CanDelete);
    }

    [Fact]
    public async Task Get_IsForTheTeachersAndAdministrators()
    {
        var id = await CreateAsync();

        Assert.False((await _service.GetAsync(id, Admin)).Value!.CanEdit);
        Assert.Equal(ServiceError.Forbidden, (await _service.GetAsync(id, Student)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(id, Stranger)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(999, Owner)).Error);
    }

    // ---------- Changing ----------

    [Fact]
    public async Task Update_AMovedDeadline_ChangesWhatIsLate()
    {
        var now = DateTime.UtcNow;
        var id = await CreateAsync(Input() with { DueOn = now.AddDays(1) });
        var work = AddWork(id, SubmissionStatus.Submitted, submittedOn: now);

        await _service.UpdateAsync(id, Input() with { DueOn = now.AddMinutes(-10) }, Owner);
        Assert.Equal(600, _context.AssignmentSubmissions.AsNoTracking().Single(s => s.Id == work.Id).LateBySeconds);

        await _service.UpdateAsync(id, Input(), Owner);
        Assert.Null(_context.AssignmentSubmissions.AsNoTracking().Single(s => s.Id == work.Id).LateBySeconds);
    }

    [Fact]
    public async Task Update_TheMaximum_DoesNotGoBelowGivenPoints()
    {
        var id = await CreateAsync();
        AddWork(id, SubmissionStatus.Graded, points: 7.5m);

        var low = await _service.UpdateAsync(id, Input() with { MaxPoints = 7 }, Owner);

        Assert.Equal(ServiceError.Invalid, low.Error);
        Assert.Contains("7,5", low.Message);
        Assert.True((await _service.UpdateAsync(id, Input() with { MaxPoints = 8 }, Owner)).Succeeded);
    }

    [Fact]
    public async Task SetOpen_ClosesAndOpens()
    {
        var id = await CreateAsync();

        await _service.SetOpenAsync(id, false, Owner);
        Assert.False(Stored(id).IsOpen);
        await _service.SetOpenAsync(id, true, Owner);
        Assert.True(Stored(id).IsOpen);
    }

    // ---------- The grade ----------

    private GradeScale AddScale(string owner)
    {
        var scale = new GradeScale { Name = "Моя", OwnerId = owner, Three = 40, Four = 60, Five = 80, Six = 95, CreatedOn = DateTime.UtcNow };
        _context.GradeScales.Add(scale);
        _context.SaveChanges();
        return scale;
    }

    [Fact]
    public async Task TheGrade_UsesTheOwnersScale_OrAFormula_OrThereIsNone()
    {
        var scale = AddScale("owner");
        var foreign = AddScale("co");
        var graded = Input() with { HasGrade = true, GradeScaleId = scale.Id };

        Assert.Equal(ServiceError.Invalid,
            (await _service.CreateAsync(_topic.Id, graded with { GradeScaleId = foreign.Id }, CoTeacher)).Error);

        var withScale = await _context.Assignments.SingleAsync(a => a.Id == CreateAsync(graded).Result);
        Assert.Equal(40, ExamGrading.ForAssignment(withScale)!.Three);

        var formula = Stored(await CreateAsync(graded with { GradingMethod = GradingMethod.TimesSix }));
        Assert.Null(formula.GradeScaleId);
        Assert.Equal(4.5m, ExamGrading.ForAssignment(formula)!.Mark(7.5m, 10));

        var pointsOnly = Stored(await CreateAsync(graded with { HasGrade = false }));
        Assert.Null(pointsOnly.GradeScaleId);
        Assert.Null(ExamGrading.ForAssignment(pointsOnly));
    }

    [Fact]
    public async Task AScaleAlreadyChosen_Stays_AfterTheCourseChangesHands()
    {
        var graded = Input() with { HasGrade = true, GradeScaleId = AddScale("owner").Id };
        var id = await CreateAsync(graded);
        _course.OwnerId = "co";
        _context.SaveChanges();

        Assert.True((await _service.UpdateAsync(id, graded with { Title = "Ново" }, CoTeacher)).Succeeded);
    }

    [Fact]
    public async Task AScaleUsedByAnAssignment_IsNotDeleted_AndIsCounted()
    {
        var scale = AddScale("owner");
        await CreateAsync(Input() with { HasGrade = true, GradeScaleId = scale.Id });
        var scales = new GradeScaleService(_context);

        var result = await scales.DeleteAsync(scale.Id, "owner", false);
        var item = Assert.Single(await scales.GetForOwnerAsync("owner"));

        Assert.Equal(ServiceError.Conflict, result.Error);
        Assert.Contains("от 1 задание.", result.Message);
        Assert.True(item.IsUsed);
        Assert.Equal("1 задание", item.UsageText);
    }

    [Theory]
    [InlineData(0, 0, "0 изпита")]
    [InlineData(1, 0, "1 изпит")]
    [InlineData(2, 3, "2 изпита и 3 задания")]
    public void TheUsageOfAScale_IsReadable(int exams, int assignments, string expected) =>
        Assert.Equal(expected, GradeScaleListItem.Usage(exams, assignments));

    // ---------- In the course ----------

    [Fact]
    public async Task TheCourse_ShowsItToTheMembersOnly_AndItIsNotPickedElsewhere()
    {
        _course.Access = CourseAccess.Public;
        var due = DateTime.UtcNow.AddDays(1);
        var id = await CreateAsync(Input() with { DueOn = due });
        await _service.SetOpenAsync(id, false, Owner);

        foreach (var viewer in new[] { Owner, Admin, Student })
        {
            var item = Assert.Single((await _courses.GetAsync(_course.Id, viewer))!.Topics.Single(t => t.Id == _topic.Id).Items);
            Assert.Equal((CourseItemKind.Assignment, id, "Домашно 1", true, due), (item.Kind, item.TargetId, item.Title, item.IsClosed, item.DueOn!.Value));
        }

        foreach (var viewer in new[] { Stranger, TestViewers.Student("pending"), ResourceViewer.Anonymous })
        {
            Assert.All((await _courses.GetAsync(_course.Id, viewer))!.Topics, t => Assert.Empty(t.Items));
        }

        var other = (await _courses.AddTopicAsync(_course.Id, new CourseTopicInput("Друга", null), Owner)).Value;
        Assert.False((await _courses.AddItemsAsync(other, [new CourseTarget(CourseItemKind.Assignment, id)], Owner)).Succeeded);
    }

    // ---------- Files ----------

    [Fact]
    public async Task AddFile_StoresAPdf_UnderAGeneratedKey_UpToThree()
    {
        var id = await CreateAsync();

        Assert.True((await _service.AddFileAsync(id, Pdf("..\\папка/лист 1.PDF"), Owner)).Succeeded);
        await _service.AddFileAsync(id, Pdf(), Owner);
        await _service.AddFileAsync(id, Pdf(), Owner);
        var fourth = await _service.AddFileAsync(id, Pdf(), Owner);

        Assert.Equal(ServiceError.Invalid, fourth.Error);
        var file = _context.AssignmentFiles.OrderBy(f => f.Id).First();
        Assert.Equal("лист 1.pdf", file.FileName);
        Assert.Matches("^assignments/[0-9a-f]{32}\\.pdf$", file.StorageKey);
        Assert.Equal(3, _storage.Files.Count);
        Assert.Equal(3, (await _service.GetAsync(id, Owner)).Value!.Assignment.Files.Count);
    }

    [Fact]
    public async Task AddFile_RefusesWhatIsNotAPdf_IsEmpty_OrIsTooLarge_AlsoWithAFalseLength()
    {
        var id = await CreateAsync();
        var big = new MemoryStream(new byte[AssignmentFile.MaxSizeBytes + 1]);

        foreach (var file in new[]
        {
            null, Pdf(content: "<html>"), Pdf(content: ""),
            new UploadedFile("a.pdf", "application/pdf", AssignmentFile.MaxSizeBytes + 1L, Stream.Null),
            new UploadedFile("a.pdf", "application/pdf", 10, big)
        })
        {
            Assert.Equal(ServiceError.Invalid, (await _service.AddFileAsync(id, file, Owner)).Error);
        }

        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task RemoveFile_RemovesTheRowAndTheStoredFile()
    {
        var file = (await _service.AddFileAsync(await CreateAsync(), Pdf(), Owner)).Value;

        Assert.True((await _service.RemoveFileAsync(file, CoTeacher)).Succeeded);

        Assert.Empty(_context.AssignmentFiles);
        Assert.Empty(_storage.Files);
    }

    [Theory]
    [InlineData(CourseAccess.Private)]
    [InlineData(CourseAccess.Public)]
    public async Task OpenFile_IsForTheMembers_EvenInAPublicCourse(CourseAccess access)
    {
        _course.Access = access;
        _context.SaveChanges();
        var file = (await _service.AddFileAsync(await CreateAsync(), Pdf(), Owner)).Value;

        foreach (var viewer in new[] { Owner, CoTeacher, Admin, Student })
        {
            var opened = await _service.OpenFileAsync(file, viewer);
            Assert.Equal("application/pdf", opened.Value!.ContentType);
            Assert.Equal("условие.pdf", opened.Value.FileName);
        }

        foreach (var viewer in new[] { Stranger, TestViewers.Student("pending"), ResourceViewer.Anonymous })
        {
            Assert.Equal(ServiceError.NotFound, (await _service.OpenFileAsync(file, viewer)).Error);
        }

        Assert.Equal(ServiceError.NotFound, (await _service.OpenFileAsync(999, Owner)).Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenFile_OfAHiddenAssignment_IsForAStudent_OnlyAfterTheyHandedIn(bool hideTopic)
    {
        var id = await CreateAsync();
        var file = (await _service.AddFileAsync(id, Pdf(), Owner)).Value;
        _topic.IsHidden = hideTopic;
        _context.CourseItems.Single().IsHidden = !hideTopic;
        var draft = AddWork(id, SubmissionStatus.Draft);

        Assert.Equal(ServiceError.NotFound, (await _service.OpenFileAsync(file, Student)).Error);

        draft.Status = SubmissionStatus.Submitted;
        _context.SaveChanges();
        Assert.True((await _service.OpenFileAsync(file, Student)).Succeeded);
    }

    [Fact]
    public async Task OpenFile_WhoseContentIsMissing_IsNotFound()
    {
        var file = (await _service.AddFileAsync(await CreateAsync(), Pdf(), Owner)).Value;
        _storage.Files.Clear();

        Assert.Equal(ServiceError.NotFound, (await _service.OpenFileAsync(file, Owner)).Error);
    }

    // ---------- Deleting ----------

    [Fact]
    public async Task Delete_RemovesDraftsAndFiles_AndClosesTheGapInTheTopic()
    {
        var first = await CreateAsync();
        var second = await CreateAsync();
        await _service.AddFileAsync(first, Pdf(), Owner);
        var draft = AddWork(first, SubmissionStatus.Draft);
        _context.SubmissionFiles.Add(new SubmissionFile { SubmissionId = draft.Id, Order = 1, StorageKey = "submissions/a.jpg", FileName = "a.jpg", ContentType = "image/jpeg", SizeBytes = 1 });
        _context.SaveChanges();
        _storage.Files["submissions/a.jpg"] = [1];

        Assert.True((await _service.DeleteAsync(first, Owner)).Succeeded);

        Assert.Equal(second, _context.Assignments.Single().Id);
        Assert.Equal(1, _context.CourseItems.Single().Order);
        Assert.Empty(_context.AssignmentSubmissions);
        Assert.Empty(_context.AssignmentFiles);
        Assert.Empty(_storage.Files);
    }

    [Theory]
    [InlineData(SubmissionStatus.Submitted)]
    [InlineData(SubmissionStatus.Returned)]
    [InlineData(SubmissionStatus.Graded)]
    public async Task Delete_WithHandedInWork_IsAConflict_ForTheAssignmentAndTheCourse(SubmissionStatus status)
    {
        var id = await CreateAsync();
        AddWork(id, status);

        Assert.Equal(ServiceError.Conflict, (await _service.DeleteAsync(id, Owner)).Error);
        Assert.Equal(ServiceError.Conflict, (await _courses.DeleteAsync(_course.Id, Owner)).Error);
        Assert.True((await _courses.GetOwnContentAsync(_course.Id, Owner)).Value!.HasAttempts);
        Assert.Single(_context.AssignmentSubmissions);
    }

    [Fact]
    public async Task DeletingTheCourse_TakesItsAssignments_WithTheirFiles()
    {
        var id = await CreateAsync();
        await _service.AddFileAsync(id, Pdf(), Owner);
        AddWork(id, SubmissionStatus.Draft);
        Assert.Equal(new CourseOwnContent(0, 0, false, 1), (await _courses.GetOwnContentAsync(_course.Id, Owner)).Value);

        Assert.True((await _courses.DeleteAsync(_course.Id, Owner)).Succeeded);

        Assert.Empty(_context.Assignments);
        Assert.Empty(_context.AssignmentSubmissions);
        Assert.Empty(_storage.Files);
    }

    [Fact]
    public async Task AnAssignment_IsNotLostWithItsItemOrTopic_ButMovesToAnotherTopic()
    {
        await CreateAsync();
        var item = _context.CourseItems.Single();
        var other = (await _courses.AddTopicAsync(_course.Id, new CourseTopicInput("Друга", null), Owner)).Value;
        await _service.CreateAsync(other, Input("Друго"), Owner);

        Assert.Equal(ServiceError.Conflict, (await _courses.RemoveItemAsync(item.Id, Owner)).Error);
        Assert.Equal(ServiceError.Conflict, (await _courses.DeleteTopicAsync(_topic.Id, Owner)).Error);
        Assert.True((await _courses.MoveItemToTopicAsync(item.Id, other, Owner)).Succeeded);
        Assert.True((await _courses.DeleteTopicAsync(_topic.Id, Owner)).Succeeded);
        Assert.Equal(2, _context.Assignments.Count());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, 1)]
    [InlineData(1500, 2)]
    public async Task Lateness_IsRoundedUp_AndOnTheMinuteIsOnTime(int lateMilliseconds, int? expected)
    {
        var due = DateTime.UtcNow.AddDays(1);
        var id = await CreateAsync();
        AddWork(id, SubmissionStatus.Submitted, submittedOn: due.AddMilliseconds(lateMilliseconds));

        await _service.UpdateAsync(id, Input() with { DueOn = due }, Owner);

        Assert.Equal(expected, _context.AssignmentSubmissions.AsNoTracking().Single().LateBySeconds);
    }
}
