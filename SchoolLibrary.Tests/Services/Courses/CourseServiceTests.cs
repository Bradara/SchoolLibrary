using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

public class CourseServiceTests
{
    private const string Owner = "owner";
    private const string CoTeacher = "co-teacher";
    private const string Student = "student";
    private const string Stranger = "stranger";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseService _service;
    private readonly License _license = new() { Name = "CC BY 4.0" };
    private readonly Category _math = new() { Name = "Математика" };
    private readonly GradeLevel _fifth = new() { Number = 5 };

    public CourseServiceTests()
    {
        _service = new CourseService(_context);
        _context.Licenses.Add(_license);
        _context.Categories.Add(_math);
        _context.GradeLevels.Add(_fifth);
        _context.SaveChanges();
    }

    private static ResourceViewer OwnerViewer => TestViewers.Teacher(Owner);
    private static ResourceViewer CoTeacherViewer => TestViewers.Teacher(CoTeacher);
    private static ResourceViewer StudentViewer => TestViewers.Student(Student);
    private static ResourceViewer StrangerViewer => TestViewers.Teacher(Stranger);

    private CourseInput Input(string title = "Програмиране 9. клас", CourseAccess access = CourseAccess.Private, int? license = null) =>
        new(title, "Описание", access, license);

    private Course AddCourse(CourseAccess access = CourseAccess.Private, bool archived = false)
    {
        var course = new Course
        {
            Title = "Курс",
            Access = access,
            OwnerId = Owner,
            LicenseId = access == CourseAccess.Private ? null : _license.Id,
            CreatedOn = DateTime.UtcNow,
            ArchivedOn = archived ? DateTime.UtcNow : null
        };
        course.Members.Add(new CourseMember { UserId = CoTeacher, Role = CourseRole.Teacher, JoinedOn = DateTime.UtcNow });
        course.Members.Add(new CourseMember { UserId = Student, Role = CourseRole.Student, JoinedOn = DateTime.UtcNow });
        _context.Courses.Add(course);
        _context.SaveChanges();
        return course;
    }

    private CourseTopic AddTopic(Course course, string title, bool hidden = false)
    {
        var order = _context.CourseTopics.Count(t => t.CourseId == course.Id) + 1;
        var topic = new CourseTopic { CourseId = course.Id, Title = title, Order = order, IsHidden = hidden };
        _context.CourseTopics.Add(topic);
        _context.SaveChanges();
        return topic;
    }

    private Resource AddResource(string title, ResourceAudience audience = ResourceAudience.Everyone, int? courseId = null, string? owner = Owner)
    {
        var resource = new Resource
        {
            Title = title,
            Author = "Автор",
            Url = "https://example.com/" + Guid.NewGuid(),
            Kind = ResourceKind.External,
            Audience = audience,
            OwnerId = owner,
            CourseId = courseId,
            CreatedOn = DateTime.UtcNow
        };
        _context.Resources.Add(resource);
        _context.SaveChanges();
        return resource;
    }

    private Quiz AddQuiz(string title, string owner = Owner, bool published = true, int? courseId = null)
    {
        var quiz = new Quiz { Title = title, OwnerId = owner, IsPublished = published, Mode = QuizMode.Practice, CourseId = courseId, CreatedOn = DateTime.UtcNow };
        _context.Quizzes.Add(quiz);
        _context.SaveChanges();
        return quiz;
    }

    private ExamAssignment AddExam(string title, string owner = Owner)
    {
        var exam = new ExamAssignment
        {
            Quiz = AddQuiz(title, owner),
            SchoolClass = new SchoolClass { Name = "9А " + Guid.NewGuid().ToString("N")[..4], OwnerId = owner, CreatedOn = DateTime.UtcNow },
            Code = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
            IsOpen = true,
            CreatedOn = DateTime.UtcNow
        };
        _context.ExamAssignments.Add(exam);
        _context.SaveChanges();
        return exam;
    }

    private CourseItem AddItem(CourseTopic topic, Resource? resource = null, Quiz? quiz = null, ExamAssignment? exam = null, bool hidden = false)
    {
        var order = _context.CourseItems.Count(i => i.TopicId == topic.Id) + 1;
        var item = new CourseItem { TopicId = topic.Id, Order = order, ResourceId = resource?.Id, QuizId = quiz?.Id, ExamAssignmentId = exam?.Id, IsHidden = hidden };
        _context.CourseItems.Add(item);
        _context.SaveChanges();
        return item;
    }

    private string[] TopicTitles(Course course) =>
        _context.CourseTopics.AsNoTracking().Where(t => t.CourseId == course.Id).OrderBy(t => t.Order).Select(t => t.Title).ToArray();

    private int[] ItemOrders(CourseTopic topic) =>
        _context.CourseItems.AsNoTracking().Where(i => i.TopicId == topic.Id).OrderBy(i => i.Order).Select(i => i.Order).ToArray();

    // ---------- Creating and editing ----------

    [Fact]
    public async Task Create_ByATeacher_MakesThemTheOwner()
    {
        var result = await _service.CreateAsync(
            new CourseInput("  Програмиране \n 9. клас ", "Ред 1\r\nРед 2  ", CourseAccess.Public, _license.Id, new[] { _math.Id }, new[] { _fifth.Id }),
            OwnerViewer);

        Assert.True(result.Succeeded);
        var course = await _context.Courses.Include(c => c.Categories).Include(c => c.GradeLevels).SingleAsync();
        Assert.Equal(result.Value, course.Id);
        Assert.Equal(Owner, course.OwnerId);
        Assert.Equal("Програмиране 9. клас", course.Title);
        Assert.Equal("Ред 1\nРед 2", course.Description);
        Assert.Equal(CourseAccess.Public, course.Access);
        Assert.Equal(_math.Id, Assert.Single(course.Categories).Id);
        Assert.Equal(_fifth.Id, Assert.Single(course.GradeLevels).Id);
    }

