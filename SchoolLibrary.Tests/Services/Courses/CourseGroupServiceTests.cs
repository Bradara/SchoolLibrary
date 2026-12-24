using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>The teachers' work with the groups of a course; who sees what is in <see cref="CourseGroupTests"/>.</summary>
public class CourseGroupServiceTests
{
    private static readonly ResourceViewer Owner = TestViewers.Teacher("owner");

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseGroupService _service;
    private readonly CourseGroup _a = new() { Name = "Първа" };
    private readonly CourseGroup _b = new() { Name = "Втора" };
    private readonly CourseGroup _foreign = new() { Name = "Чужда" };
    private readonly CourseTopic _topic = new() { Title = "Тема", Order = 1 };
    private readonly CourseItem _item = new() { Order = 1, Quiz = new Quiz { Title = "Упр", CreatedOn = DateTime.UtcNow } };
    private readonly Course _course = new() { Title = "Курс", OwnerId = "owner", CreatedOn = DateTime.UtcNow };

    public CourseGroupServiceTests()
    {
        _service = new CourseGroupService(_context);
        _topic.Items.Add(_item);
        _course.Topics.Add(_topic);
        _course.Groups = new List<CourseGroup> { _a, _b };
        CourseMember Member(string id, CourseRole role, CourseMemberStatus status = CourseMemberStatus.Active, CourseGroup? group = null) =>
            new() { UserId = id, Role = role, Status = status, Group = group, JoinedOn = DateTime.UtcNow };
        _course.Members = new List<CourseMember>
        {
            Member("co", CourseRole.Teacher), Member("s1", CourseRole.Student, group: _a), Member("s2", CourseRole.Student),
            Member("p", CourseRole.Student, CourseMemberStatus.Pending)
        };
        _context.AddRange(_course, new Course { Title = "Друг", OwnerId = "owner", CreatedOn = DateTime.UtcNow, Groups = { _foreign } });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    private async Task<ServiceError[]> EveryCallAsync(ResourceViewer viewer) =>
    [
        (await _service.AddAsync(_course.Id, "Нова", viewer)).Error,
        (await _service.RenameAsync(_b.Id, "Друго име", viewer)).Error,
        (await _service.SetStudentsAsync(_course.Id, new Dictionary<string, int?> { ["s2"] = _a.Id }, viewer)).Error,
        (await _service.SetTopicGroupsAsync(_topic.Id, [], viewer)).Error,
        (await _service.SetItemGroupsAsync(_item.Id, [], viewer)).Error,
        (await _service.DeleteAsync(_b.Id, viewer)).Error
    ];

    [Fact]
    public async Task OnlyTheCoursesTeachers_ChangeTheGroups()
    {
        Assert.All(await EveryCallAsync(TestViewers.Teacher("stranger")), e => Assert.Equal(ServiceError.NotFound, e));
        Assert.All(await EveryCallAsync(TestViewers.Student("s1")), e => Assert.Equal(ServiceError.Forbidden, e));
        Assert.All(await EveryCallAsync(TestViewers.Administrator()), e => Assert.Equal(ServiceError.Forbidden, e));
        Assert.All(await EveryCallAsync(TestViewers.Teacher("co")), e => Assert.Equal(ServiceError.None, e));
    }

    [Fact]
    public async Task AnArchivedCourse_KeepsItsGroups()
    {
        (await _context.Courses.FindAsync(_course.Id))!.ArchivedOn = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        Assert.All(await EveryCallAsync(Owner), e => Assert.Equal(ServiceError.Conflict, e));
    }

    [Theory]
    [InlineData("  Трета \n група ", ServiceError.None, "Трета група")]
    [InlineData("ПЪРВА", ServiceError.Conflict, null)]
    [InlineData("  ", ServiceError.Invalid, null)]
    [InlineData(null, ServiceError.Invalid, null)]
    [InlineData("Чужда", ServiceError.None, "Чужда")]
    public async Task Add_NeedsANameThatIsNewInTheCourse(string? name, ServiceError error, string? saved)
    {
        var result = await _service.AddAsync(_course.Id, name, Owner);

        Assert.Equal(error, result.Error);
        Assert.Equal(saved, (await _context.CourseGroups.FindAsync(result.Value))?.Name);
    }

    [Fact]
    public async Task Add_HasLimits()
    {
        Assert.Equal(ServiceError.Invalid, (await _service.AddAsync(_course.Id, new string('я', CourseGroup.MaxNameLength + 1), Owner)).Error);
        for (var i = 2; i < CourseGroupService.MaxGroups; i++)
        {
            Assert.True((await _service.AddAsync(_course.Id, "Група " + i, Owner)).Succeeded);
        }

        Assert.Equal(ServiceError.Invalid, (await _service.AddAsync(_course.Id, "Още една", Owner)).Error);
    }

    [Fact]
    public async Task Rename_MayChangeOnlyTheCase_ButNotTakeAnothersName()
    {
        Assert.True((await _service.RenameAsync(_a.Id, "ПЪРВА", Owner)).Succeeded);
        Assert.Equal(ServiceError.Conflict, (await _service.RenameAsync(_a.Id, "втора", Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.RenameAsync(999, "x", Owner)).Error);

        Assert.Equal("ПЪРВА", (await _context.CourseGroups.AsNoTracking().SingleAsync(g => g.Id == _a.Id)).Name);
    }

    [Fact]
    public async Task Delete_IsRefusedWhileSomethingIsOnlyForTheGroup_ThenLeavesTheStudentsWithoutOne()
    {
        await _service.SetTopicGroupsAsync(_topic.Id, [_a.Id], Owner);
        await _service.SetItemGroupsAsync(_item.Id, [_a.Id, _b.Id], Owner);

        var refused = await _service.DeleteAsync(_a.Id, Owner);
        Assert.Equal(ServiceError.Conflict, refused.Error);
        Assert.Contains("1 тема и 1 елемент", refused.Message);

        await _service.SetTopicGroupsAsync(_topic.Id, [], Owner);
        await _service.SetItemGroupsAsync(_item.Id, [_b.Id], Owner);
        Assert.True((await _service.DeleteAsync(_a.Id, Owner)).Succeeded);

        _context.ChangeTracker.Clear();
        Assert.Null((await _context.CourseMembers.SingleAsync(m => m.UserId == "s1")).GroupId);
        Assert.Equal(_b.Id, Assert.Single((await _context.CourseItems.SingleAsync(i => i.Id == _item.Id)).Groups).Id);
    }

    [Fact]
    public async Task SetStudents_MovesOnlyStudents_AndCountsTheChanges()
    {
        var result = await _service.SetStudentsAsync(_course.Id, new Dictionary<string, int?>
        {
            ["s1"] = _a.Id, ["s2"] = _b.Id, ["p"] = _b.Id, ["co"] = _a.Id, ["unknown"] = _a.Id
        }, Owner);

        Assert.Equal(2, result.Value);
        _context.ChangeTracker.Clear();
        var groups = await _context.CourseMembers.ToDictionaryAsync(m => m.UserId, m => m.GroupId);
        Assert.Equal((_a.Id, _b.Id, _b.Id, null), (groups["s1"], groups["s2"], groups["p"], groups["co"]));
        Assert.Equal(1, (await _service.SetStudentsAsync(_course.Id, new Dictionary<string, int?> { ["s1"] = null }, Owner)).Value);
    }

    [Fact]
    public async Task AGroupOfAnotherCourse_IsRefused_AndNothingChanges()
    {
        await _service.SetTopicGroupsAsync(_topic.Id, [_a.Id], Owner);

        Assert.Equal(ServiceError.Invalid, (await _service.SetTopicGroupsAsync(_topic.Id, [_b.Id, _foreign.Id], Owner)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.SetItemGroupsAsync(_item.Id, [_foreign.Id], Owner)).Error);
        Assert.Equal(ServiceError.Invalid,
            (await _service.SetStudentsAsync(_course.Id, new Dictionary<string, int?> { ["s2"] = _foreign.Id }, Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.SetTopicGroupsAsync(999, [], Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.SetItemGroupsAsync(999, [], Owner)).Error);

        _context.ChangeTracker.Clear();
        Assert.Equal(_a.Id, Assert.Single((await _context.CourseTopics.SingleAsync(t => t.Id == _topic.Id)).Groups).Id);
        Assert.Empty((await _context.CourseItems.SingleAsync(i => i.Id == _item.Id)).Groups);
    }

    [Fact]
    public async Task TheMembersPage_ShowsTheGroupsAndWhoIsInThem()
    {
        _context.Users.AddRange(new[] { "co", "s1", "s2", "p" }.Select(id => new ApplicationUser { Id = id, UserName = id, FirstName = id, LastName = "Т" }));
        await _context.SaveChangesAsync();

        var members = (await new CourseMembershipService(_context).GetMembersAsync(_course.Id, Owner)).Value!;

        Assert.Equal(new[] { ("Втора", 0), ("Първа", 1) }, members.Groups.Select(g => (g.Name, g.Students)));
        Assert.Equal(new int?[] { _a.Id, null }, members.Students.Select(s => s.GroupId));
    }
}
