using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Assignments;

public class ReviewServiceTests
{
    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly ReviewService _service;
    private readonly Course _course;
    private readonly Assignment _assignment;

    public ReviewServiceTests()
    {
        _service = new ReviewService(_context);
        _course = new Course { Title = "Курс", OwnerId = "owner", CreatedOn = DateTime.UtcNow, Access = CourseAccess.Public };
        _assignment = new Assignment { Course = _course, Title = "Домашно", MaxPoints = 10, IsOpen = true, CreatedOn = DateTime.UtcNow };
        _context.Assignments.Add(_assignment);
        foreach (var (id, first, role, status) in new[]
        {
            ("co", "Учител", CourseRole.Teacher, CourseMemberStatus.Active),
            ("v", "Вяра", CourseRole.Student, CourseMemberStatus.Active),
            ("a", "Ана", CourseRole.Student, CourseMemberStatus.Active),
            ("b", "Борис", CourseRole.Student, CourseMemberStatus.Active),
            ("p", "Чакащ", CourseRole.Student, CourseMemberStatus.Pending)
        })
        {
            _context.Users.Add(new ApplicationUser { Id = id, FirstName = first, LastName = "Т", UserName = id });
            _course.Members.Add(new CourseMember { UserId = id, Role = role, Status = status, JoinedOn = DateTime.UtcNow });
        }

        _context.SaveChanges();
    }

    private static ResourceViewer Owner => TestViewers.Teacher("owner");
    private int Id => _assignment.Id;

    private AssignmentSubmission Work(string userId, SubmissionStatus status = SubmissionStatus.Submitted, int number = 1)
    {
        var work = new AssignmentSubmission
        {
            AssignmentId = Id, UserId = userId, Number = number, Status = status, Text = "Решение", SavedOn = DateTime.UtcNow,
            SubmittedOn = status == SubmissionStatus.Draft ? null : DateTime.UtcNow,
            Points = status == SubmissionStatus.Graded ? 4 : null
        };
        _context.AssignmentSubmissions.Add(work);
        _context.SaveChanges();
        return work;
    }

    private AssignmentSubmission Stored(int id) => _context.AssignmentSubmissions.AsNoTracking().Single(s => s.Id == id);

    [Fact]
    public async Task Students_AreByName_WithTheirLastWork_AndThoseWhoLeft()
    {
        Work("a", SubmissionStatus.Returned);
        var second = Work("a", number: 2);
        Work("b", SubmissionStatus.Draft);
        _context.Users.Add(new ApplicationUser { Id = "left", FirstName = "Яна", LastName = "Т", UserName = "left" });
        Work("left");

        var rows = (await _service.GetStudentsAsync(Id, Owner)).Value!;

        Assert.Equal(["Ана Т", "Борис Т", "Вяра Т", "Яна Т"], rows.Select(r => r.StudentName));
        Assert.Equal((second.Id, 2), (rows[0].Last!.Id, rows[0].Last!.Number));
        Assert.Null(rows[1].Last);
        Assert.Equal([true, true, true, false], rows.Select(r => r.IsMember));
    }