    [Fact]
    public async Task Create_IsOnlyForTeachers()
    {
        var student = await _service.CreateAsync(Input(), StudentViewer);
        var admin = await _service.CreateAsync(Input(), TestViewers.Administrator());
        var guest = await _service.CreateAsync(Input(), ResourceViewer.Anonymous);

        Assert.All(new[] { student, admin, guest }, r => Assert.Equal(ServiceError.Forbidden, r.Error));
        Assert.Empty(_context.Courses);
    }

    [Theory]
    [InlineData("   ", "Въведете име на курса.")]
    [InlineData(null, "Името може да е до 200 знака.")]
    public async Task Create_ChecksTheTitle(string? title, string message)
    {
        var result = await _service.CreateAsync(Input(title ?? new string('я', 201)), OwnerViewer);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal(message, result.Message);
    }

    [Fact]
    public async Task Create_ChecksTheDescriptionAndTheAccess()
    {
        var longText = await _service.CreateAsync(Input() with { Description = new string('я', 4001) }, OwnerViewer);
        var unknownAccess = await _service.CreateAsync(Input() with { Access = (CourseAccess)7 }, OwnerViewer);

        Assert.Equal(ServiceError.Invalid, longText.Error);
        Assert.Equal(ServiceError.Invalid, unknownAccess.Error);
    }

    [Theory]
    [InlineData(CourseAccess.Open)]
    [InlineData(CourseAccess.Public)]
    public async Task Create_ASharedCourse_NeedsALicense(CourseAccess access)
    {
        var result = await _service.CreateAsync(Input(access: access), OwnerViewer);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Contains("лиценз", result.Message);
    }

    [Fact]
    public async Task Create_RefusesUnknownLicensesSubjectsAndGrades()
    {
        var license = await _service.CreateAsync(Input(license: 999), OwnerViewer);
        var subject = await _service.CreateAsync(Input() with { CategoryIds = new[] { 999 } }, OwnerViewer);
        var grade = await _service.CreateAsync(Input() with { GradeLevelIds = new[] { 999 } }, OwnerViewer);

        Assert.All(new[] { license, subject, grade }, r => Assert.Equal(ServiceError.Invalid, r.Error));
    }

    [Fact]
    public async Task Update_ByTheOwner_ChangesTheSettings_AndNullListsKeepTheTags()
    {
        var created = await _service.CreateAsync(Input() with { CategoryIds = new[] { _math.Id } }, OwnerViewer);

        var result = await _service.UpdateAsync(created.Value, Input("Ново име", CourseAccess.Open, _license.Id), OwnerViewer);

        Assert.True(result.Succeeded);
        var course = await _context.Courses.Include(c => c.Categories).AsNoTracking().SingleAsync();
        Assert.Equal("Ново име", course.Title);
        Assert.Equal(CourseAccess.Open, course.Access);
        Assert.Single(course.Categories);
    }

    [Fact]
    public async Task Update_ByACoTeacherOrAnAdministrator_IsForbidden()
    {
        var course = AddCourse();

        var coTeacher = await _service.UpdateAsync(course.Id, Input("Друго"), CoTeacherViewer);
        var admin = await _service.UpdateAsync(course.Id, Input("Друго"), TestViewers.Administrator());

        Assert.Equal(ServiceError.Forbidden, coTeacher.Error);
        Assert.Equal(ServiceError.Forbidden, admin.Error);
    }

    [Fact]
    public async Task Update_OfAPrivateCourse_ByAnOutsider_IsNotFound_SoTheCourseIsNotRevealed()
    {
        var course = AddCourse();

        var result = await _service.UpdateAsync(course.Id, Input("Друго"), StrangerViewer);

        Assert.Equal(ServiceError.NotFound, result.Error);
    }

    [Fact]
    public async Task Update_OfAnArchivedCourse_IsAConflict()
    {
        var course = AddCourse(archived: true);

        var result = await _service.UpdateAsync(course.Id, Input("Друго"), OwnerViewer);

        Assert.Equal(ServiceError.Conflict, result.Error);
    }

    [Fact]
    public async Task Archive_AndRestore_ByTheOwnerOrAnAdministrator()
    {
        var course = AddCourse();

        Assert.True((await _service.SetArchivedAsync(course.Id, true, OwnerViewer)).Succeeded);
        Assert.NotNull((await _context.Courses.AsNoTracking().SingleAsync()).ArchivedOn);
        Assert.True((await _service.SetArchivedAsync(course.Id, false, TestViewers.Administrator())).Succeeded);
        Assert.Null((await _context.Courses.AsNoTracking().SingleAsync()).ArchivedOn);
        Assert.Equal(ServiceError.Forbidden, (await _service.SetArchivedAsync(course.Id, true, CoTeacherViewer)).Error);
    }

    [Fact]
    public async Task HideByAdmin_IsOnlyForAdministrators()
    {
        var course = AddCourse(CourseAccess.Public);

        Assert.Equal(ServiceError.Forbidden, (await _service.SetHiddenByAdminAsync(course.Id, true, OwnerViewer)).Error);
        Assert.True((await _service.SetHiddenByAdminAsync(course.Id, true, TestViewers.Administrator())).Succeeded);
        Assert.Null(await _service.GetAsync(course.Id, StudentViewer));
        Assert.NotNull(await _service.GetAsync(course.Id, OwnerViewer));
        Assert.Equal(ServiceError.NotFound, (await _service.SetHiddenByAdminAsync(999, true, TestViewers.Administrator())).Error);
    }

