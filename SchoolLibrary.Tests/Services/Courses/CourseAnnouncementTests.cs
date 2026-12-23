using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

/// <summary>The announcements topic every course starts with, its announcements, and teachers who are also administrators.</summary>
public class CourseAnnouncementTests
{
    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseService _courses;
    private readonly CourseAnnouncementService _announcements;

    public CourseAnnouncementTests()
    {
        _courses = new CourseService(_context);
        _announcements = new CourseAnnouncementService(_context);
        _context.Users.Add(new ApplicationUser { Id = "owner", UserName = "o", FirstName = "Мария", LastName = "Петрова" });
        _context.SaveChanges();
    }

    private static ResourceViewer Owner => TestViewers.Teacher("owner");
    private static ResourceViewer Student => TestViewers.Student("student");

    private static ResourceViewer TeacherAdmin(string id) => TestViewers.Teacher(id) with { IsAdministrator = true };

    private async Task<int> CourseAsync(ResourceViewer? owner = null)
    {
        var id = (await _courses.CreateAsync(new CourseInput("Курс", null, CourseAccess.Private, null), owner ?? Owner)).Value;
        _context.CourseMembers.Add(new CourseMember { CourseId = id, UserId = "student", Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        await _context.SaveChangesAsync();
        return id;
    }

    private async Task<CourseTopicView[]> TopicsAsync(int id, ResourceViewer? viewer = null) =>
        (await _courses.GetAsync(id, viewer ?? Owner))!.Topics.ToArray();

    private Task<ServiceResult<int>> AddTopicAsync(int id, string title) =>
        _courses.AddTopicAsync(id, new CourseTopicInput(title, null), Owner);

    // ---------- The topic ----------

    [Fact]
    public async Task ANewCourse_StartsWithTheAnnouncementsTopic_AndTheOthersCountFromOne()
    {
        var id = await CourseAsync();
        await AddTopicAsync(id, "Дроби");

        var topics = await TopicsAsync(id);

        Assert.True(topics[0].IsAnnouncements);
        Assert.Equal("Обявления", topics[0].NumberedTitle);
        Assert.Equal("Обявления", topics[0].FullTitle);
        Assert.Equal("1. Дроби", topics[1].NumberedTitle);
        Assert.Equal("Тема 1: Дроби", topics[1].FullTitle);
    }

    [Fact]
    public async Task TheAnnouncementsTopic_CannotBeMovedOrDeleted_ButCanBeRenamedAndHidden()
    {
        var id = await CourseAsync();
        await AddTopicAsync(id, "Дроби");
        var topicId = (await TopicsAsync(id))[0].Id;

        Assert.Equal(ServiceError.Conflict, (await _courses.MoveTopicAsync(topicId, 1, Owner)).Error);
        Assert.Equal(ServiceError.Conflict, (await _courses.DeleteTopicAsync(topicId, Owner)).Error);
        Assert.True((await _courses.UpdateTopicAsync(topicId, new CourseTopicInput("Новини", null), Owner)).Succeeded);
        Assert.True((await _courses.SetTopicHiddenAsync(topicId, true, Owner)).Succeeded);

        Assert.Equal(new[] { "Новини", "1. Дроби" }, (await TopicsAsync(id)).Select(t => t.NumberedTitle));
        Assert.Equal(new[] { "1. Дроби" }, (await TopicsAsync(id, Student)).Select(t => t.NumberedTitle));
    }

    [Fact]
    public async Task ATopic_DoesNotGoAboveTheAnnouncements()
    {
        var id = await CourseAsync();
        var first = (await AddTopicAsync(id, "А")).Value;
        var second = (await AddTopicAsync(id, "Б")).Value;

        Assert.True((await _courses.MoveTopicAsync(first, -1, Owner)).Succeeded);
        Assert.Equal(new[] { "Обявления", "1. А", "2. Б" }, (await TopicsAsync(id)).Select(t => t.NumberedTitle));

        await _courses.MoveTopicAsync(second, -1, Owner);
        await _courses.DeleteTopicAsync(first, Owner);
        Assert.Equal(new[] { "Обявления", "1. Б" }, (await TopicsAsync(id)).Select(t => t.NumberedTitle));
    }

    // ---------- The announcements ----------

    [Fact]
    public async Task Announcements_ShowNewestFirst_WithTheAuthor_ToTheStudents()
    {
        var id = await CourseAsync();
        await _announcements.AddAsync(id, " Първо\r\nред 2 ", Owner);
        await _announcements.AddAsync(id, "Второ", Owner);

        var seen = await _announcements.GetForAsync((await _courses.GetAsync(id, Student))!);

        Assert.Equal(new[] { "Второ", "Първо\nред 2" }, seen.Select(a => a.Text));
        Assert.All(seen, a => Assert.Equal("Мария Петрова", a.AuthorName));
    }

    [Fact]
    public async Task Announcements_OfAHiddenTopic_AreOnlyForTheTeachers()
    {
        var id = await CourseAsync();
        await _announcements.AddAsync(id, "Чернова", Owner);
        await _courses.SetTopicHiddenAsync((await TopicsAsync(id))[0].Id, true, Owner);

        Assert.Empty(await _announcements.GetForAsync((await _courses.GetAsync(id, Student))!));
        Assert.Single(await _announcements.GetForAsync((await _courses.GetAsync(id, Owner))!));
    }

    [Fact]
    public async Task Add_ChecksTheText()
    {
        var id = await CourseAsync();

        Assert.Equal(ServiceError.Invalid, (await _announcements.AddAsync(id, "  ", Owner)).Error);
        Assert.Equal(ServiceError.Invalid, (await _announcements.AddAsync(id, null, Owner)).Error);
        Assert.Equal(ServiceError.Invalid, (await _announcements.AddAsync(id, new string('я', 4001), Owner)).Error);
        Assert.True((await _announcements.AddAsync(id, new string('я', 4000), Owner)).Succeeded);
    }

    [Fact]
    public async Task Add_StopsAtTheLimit()
    {
        var id = await CourseAsync();
        _context.CourseAnnouncements.AddRange(Enumerable.Range(0, CourseAnnouncement.MaxPerCourse)
            .Select(n => new CourseAnnouncement { CourseId = id, Text = "x", CreatedOn = DateTime.UtcNow }));
        await _context.SaveChangesAsync();

        Assert.Equal(ServiceError.Invalid, (await _announcements.AddAsync(id, "Още едно", Owner)).Error);
    }

    [Fact]
    public async Task Update_MarksTheChange_OnlyWhenTheTextDiffers_AndDeleteRemovesIt()
    {
        var id = await CourseAsync();
        var announcement = (await _announcements.AddAsync(id, "Текст", Owner)).Value;

        await _announcements.UpdateAsync(announcement, "Текст ", Owner);
        Assert.Null((await _context.CourseAnnouncements.SingleAsync()).EditedOn);
        Assert.Equal(ServiceError.Invalid, (await _announcements.UpdateAsync(announcement, "", Owner)).Error);
        await _announcements.UpdateAsync(announcement, "Нов", Owner);
        Assert.NotNull((await _context.CourseAnnouncements.SingleAsync()).EditedOn);

        Assert.True((await _announcements.DeleteAsync(announcement, Owner)).Succeeded);
        Assert.Empty(_context.CourseAnnouncements);
    }

    [Fact]
    public async Task OnlyTheCoursesTeachers_Write_AndAnOutsiderDoesNotLearnOfTheCourse()
    {
        var id = await CourseAsync();
        var announcement = (await _announcements.AddAsync(id, "Текст", Owner)).Value;

        foreach (var (viewer, error) in new[]
        {
            (Student, ServiceError.Forbidden),
            (TestViewers.Administrator(), ServiceError.Forbidden),
            (TestViewers.Teacher("stranger"), ServiceError.NotFound)
        })
        {
            Assert.Equal(error, (await _announcements.AddAsync(id, "Х", viewer)).Error);
            Assert.Equal(error, (await _announcements.UpdateAsync(announcement, "Х", viewer)).Error);
            Assert.Equal(error, (await _announcements.DeleteAsync(announcement, viewer)).Error);
        }

        Assert.Equal(ServiceError.NotFound, (await _announcements.AddAsync(999, "Х", Owner)).Error);
        Assert.Equal(ServiceError.NotFound, (await _announcements.DeleteAsync(999, Owner)).Error);
    }

    [Fact]
    public async Task AnArchivedCourse_TakesNoAnnouncements()
    {
        var id = await CourseAsync();
        await _courses.SetArchivedAsync(id, true, Owner);

        Assert.Equal(ServiceError.Conflict, (await _announcements.AddAsync(id, "Х", Owner)).Error);
    }

    // ---------- A teacher who is also an administrator ----------

    [Fact]
    public async Task AnAdministratorWhoTeaches_EditsTheCourseTheyCreated()
    {
        var both = TeacherAdmin("owner");
        var id = await CourseAsync(both);

        var view = (await _courses.GetAsync(id, both))!;

        Assert.Equal(CourseViewerRole.Owner, view.Role);
        Assert.True(view.CanEditContent && view.CanEditSettings && view.CanManage);
        Assert.True((await _courses.AddTopicAsync(id, new CourseTopicInput("Дроби", null), both)).Succeeded);
        Assert.True((await _announcements.AddAsync(id, "Здравейте", both)).Succeeded);
    }

    [Fact]
    public async Task AnAdministratorAddedAsATeacher_EditsTheContent_AndKeepsTheAdministratorsRights()
    {
        var id = await CourseAsync();
        var both = TeacherAdmin("both");
        Assert.False((await _courses.GetAsync(id, both))!.CanEditContent);

        _context.CourseMembers.Add(new CourseMember { CourseId = id, UserId = "both", Role = CourseRole.Teacher, JoinedOn = DateTime.UtcNow });
        await _context.SaveChangesAsync();
        var view = (await _courses.GetAsync(id, both))!;

        Assert.Equal(CourseViewerRole.TeacherAdministrator, view.Role);
        Assert.True(view.CanEditContent && view.CanManage && view.CanLeave && view.SeesMembers);
        Assert.False(view.CanEditSettings);
        Assert.True((await _courses.DeleteAsync(id, both)).Succeeded);
    }
}