    [Fact]
    public async Task OnlyTeachersAndAdministratorsRead_AndOnlyTeachersReview()
    {
        var work = Work("a");
        foreach (var stranger in new[] { TestViewers.Student("a"), TestViewers.Student("v"), TestViewers.Teacher("other"), TestViewers.Parent("x") })
        {
            Assert.Equal(ServiceError.NotFound, (await _service.GetStudentsAsync(Id, stranger)).Error);
            Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(Id, "a", stranger)).Error);
            Assert.Equal(ServiceError.NotFound, (await _service.GradeAsync(Id, "a", work.Id, 5, null, stranger)).Error);
            Assert.Equal(ServiceError.NotFound, (await _service.ReturnAsync(Id, "a", work.Id, "Виж", stranger)).Error);
        }

        var admin = TestViewers.Administrator("adm");
        Assert.False((await _service.GetAsync(Id, "a", admin)).Value!.CanReview);
        Assert.Equal(ServiceError.Forbidden, (await _service.GradeAsync(Id, "a", work.Id, 5, null, admin)).Error);
        Assert.True((await _service.GradeAsync(Id, "a", work.Id, 5, null, TestViewers.Teacher("co"))).Succeeded);
    }

    [Fact]
    public async Task AnArchivedCourse_IsOnlyRead()
    {
        var work = Work("a");
        _course.ArchivedOn = DateTime.UtcNow;
        _context.SaveChanges();

        Assert.False((await _service.GetAsync(Id, "a", Owner)).Value!.CanReview);
        Assert.Equal(ServiceError.Conflict, (await _service.GradeAsync(Id, "a", work.Id, 5, null, Owner)).Error);
    }

    [Fact]
    public async Task Get_HasNoDrafts_AndIsNotFoundWithoutWork()
    {
        Work("a", SubmissionStatus.Returned);
        Work("a", SubmissionStatus.Draft, 2);
        Work("b", SubmissionStatus.Draft);

        var view = (await _service.GetAsync(Id, "a", Owner)).Value!;
        Assert.Equal(("Ана Т", 1, 0), (view.StudentName, view.Work.Count, view.Waiting));
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(Id, "b", Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(Id, "никой", Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetAsync(999, "a", Owner)).Error);
    }

    [Fact]
    public async Task Next_GoesDownTheList_AndThenFromItsBeginning()
    {
        Work("a");
        Work("b", SubmissionStatus.Graded);
        Work("v");

        var first = (await _service.GetAsync(Id, "a", Owner)).Value!;
        Assert.Equal(("v", 2), (first.NextWaitingUserId, first.Waiting));
        Assert.Equal("v", (await _service.GetAsync(Id, "b", Owner)).Value!.NextWaitingUserId);
        var last = (await _service.GetAsync(Id, "v", Owner)).Value!;
        Assert.Equal("a", last.NextWaitingUserId);

        await _service.GradeAsync(Id, "a", first.Last.Id, 1, null, Owner);
        Assert.Null((await _service.GetAsync(Id, "v", Owner)).Value!.NextWaitingUserId);
    }

    [Fact]
    public async Task Grade_SavesPointsAndComment_AndCanBeChanged()
    {
        var work = Work("a");

        Assert.True((await _service.GradeAsync(Id, "a", work.Id, 7.505m, "  Добре\r\nно виж 2  ", Owner)).Succeeded);
        var graded = Stored(work.Id);
        Assert.Equal((SubmissionStatus.Graded, 7.51m, "Добре\nно виж 2", "owner"), (graded.Status, graded.Points, graded.Comment, graded.ReviewedById));
        Assert.NotNull(graded.ReviewedOn);

        Assert.True((await _service.GradeAsync(Id, "a", work.Id, 0, " ", Owner)).Succeeded);
        Assert.Equal((0m, null), (Stored(work.Id).Points, Stored(work.Id).Comment));
    }

    [Theory]
    [InlineData(null, "Въведете")]
    [InlineData(-0.5, "от 0 до 10")]
    [InlineData(10.01, "от 0 до 10")]
    public async Task Grade_RefusesWrongPoints(double? points, string message)
    {
        var work = Work("a");

        var result = await _service.GradeAsync(Id, "a", work.Id, (decimal?)points, null, Owner);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains(message, result.Message);
        Assert.Equal(SubmissionStatus.Submitted, Stored(work.Id).Status);
    }

    [Fact]
    public async Task Return_NeedsAComment_AndTakesThePointsBack()
    {
        var work = Work("a", SubmissionStatus.Graded);

        Assert.Equal(ServiceError.Invalid, (await _service.ReturnAsync(Id, "a", work.Id, "  ", Owner)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.ReturnAsync(Id, "a", work.Id, new string('а', 2001), Owner)).Error);
        Assert.Equal(4, Stored(work.Id).Points);

        Assert.True((await _service.ReturnAsync(Id, "a", work.Id, "Провери знака", Owner)).Succeeded);
        Assert.Equal((SubmissionStatus.Returned, null, "Провери знака"), (Stored(work.Id).Status, Stored(work.Id).Points, Stored(work.Id).Comment));
        // Returned by mistake: points can still be given
        Assert.True((await _service.GradeAsync(Id, "a", work.Id, 6, null, Owner)).Succeeded);
    }

    [Fact]
    public async Task WorkReplacedMeanwhile_IsNotReviewed()
    {
        var old = Work("a", SubmissionStatus.Returned);
        var current = Work("a", number: 2);

        Assert.Equal(ServiceError.Conflict, (await _service.GradeAsync(Id, "a", old.Id, 5, null, Owner)).Error);
        Assert.Equal(ServiceError.Conflict, (await _service.ReturnAsync(Id, "a", old.Id, "Виж", Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GradeAsync(Id, "b", current.Id, 5, null, Owner)).Error);
        Assert.Equal(SubmissionStatus.Submitted, Stored(current.Id).Status);
    }

    [Fact]
    public async Task Waiting_IsCountedByAssignment()
    {
        Work("a");
        Work("b", SubmissionStatus.Returned);
        Work("b", number: 2);
        Work("v", SubmissionStatus.Graded);

        Assert.Equal(2, (await _service.GetWaitingAsync([Id, 999]))[Id]);
        Assert.Empty(await _service.GetWaitingAsync([999]));
        Assert.Empty(await _service.GetWaitingAsync([]));
    }
}