    [Fact]
    public async Task Delete_RemovesTheCourseWithTopicsItemsAndMembers_ButNotTheLinkedResources()
    {
        var course = AddCourse();
        var resource = AddResource("Свободен");
        AddItem(AddTopic(course, "Тема"), resource);

        var result = await _service.DeleteAsync(course.Id, OwnerViewer);

        Assert.True(result.Succeeded);
        Assert.Empty(_context.Courses);
        Assert.Empty(_context.CourseTopics);
        Assert.Empty(_context.CourseItems);
        Assert.Empty(_context.CourseMembers);
        Assert.Single(_context.Resources);
    }

    [Fact]
    public async Task Delete_ByACoTeacher_IsForbidden()
    {
        var course = AddCourse();

        Assert.Equal(ServiceError.Forbidden, (await _service.DeleteAsync(course.Id, CoTeacherViewer)).Error);
    }

    // ---------- Reading ----------

    [Fact]
    public async Task Get_APrivateCourse_IsNullForOutsiders_EvenTeachers()
    {
        var course = AddCourse();

        Assert.Null(await _service.GetAsync(course.Id, StrangerViewer));
        Assert.Null(await _service.GetAsync(course.Id, ResourceViewer.Anonymous));
        Assert.Null(await _service.GetAsync(999, OwnerViewer));
    }

    [Fact]
    public async Task Get_AnOpenCourse_ShowsAVisitorOnlyTheDescription_AndOffersToJoin()
    {
        var course = AddCourse(CourseAccess.Open);
        AddItem(AddTopic(course, "Тема 1"), AddResource("Урок"));

        var view = await _service.GetAsync(course.Id, TestViewers.Student("visitor"));

        Assert.NotNull(view);
        Assert.Equal(CourseViewerRole.Visitor, view.Role);
        Assert.False(view.ContentVisible);
        Assert.Empty(view.Topics);
        Assert.True(view.CanJoin);
    }

    [Fact]
    public async Task Get_APublicCourse_LetsAGuestRead_ButNotSeeExams()
    {
        var course = AddCourse(CourseAccess.Public);
        var topic = AddTopic(course, "Тема 1");
        AddItem(topic, AddResource("Урок"));
        AddItem(topic, exam: AddExam("Контролно"));

        var view = await _service.GetAsync(course.Id, ResourceViewer.Anonymous);

        Assert.NotNull(view);
        Assert.True(view.ContentVisible);
        var item = Assert.Single(Assert.Single(view.Topics).Items);
        Assert.Equal("Урок", item.Title);
        Assert.False(view.CanJoin);
    }

    [Fact]
    public async Task Get_HidesHiddenTopicsAndItemsFromStudents_AndNumbersTheVisibleTopics()
    {
        var course = AddCourse();
        AddTopic(course, "Скрита", hidden: true);
        var visible = AddTopic(course, "Видима");
        AddItem(visible, AddResource("Видим"));
        AddItem(visible, AddResource("Скрит"), hidden: true);

        var student = (await _service.GetAsync(course.Id, StudentViewer))!;
        var teacher = (await _service.GetAsync(course.Id, CoTeacherViewer))!;

        var topic = Assert.Single(student.Topics);
        Assert.Equal(1, topic.Number);
        Assert.Equal("Видим", Assert.Single(topic.Items).Title);
        Assert.Equal(new[] { "Скрита", "Видима" }, teacher.Topics.Select(t => t.Title));
        Assert.True(teacher.Topics[0].IsHidden);
        Assert.Equal(2, teacher.Topics[1].Items.Count);
        Assert.True(teacher.Topics[1].Items[1].IsHidden);
        Assert.True(teacher.CanEditContent);
        Assert.False(teacher.CanEditSettings);
        Assert.False(student.CanEditContent);
    }

    [Fact]
    public async Task Get_ACatalogResourceStudentsCannotSee_IsLeftOutForThem_AndFlaggedForTheTeacher()
    {
        var course = AddCourse();
        var topic = AddTopic(course, "Тема");
        AddItem(topic, AddResource("За учители", ResourceAudience.Teachers));

        var student = (await _service.GetAsync(course.Id, StudentViewer))!;
        var teacher = (await _service.GetAsync(course.Id, OwnerViewer))!;

        Assert.Empty(Assert.Single(student.Topics).Items);
        var item = Assert.Single(Assert.Single(teacher.Topics).Items);
        Assert.True(item.NotForStudents);
        Assert.True(item.FromCatalog);
    }

    [Fact]
    public async Task Get_ACoursesOwnResource_IsShown_AndAnotherCoursesIsUnavailable()
    {
        var course = AddCourse();
        var other = AddCourse();
        var topic = AddTopic(course, "Тема");
        AddItem(topic, AddResource("Свой", courseId: course.Id));
        AddItem(topic, AddResource("Чужд курс", courseId: other.Id));

        var student = (await _service.GetAsync(course.Id, StudentViewer))!;
        var teacher = (await _service.GetAsync(course.Id, OwnerViewer))!;

        var own = Assert.Single(Assert.Single(student.Topics).Items);
        Assert.Equal("Свой", own.Title);
        Assert.False(own.FromCatalog);
        Assert.False(teacher.Topics[0].Items[1].IsAvailable);
        Assert.DoesNotContain(teacher.Topics[0].Items, i => i.Title == "Чужд курс");
    }

    [Fact]
    public async Task Get_AnUnpublishedQuiz_IsOnlyForTheTeachers()
    {
        var course = AddCourse();
        var topic = AddTopic(course, "Тема");
        AddItem(topic, quiz: AddQuiz("Чернова", published: false, courseId: course.Id));

        var student = (await _service.GetAsync(course.Id, StudentViewer))!;
        var teacher = (await _service.GetAsync(course.Id, OwnerViewer))!;

        Assert.Empty(student.Topics[0].Items);
        Assert.True(Assert.Single(teacher.Topics[0].Items).NotForStudents);
    }

    [Fact]
    public async Task Get_ExamsAreForMembers()
    {
        var course = AddCourse(CourseAccess.Public);
        AddItem(AddTopic(course, "Тема"), exam: AddExam("Контролно"));

        var student = (await _service.GetAsync(course.Id, StudentViewer))!;
        var visitor = (await _service.GetAsync(course.Id, TestViewers.Student("visitor")))!;

        Assert.Equal("Контролно", Assert.Single(student.Topics[0].Items).Title);
        Assert.Empty(visitor.Topics[0].Items);
    }

    [Fact]
    public async Task Get_AnAdministrator_SeesEverything_ButEditsNothing()
    {
        var course = AddCourse();
        AddTopic(course, "Скрита", hidden: true);

        var view = (await _service.GetAsync(course.Id, TestViewers.Administrator()))!;

        Assert.Single(view.Topics);
        Assert.False(view.CanEditContent);
        Assert.True(view.CanManage);
    }

    [Fact]
    public async Task Get_APendingStudent_SeesNothingOfAPrivateCourse()
    {
        var course = AddCourse();
        _context.CourseMembers.Add(new CourseMember { CourseId = course.Id, UserId = "waiting", Role = CourseRole.Student, Status = CourseMemberStatus.Pending });
        _context.SaveChanges();
        AddTopic(course, "Тема");

        var view = (await _service.GetAsync(course.Id, TestViewers.Student("waiting")))!;

        Assert.Equal(CourseViewerRole.Pending, view.Role);
        Assert.False(view.ContentVisible);
    }

    // ---------- Topics ----------

    [Fact]
    public async Task AddTopic_PutsItLast_AndACoTeacherMayDoIt()
    {
        var course = AddCourse();
        AddTopic(course, "Първа");

        var result = await _service.AddTopicAsync(course.Id, new CourseTopicInput(" Втора ", " Кратко\r\nописание "), CoTeacherViewer);

        Assert.True(result.Succeeded);
        var topic = await _context.CourseTopics.FindAsync(result.Value);
        Assert.Equal("Втора", topic!.Title);
        Assert.Equal("Кратко\nописание", topic.Summary);
        Assert.Equal(new[] { "Първа", "Втора" }, TopicTitles(course));
    }

    [Fact]
    public async Task AddTopic_ChecksTheRightsAndTheText()
    {
        var course = AddCourse();

        Assert.Equal(ServiceError.Forbidden, (await _service.AddTopicAsync(course.Id, new("Т", null), StudentViewer)).Error);
        Assert.Equal(ServiceError.Forbidden, (await _service.AddTopicAsync(course.Id, new("Т", null), TestViewers.Administrator())).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.AddTopicAsync(course.Id, new("Т", null), StrangerViewer)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.AddTopicAsync(course.Id, new(" ", null), OwnerViewer)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.AddTopicAsync(course.Id, new(new string('я', 201), null), OwnerViewer)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.AddTopicAsync(course.Id, new("Т", new string('я', 1001)), OwnerViewer)).Error);
        Assert.Empty(_context.CourseTopics);
    }

    [Fact]
    public async Task AddTopic_ToAnArchivedCourse_IsAConflict()
    {
        var course = AddCourse(archived: true);

        Assert.Equal(ServiceError.Conflict, (await _service.AddTopicAsync(course.Id, new("Т", null), OwnerViewer)).Error);
    }

    [Fact]
    public async Task AddTopic_StopsAtTheLimit()
    {
        var course = AddCourse();
        for (var n = 1; n <= CourseService.MaxTopics; n++)
        {
            _context.CourseTopics.Add(new CourseTopic { CourseId = course.Id, Title = "Т" + n, Order = n });
        }

        _context.SaveChanges();

        Assert.Equal(ServiceError.Invalid, (await _service.AddTopicAsync(course.Id, new("Още", null), OwnerViewer)).Error);
    }

    [Fact]
    public async Task UpdateTopic_RenamesIt()
    {
        var topic = AddTopic(AddCourse(), "Старо");

        Assert.True((await _service.UpdateTopicAsync(topic.Id, new("Ново", "Описание"), OwnerViewer)).Succeeded);
        Assert.Equal("Ново", (await _context.CourseTopics.AsNoTracking().SingleAsync()).Title);
        Assert.Equal(ServiceError.NotFound, (await _service.UpdateTopicAsync(999, new("Ново", null), OwnerViewer)).Error);
    }

    [Fact]
    public async Task MoveTopic_SwapsWithTheNeighbour_AndStopsAtTheEnds()
    {
        var course = AddCourse();
        var first = AddTopic(course, "1");
        AddTopic(course, "2");
        var third = AddTopic(course, "3");

        await _service.MoveTopicAsync(third.Id, -1, OwnerViewer);
        Assert.Equal(new[] { "1", "3", "2" }, TopicTitles(course));
        await _service.MoveTopicAsync(first.Id, -1, OwnerViewer);
        Assert.Equal(new[] { "1", "3", "2" }, TopicTitles(course));
        await _service.MoveTopicAsync(first.Id, 1, OwnerViewer);
        Assert.Equal(new[] { "3", "1", "2" }, TopicTitles(course));
    }

    [Fact]
    public async Task SetTopicHidden_HidesAndShows()
    {
        var topic = AddTopic(AddCourse(), "Тема");

        await _service.SetTopicHiddenAsync(topic.Id, true, OwnerViewer);
        Assert.True((await _context.CourseTopics.AsNoTracking().SingleAsync()).IsHidden);
        await _service.SetTopicHiddenAsync(topic.Id, false, CoTeacherViewer);
        Assert.False((await _context.CourseTopics.AsNoTracking().SingleAsync()).IsHidden);
        Assert.Equal(ServiceError.Forbidden, (await _service.SetTopicHiddenAsync(topic.Id, true, StudentViewer)).Error);
    }

    [Fact]
    public async Task VisibleFrom_HidingAndATime_ReplaceEachOther()
    {
        var topic = AddTopic(AddCourse(), "Тема");
        var item = AddItem(topic, AddResource("A"));
        var time = DateTime.UtcNow.AddDays(3);
        async Task<((bool, DateTime?) Topic, (bool, DateTime?) Item)> StateAsync()
        {
            var t = await _context.CourseTopics.AsNoTracking().SingleAsync();
            var i = await _context.CourseItems.AsNoTracking().SingleAsync();
            return ((t.IsHidden, t.VisibleFrom), (i.IsHidden, i.VisibleFrom));
        }

        async Task SetAsync(DateTime? visibleFrom)
        {
            Assert.True((await _service.SetTopicVisibleFromAsync(topic.Id, visibleFrom, OwnerViewer)).Succeeded);
            Assert.True((await _service.SetItemVisibleFromAsync(item.Id, visibleFrom, CoTeacherViewer)).Succeeded);
        }

        async Task HideAsync(bool hidden)
        {
            await _service.SetTopicHiddenAsync(topic.Id, hidden, OwnerViewer);
            await _service.SetItemHiddenAsync(item.Id, hidden, OwnerViewer);
        }

        await HideAsync(true);
        await SetAsync(null);
        Assert.Equal(((true, null), (true, null)), await StateAsync());
        await SetAsync(time.ToLocalTime());
        Assert.Equal(((false, time), (false, time)), await StateAsync());
        await HideAsync(true);
        Assert.Equal(((true, null), (true, null)), await StateAsync());
        await SetAsync(time);
        await HideAsync(false);
        Assert.Equal(((false, null), (false, null)), await StateAsync());
        await SetAsync(time);
        await SetAsync(DateTime.UtcNow.AddDays(-1));
        Assert.Equal(((false, null), (false, null)), await StateAsync());
    }

    [Fact]
    public async Task VisibleFrom_IsForTheTeachers_AndNotTooFarAhead()
    {
        var topic = AddTopic(AddCourse(), "Тема");
        var item = AddItem(topic, AddResource("A"));
        var time = DateTime.UtcNow.AddDays(3);

        Assert.Equal(ServiceError.Forbidden, (await _service.SetTopicVisibleFromAsync(topic.Id, time, StudentViewer)).Error);
        Assert.Equal(ServiceError.Forbidden, (await _service.SetItemVisibleFromAsync(item.Id, time, StudentViewer)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.SetTopicVisibleFromAsync(topic.Id, time.AddYears(20), OwnerViewer)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.SetItemVisibleFromAsync(item.Id, time.AddYears(20), OwnerViewer)).Error);
        Assert.Null((await _context.CourseTopics.AsNoTracking().SingleAsync()).VisibleFrom);
    }

    [Fact]
    public async Task VisibleFrom_StudentsDoNotKnowOfIt_TeachersSeeTheTime()
    {
        var course = AddCourse();
        var open = AddTopic(course, "Сега");
        var later = AddTopic(course, "После");
        AddItem(open, AddResource("Сега"));
        var item = AddItem(open, AddResource("Утре"));
        AddItem(later, AddResource("В следващата тема"));
        var time = DateTime.UtcNow.AddDays(1);
        await _service.SetItemVisibleFromAsync(item.Id, time, OwnerViewer);
        await _service.SetTopicVisibleFromAsync(later.Id, time, OwnerViewer);

        foreach (var student in new[]
                 {
                     (await _service.GetAsync(course.Id, StudentViewer))!, (await _service.GetAsync(course.Id, OwnerViewer, new CoursePreview()))!
                 })
        {
            Assert.Equal(["Сега"], student.Topics.Select(t => t.Title));
            Assert.Equal(["Сега"], student.Topics[0].Items.Select(i => i.Title));
        }

        var teacher = (await _service.GetAsync(course.Id, OwnerViewer))!;
        Assert.Equal([null, time], teacher.Topics.Select(t => t.ShownFrom));
        Assert.Equal([null, time], teacher.Topics[0].Items.Select(i => i.ShownFrom));
        Assert.All(teacher.Topics, t => Assert.False(t.IsHidden));
    }

    [Fact]
    public async Task DeleteTopic_RemovesItsItems_KeepsTheResources_AndRenumbersTheRest()
    {
        var course = AddCourse();
        AddTopic(course, "1");
        var second = AddTopic(course, "2");
        AddTopic(course, "3");
        AddItem(second, AddResource("Урок"));

        Assert.True((await _service.DeleteTopicAsync(second.Id, OwnerViewer)).Succeeded);

        Assert.Equal(new[] { "1", "3" }, TopicTitles(course));
        Assert.Equal(new[] { 1, 2 }, _context.CourseTopics.AsNoTracking().OrderBy(t => t.Order).Select(t => t.Order));
        Assert.Empty(_context.CourseItems);
        Assert.Single(_context.Resources);
    }

    // ---------- Items ----------

    [Fact]
    public async Task AddItems_AddsCatalogAndOwnContent_InOrder_AndSkipsWhatIsThere()
    {
        var course = AddCourse();
        var topic = AddTopic(course, "Тема");
        var catalog = AddResource("Каталог", owner: "someone-else");
        var own = AddResource("Свой", courseId: course.Id);
        var quiz = AddQuiz("Упражнение");
        var exam = AddExam("Контролно");
        AddItem(topic, catalog);

        var result = await _service.AddItemsAsync(topic.Id, new[]
        {
            new CourseTarget(CourseItemKind.Resource, catalog.Id),
            new CourseTarget(CourseItemKind.Resource, own.Id),
            new CourseTarget(CourseItemKind.Quiz, quiz.Id),
            new CourseTarget(CourseItemKind.Exam, exam.Id),
            new CourseTarget(CourseItemKind.Exam, exam.Id)
        }, OwnerViewer);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.Value);
        Assert.Equal(new[] { 1, 2, 3, 4 }, ItemOrders(topic));
    }

    [Fact]
    public async Task AddItems_OfNothing_IsInvalid()
    {
        var topic = AddTopic(AddCourse(), "Тема");

        Assert.Equal(ServiceError.Invalid, (await _service.AddItemsAsync(topic.Id, Array.Empty<CourseTarget>(), OwnerViewer)).Error);
    }

    [Fact]
    public async Task AddItems_RefusesAnotherCoursesContent_HiddenResources_AndOtherTeachersQuizzesAndExams()
    {
        var course = AddCourse();
        var other = AddCourse();
        var topic = AddTopic(course, "Тема");
        var cases = new[]
        {
            new CourseTarget(CourseItemKind.Resource, AddResource("Чужд курс", courseId: other.Id).Id),
            new CourseTarget(CourseItemKind.Resource, AddResource("Само аз", ResourceAudience.None, owner: "someone-else").Id),
            new CourseTarget(CourseItemKind.Quiz, AddQuiz("Чуждо", owner: "someone-else").Id),
            new CourseTarget(CourseItemKind.Quiz, AddQuiz("Чужд курс", courseId: other.Id).Id),
            new CourseTarget(CourseItemKind.Exam, AddExam("Чуждо", owner: "someone-else").Id),
            new CourseTarget(CourseItemKind.Resource, 999)
        };

        foreach (var target in cases)
        {
            var result = await _service.AddItemsAsync(topic.Id, new[] { target }, OwnerViewer);
            Assert.Equal(ServiceError.NotFound, result.Error);
        }

        Assert.Empty(_context.CourseItems);
    }

    [Fact]
    public async Task AddItems_ACoTeacher_CanAddTheCoursesQuizMadeByTheOwner()
    {
        var course = AddCourse();
        var topic = AddTopic(course, "Тема");
        var quiz = AddQuiz("На курса", owner: Owner, courseId: course.Id);

        var result = await _service.AddItemsAsync(topic.Id, new[] { new CourseTarget(CourseItemKind.Quiz, quiz.Id) }, CoTeacherViewer);

        Assert.Equal(1, result.Value);
    }

    [Fact]
    public async Task AddItems_StopsAtTheLimitOfATopic()
    {
        var topic = AddTopic(AddCourse(), "Тема");
        for (var n = 0; n < CourseItem.MaxPerTopic; n++)
        {
            AddItem(topic, AddResource("Р" + n));
        }

        var result = await _service.AddItemsAsync(topic.Id, new[] { new CourseTarget(CourseItemKind.Resource, AddResource("Още").Id) }, OwnerViewer);

        Assert.Equal(ServiceError.Invalid, result.Error);
    }

    [Fact]
    public async Task AddItems_ByAStudent_IsForbidden()
    {
        var topic = AddTopic(AddCourse(), "Тема");

        var result = await _service.AddItemsAsync(topic.Id, new[] { new CourseTarget(CourseItemKind.Resource, AddResource("Р").Id) }, StudentViewer);

        Assert.Equal(ServiceError.Forbidden, result.Error);
    }

    [Fact]
    public async Task MoveItem_AndRemoveItem_KeepTheOrderTight()
    {
        var topic = AddTopic(AddCourse(), "Тема");
        var a = AddItem(topic, AddResource("A"));
        var b = AddItem(topic, AddResource("B"));
        var c = AddItem(topic, AddResource("C"));

        await _service.MoveItemAsync(c.Id, -1, OwnerViewer);
        Assert.Equal(new[] { a.Id, c.Id, b.Id }, _context.CourseItems.AsNoTracking().OrderBy(i => i.Order).Select(i => i.Id));

        await _service.RemoveItemAsync(a.Id, OwnerViewer);
        Assert.Equal(new[] { c.Id, b.Id }, _context.CourseItems.AsNoTracking().OrderBy(i => i.Order).Select(i => i.Id));
        Assert.Equal(new[] { 1, 2 }, ItemOrders(topic));
    }

    [Fact]
    public async Task MoveItemToTopic_PutsItLast_AndRenumbersTheOldTopic()
    {
        var course = AddCourse();
        var from = AddTopic(course, "От");
        var to = AddTopic(course, "Към");
        var moving = AddItem(from, AddResource("A"));
        AddItem(from, AddResource("B"));
        AddItem(to, AddResource("C"));

        Assert.True((await _service.MoveItemToTopicAsync(moving.Id, to.Id, OwnerViewer)).Succeeded);

        var moved = await _context.CourseItems.AsNoTracking().SingleAsync(i => i.Id == moving.Id);
        Assert.Equal(to.Id, moved.TopicId);
        Assert.Equal(2, moved.Order);
        Assert.Equal(new[] { 1 }, ItemOrders(from));
    }

    [Fact]
    public async Task MoveItemToTopic_RefusesAnotherCoursesTopic_AndATargetAlreadyThere()
    {
        var course = AddCourse();
        var from = AddTopic(course, "От");
        var to = AddTopic(course, "Към");
        var foreign = AddTopic(AddCourse(), "Чужда");
        var resource = AddResource("A");
        var item = AddItem(from, resource);
        AddItem(to, resource);

        Assert.Equal(ServiceError.NotFound, (await _service.MoveItemToTopicAsync(item.Id, foreign.Id, OwnerViewer)).Error);
        Assert.Equal(ServiceError.Conflict, (await _service.MoveItemToTopicAsync(item.Id, to.Id, OwnerViewer)).Error);
    }

    [Fact]
    public async Task SetItemHidden_AndSetItemNote()
    {
        var item = AddItem(AddTopic(AddCourse(), "Тема"), AddResource("A"));

        await _service.SetItemHiddenAsync(item.Id, true, OwnerViewer);
        await _service.SetItemNoteAsync(item.Id, "  Прочетете \n до стр. 5 ", OwnerViewer);
        var saved = await _context.CourseItems.AsNoTracking().SingleAsync();
        Assert.True(saved.IsHidden);
        Assert.Equal("Прочетете до стр. 5", saved.Note);

        await _service.SetItemNoteAsync(item.Id, "   ", OwnerViewer);
        Assert.Null((await _context.CourseItems.AsNoTracking().SingleAsync()).Note);
        Assert.Equal(ServiceError.Invalid, (await _service.SetItemNoteAsync(item.Id, new string('я', 201), OwnerViewer)).Error);
    }

    [Fact]
    public async Task ItemChanges_OnAnArchivedCourse_AreAConflict_AndForOutsidersNotFound()
    {
        var course = AddCourse(archived: true);
        var item = AddItem(AddTopic(course, "Тема"), AddResource("A"));

        Assert.Equal(ServiceError.Conflict, (await _service.SetItemHiddenAsync(item.Id, true, OwnerViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.RemoveItemAsync(item.Id, StrangerViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.RemoveItemAsync(999, OwnerViewer)).Error);
    }

    // ---------- Preview as a student ----------

    [Fact]
    public async Task Get_PreviewAsStudent_HidesWhatStudentsDoNotSee()
    {
        var course = AddCourse();
        var open = AddTopic(course, "Видима");
        AddTopic(course, "Скрита", hidden: true);
        AddItem(open, AddResource("За всички"));
        AddItem(open, AddResource("Само за учители", ResourceAudience.Teachers));
        AddItem(open, AddResource("Скрит елемент"), hidden: true);
        AddItem(open, quiz: AddQuiz("Непубликувано", published: false));
        AddItem(open, exam: AddExam("Изпит"));

        var view = (await _service.GetAsync(course.Id, OwnerViewer, new CoursePreview()))!;

        Assert.True(view.IsPreview);
        Assert.Equal(CourseViewerRole.Student, view.Role);
        Assert.False(view.CanEditContent);
        Assert.Equal(new[] { "Видима" }, view.Topics.Select(t => t.Title));
        Assert.Equal(new[] { "За всички", "Изпит" }, view.Topics[0].Items.Select(i => i.Title));
    }

    [Fact]
    public async Task Get_PreviewIsOnlyForTeachers()
    {
        var course = AddCourse();

        var view = (await _service.GetAsync(course.Id, StudentViewer, new CoursePreview()))!;

        Assert.False(view.IsPreview);
        Assert.Equal(CourseViewerRole.Student, view.Role);
    }

    [Fact]
    public async Task Get_PendingCountForTheCourseTeachers()
    {
        var course = AddCourse();
        _context.CourseMembers.Add(new CourseMember { CourseId = course.Id, UserId = "waiting", Status = CourseMemberStatus.Pending, JoinedOn = DateTime.UtcNow });
        _context.SaveChanges();

        Assert.Equal(1, (await _service.GetAsync(course.Id, CoTeacherViewer))!.PendingCount);
        Assert.Equal(0, (await _service.GetAsync(course.Id, StudentViewer))!.PendingCount);
        Assert.Equal(0, (await _service.GetAsync(course.Id, OwnerViewer, new CoursePreview()))!.PendingCount);
    }

    [Fact]
    public async Task Get_CanLeaveForMembersOnly()
    {
        var course = AddCourse();

        Assert.True((await _service.GetAsync(course.Id, StudentViewer))!.CanLeave);
        Assert.True((await _service.GetAsync(course.Id, CoTeacherViewer))!.CanLeave);
        Assert.False((await _service.GetAsync(course.Id, OwnerViewer))!.CanLeave);
        Assert.True((await _service.GetAsync(course.Id, CoTeacherViewer))!.SeesMembers);
        Assert.False((await _service.GetAsync(course.Id, StudentViewer))!.SeesMembers);
    }

    // ---------- Settings ----------

    [Fact]
    public async Task GetSettings_ForTheOwner()
    {
        var course = AddCourse(CourseAccess.Open);
        course.Categories.Add(_math);
        course.GradeLevels.Add(_fifth);
        _context.SaveChanges();

        var settings = await _service.GetSettingsAsync(course.Id, OwnerViewer);

        Assert.Equal(new CourseInput("Курс", null, CourseAccess.Open, _license.Id), settings.Value! with { CategoryIds = null, GradeLevelIds = null });
        Assert.Equal(new[] { _math.Id }, settings.Value.CategoryIds);
        Assert.Equal(new[] { _fifth.Id }, settings.Value.GradeLevelIds);
    }

    [Fact]
    public async Task GetSettings_NotForCoTeachersOrArchived()
    {
        var course = AddCourse();
        var archived = AddCourse(archived: true);

        Assert.Equal(ServiceError.Forbidden, (await _service.GetSettingsAsync(course.Id, CoTeacherViewer)).Error);
        Assert.Equal(ServiceError.Conflict, (await _service.GetSettingsAsync(archived.Id, OwnerViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetSettingsAsync(course.Id, StrangerViewer)).Error);
    }

    // ---------- The picker ----------

    [Fact]
    public async Task Candidates_ResourcesByKind_VisibleAndNotFromOtherCourses()
    {
        var course = AddCourse();
        var other = AddCourse();
        var topic = AddTopic(course, "Тема");
        var lesson = AddResource("Урок");
        lesson.Kind = ResourceKind.Lesson;
        AddResource("Връзка");
        AddResource("Чужд, само за автора", ResourceAudience.None, owner: "someone");
        AddResource("Собствен на курса", courseId: course.Id);
        AddResource("На друг курс", courseId: other.Id);
        var added = AddResource("Вече добавен");
        AddItem(topic, added);
        _context.SaveChanges();

        var lessons = await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Lessons, null, false, 1, OwnerViewer);
        var free = await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Free, null, false, 1, OwnerViewer);

        Assert.Equal(new[] { "Урок" }, lessons.Value!.Items.Select(c => c.Title));
        Assert.Equal(new[] { "Собствен на курса", "Вече добавен", "Връзка" }, free.Value!.Items.Select(c => c.Title));
        Assert.True(free.Value.Items.Single(c => c.Title == "Вече добавен").AlreadyAdded);
        Assert.Contains("в курса", free.Value.Items[0].Detail);
    }

    [Fact]
    public async Task Candidates_SearchAndSameSubject()
    {
        var course = AddCourse();
        course.Categories.Add(_math);
        _context.SaveChanges();
        var topic = AddTopic(course, "Тема");
        var fractions = AddResource("Дроби");
        fractions.Categories.Add(_math);
        AddResource("Дроби без предмет");
        AddResource("Глаголи");
        _context.SaveChanges();

        var search = await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Free, "  дроби ", false, 1, OwnerViewer);
        var subject = await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Free, null, true, 1, OwnerViewer);

        Assert.Equal(2, search.Value!.TotalCount);
        Assert.Equal(new[] { "Дроби" }, subject.Value!.Items.Select(c => c.Title));
    }

    [Fact]
    public async Task Candidates_OwnPracticeQuizzesAndTheCourses()
    {
        var course = AddCourse();
        var topic = AddTopic(course, "Тема");
        AddQuiz("Мое");
        AddQuiz("Мое непубликувано", published: false);
        AddQuiz("Чуждо", owner: "someone");
        AddQuiz("На курса", owner: "someone", courseId: course.Id);
        var exam = AddExam("Изпитен тест");
        _context.Quizzes.Find(exam.QuizId)!.Mode = QuizMode.Exam;
        _context.SaveChanges();

        var quizzes = await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Quizzes, null, false, 1, OwnerViewer);

        Assert.Equal(new[] { "Мое", "Мое непубликувано", "На курса" }.Order(), quizzes.Value!.Items.Select(c => c.Title).Order());
        Assert.Contains("Непубликувано", quizzes.Value.Items.Single(c => c.Title == "Мое непубликувано").Detail);
    }

    [Fact]
    public async Task Candidates_OwnExams()
    {
        var course = AddCourse();
        var topic = AddTopic(course, "Тема");
        AddExam("Мой изпит");
        AddExam("Чужд изпит", owner: "someone");

        var exams = await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Exams, null, false, 1, OwnerViewer);

        Assert.Equal(new[] { "Мой изпит" }, exams.Value!.Items.Select(c => c.Title));
        Assert.Equal(CourseItemKind.Exam, exams.Value.Items[0].Kind);
    }

    [Fact]
    public async Task Candidates_OnlyForTheCourseTeachers()
    {
        var course = AddCourse();
        var topic = AddTopic(course, "Тема");

        Assert.Equal(ServiceError.Forbidden, (await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Free, null, false, 1, StudentViewer)).Error);
        Assert.Equal(ServiceError.NotFound, (await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Free, null, false, 1, StrangerViewer)).Error);
        Assert.Equal(ServiceError.Invalid, (await _service.GetCandidatesAsync(topic.Id, (CourseItemSource)9, null, false, 1, OwnerViewer)).Error);
        Assert.True((await _service.GetCandidatesAsync(topic.Id, CourseItemSource.Free, null, false, 1, CoTeacherViewer)).Succeeded);
    }

    [Fact]
    public async Task Get_TellsTheMediaAndTheCoverOfAResource_ForItsPicture()
    {
        var course = AddCourse();
        var topic = AddTopic(course, "Тема");
        var video = AddResource("Видео", courseId: course.Id);
        video.Url = "https://www.youtube.com/watch?v=abc";
        var book = AddResource("Книга", courseId: course.Id);
        book.Kind = ResourceKind.Upload;
        book.Url = null;
        book.File = new ResourceFile
        {
            StorageKey = "resources/1.pdf", FileName = "1.pdf", ContentType = "application/pdf", Sha256 = new string('a', 64), SizeBytes = 1,
            CoverKey = "covers/0a1b.jpg", CoverContentType = "image/jpeg", UploadedOn = DateTime.UtcNow
        };
        _context.CourseItems.AddRange(
            new CourseItem { TopicId = topic.Id, Order = 1, ResourceId = video.Id },
            new CourseItem { TopicId = topic.Id, Order = 2, ResourceId = book.Id });
        _context.SaveChanges();

        var items = (await _service.GetAsync(course.Id, StudentViewer))!.Topics.Single(t => t.Id == topic.Id).Items;

        Assert.Equal((Data.Common.ResourceMediaType.Video, (string?)null), (items[0].Media, items[0].CoverVersion));
        Assert.Equal((Data.Common.ResourceMediaType.Pdf, "0a1b"), (items[1].Media, items[1].CoverVersion));
    }

    [Fact]
    public async Task Get_GivesTheColorOfTheFirstSubjectByName()
    {
        var course = AddCourse();
        Assert.Null((await _service.GetAsync(course.Id, OwnerViewer))!.SubjectColor);

        course.Categories.Add(new Category { Name = "Химия", Color = "#e03131" });
        course.Categories.Add(new Category { Name = "Биология", Color = "#2f9e44" });
        _context.SaveChanges();

        Assert.Equal("#2f9e44", (await _service.GetAsync(course.Id, OwnerViewer))!.SubjectColor);
    }
}
