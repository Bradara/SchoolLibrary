using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Services.Courses;

public class CourseCatalogServiceTests
{
    private const string Owner = "owner";
    private const string Student = "student";
    private const string Stranger = "stranger";

    private readonly ApplicationDbContext _context = TestDbContextFactory.Create();
    private readonly CourseCatalogService _service;
    private readonly License _license = new() { Name = "CC BY 4.0" };
    private readonly Category _math = new() { Name = "Математика", Icon = "bi-calculator", Color = "#1e88e5" };
    private readonly Category _bel = new() { Name = "Български език", Icon = "bi-book", Color = "#e53935" };
    private readonly GradeLevel _fifth = new() { Number = 5 };
    private readonly GradeLevel _sixth = new() { Number = 6 };
    private DateTime _clock = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    public CourseCatalogServiceTests()
    {
        _service = new CourseCatalogService(_context);
        _context.AddRange(_license, _math, _bel, _fifth, _sixth);
        _context.SaveChanges();
    }

    private static ResourceViewer OwnerViewer => TestViewers.Teacher(Owner);
    private static ResourceViewer StudentViewer => TestViewers.Student(Student);
    private static ResourceViewer StrangerViewer => TestViewers.Student(Stranger);

    private Course Add(string title, CourseAccess access = CourseAccess.Private, string owner = Owner, bool archived = false,
        bool hidden = false, string? student = Student, Category? subject = null, GradeLevel? grade = null,
        string? description = null, CourseMemberStatus status = CourseMemberStatus.Active)
    {
        _clock = _clock.AddHours(1);
        var course = new Course
        {
            Title = title,
            Description = description,
            Access = access,
            OwnerId = owner,
            LicenseId = access == CourseAccess.Private ? null : _license.Id,
            CreatedOn = _clock,
            ArchivedOn = archived ? _clock : null,
            IsHiddenByAdmin = hidden
        };
        if (student != null)
        {
            course.Members.Add(new CourseMember { UserId = student, Status = status, JoinedOn = _clock });
        }

        if (subject != null)
        {
            course.Categories.Add(subject);
        }

        if (grade != null)
        {
            course.GradeLevels.Add(grade);
        }

        _context.Courses.Add(course);
        _context.SaveChanges();
        return course;
    }

    private async Task<string[]> Titles(CourseFilter filter, ResourceViewer viewer) =>
        (await _service.SearchAsync(filter, viewer)).Items.Select(c => c.Title).ToArray();

    // ---------- Scopes ----------

    [Fact]
    public async Task Mine_OwnedAndJoinedNotArchived_NewestFirst()
    {
        Add("Собствен", student: null);
        Add("Записан", owner: "other");
        Add("Чака", owner: "other", status: CourseMemberStatus.Pending);
        Add("Чужд", owner: "other", student: null, access: CourseAccess.Public);
        Add("Архив", archived: true);

        Assert.Equal(new[] { "Собствен" }, await Titles(new CourseFilter(CourseScope.Mine), OwnerViewer));
        Assert.Equal(new[] { "Чака", "Записан" }, await Titles(new CourseFilter(CourseScope.Mine), StudentViewer));
    }

    [Fact]
    public async Task Shared_OpenAndPublicForSignedIn_OnlyPublicForGuests()
    {
        Add("Частен", student: null);
        Add("Отворен", CourseAccess.Open, student: null);
        Add("Публичен", CourseAccess.Public, student: null);
        Add("Скрит", CourseAccess.Public, student: null, hidden: true);
        Add("Архивиран", CourseAccess.Public, student: null, archived: true);

        Assert.Equal(new[] { "Публичен", "Отворен" }, await Titles(new CourseFilter(CourseScope.Shared), StrangerViewer));
        Assert.Equal(new[] { "Публичен" }, await Titles(new CourseFilter(CourseScope.Shared), ResourceViewer.Anonymous));
    }

    [Fact]
    public async Task Guest_HasNoOwnOrArchivedCourses()
    {
        Add("Публичен", CourseAccess.Public);

        Assert.Empty(await Titles(new CourseFilter(CourseScope.Mine), ResourceViewer.Anonymous));
        Assert.Empty(await Titles(new CourseFilter(CourseScope.Archive), ResourceViewer.Anonymous));
    }

    [Fact]
    public async Task All_EveryCourseForAdministrators_OwnForOthers()
    {
        Add("Частен", student: null);
        Add("Скрит", hidden: true, student: null, owner: "other");
        Add("Архив", archived: true, student: null);

        Assert.Equal(new[] { "Скрит", "Частен" }, await Titles(new CourseFilter(CourseScope.All), TestViewers.Administrator()));
        Assert.Equal(new[] { "Частен" }, await Titles(new CourseFilter(CourseScope.All), OwnerViewer));
    }

    [Fact]
    public async Task Archive_OwnAndJoinedArchived_AdministratorSeesAll()
    {
        Add("Мой архив", archived: true, student: null);
        Add("Записан архив", archived: true, owner: "other");
        Add("Чужд архив", archived: true, owner: "other", student: null, access: CourseAccess.Public);
        Add("Активен");

        Assert.Equal(new[] { "Записан архив" }, await Titles(new CourseFilter(CourseScope.Archive), StudentViewer));
        Assert.Equal(new[] { "Мой архив" }, await Titles(new CourseFilter(CourseScope.Archive), OwnerViewer));
        Assert.Equal(3, (await _service.SearchAsync(new CourseFilter(CourseScope.Archive), TestViewers.Administrator())).TotalCount);
    }

    [Fact]
    public async Task HiddenCourse_StaysForItsOwnerButNotForItsStudents()
    {
        Add("Скрит", hidden: true);

        Assert.Single(await Titles(new CourseFilter(CourseScope.Mine), OwnerViewer));
        Assert.Empty(await Titles(new CourseFilter(CourseScope.Mine), StudentViewer));
    }

    // ---------- Filters ----------

    [Fact]
    public async Task Search_InTitleAndDescription()
    {
        Add("Дроби", CourseAccess.Public, student: null);
        Add("Числа", CourseAccess.Public, student: null, description: "Действия с ДРОБИ и проценти");
        Add("Глаголи", CourseAccess.Public, student: null);

        Assert.Equal(new[] { "Числа", "Дроби" }, await Titles(new CourseFilter(CourseScope.Shared, Search: "  дроби "), StrangerViewer));
    }

    [Fact]
    public async Task SubjectAndGrade_Narrow_NoSubjectFindsTheRest()
    {
        Add("Математика 5", CourseAccess.Public, student: null, subject: _math, grade: _fifth);
        Add("Математика 6", CourseAccess.Public, student: null, subject: _math, grade: _sixth);
        Add("БЕЛ 5", CourseAccess.Public, student: null, subject: _bel, grade: _fifth);
        Add("Без предмет", CourseAccess.Public, student: null);

        Assert.Equal(new[] { "Математика 5" },
            await Titles(new CourseFilter(CourseScope.Shared, CategoryId: _math.Id, GradeLevelId: _fifth.Id), StrangerViewer));
        Assert.Equal(new[] { "Без предмет" },
            await Titles(new CourseFilter(CourseScope.Shared, CategoryId: CourseFilter.NoSubject), StrangerViewer));
    }

    [Fact]
    public async Task Sort_ByTitle()
    {
        Add("Б", CourseAccess.Public, student: null);
        Add("А", CourseAccess.Public, student: null);
        Add("В", CourseAccess.Public, student: null);

        Assert.Equal(new[] { "А", "Б", "В" }, await Titles(new CourseFilter(CourseScope.Shared, Sort: CourseSort.Title), StrangerViewer));
    }

    [Fact]
    public async Task Pages_TwelveOnAPage_LastPageWhenTooFar()
    {
        for (var i = 0; i < 14; i++)
        {
            Add($"Курс {i:D2}", CourseAccess.Public, student: null);
        }

        var page = await _service.SearchAsync(new CourseFilter(CourseScope.Shared, Page: 9), StrangerViewer);

        Assert.Equal(14, page.TotalCount);
        Assert.Equal(2, page.Page);
        Assert.Equal(2, page.Items.Count);
    }

    // ---------- The card ----------

    [Fact]
    public async Task Item_HasRoleSubjectsGradesAndVisibleTopicCount()
    {
        var course = Add("Курс", CourseAccess.Open, subject: _math, grade: _fifth);
        course.Categories.Add(_bel);
        _context.CourseTopics.AddRange(
            new CourseTopic { CourseId = course.Id, Title = "1", Order = 1 },
            new CourseTopic { CourseId = course.Id, Title = "2", Order = 2 },
            new CourseTopic { CourseId = course.Id, Title = "скрита", Order = 3, IsHidden = true });
        _context.SaveChanges();

        var asStudent = Assert.Single((await _service.SearchAsync(new CourseFilter(CourseScope.Mine), StudentViewer)).Items);
        var asStranger = Assert.Single((await _service.SearchAsync(new CourseFilter(CourseScope.Shared), StrangerViewer)).Items);

        Assert.Equal(CourseViewerRole.Student, asStudent.Role);
        Assert.True(asStudent.IsMember);
        Assert.Equal(CourseViewerRole.Visitor, asStranger.Role);
        Assert.False(asStranger.IsMember);
        Assert.Equal(new[] { "Български език", "Математика" }, asStudent.Subjects.Select(s => s.Name));
        Assert.Equal(new[] { 5 }, asStudent.Grades.Select(g => g.Number));
        Assert.Equal(2, asStudent.TopicCount);
    }

    // ---------- Numbers ----------

    [Fact]
    public async Task SubjectFacets_CountOnlyVisibleCourses_WithoutTheSubjectFilter()
    {
        Add("Видим", CourseAccess.Public, student: null, subject: _math);
        Add("Частен", subject: _math, student: null);
        Add("Друг", CourseAccess.Public, student: null, subject: _bel);
        Add("Без", CourseAccess.Public, student: null);

        var facets = await _service.GetSubjectFacetsAsync(new CourseFilter(CourseScope.Shared, CategoryId: _bel.Id), StrangerViewer);

        Assert.Equal(new[] { ("Български език", 1), ("Математика", 1), (CourseFilter.NoSubjectName, 1) },
            facets.Select(f => (f.Name, f.Count)));
        Assert.Equal(CourseFilter.NoSubject, facets[^1].CategoryId);
    }

    [Fact]
    public async Task ScopeCounts_KeepSearchAndCountOnlyWhatTheViewerSees()
    {
        Add("Алгебра", student: null);
        Add("Алгебра отворена", CourseAccess.Open, owner: "other", student: null);
        Add("Алгебра чужда", owner: "other", student: null);
        Add("Алгебра архив", archived: true, student: null);
        Add("Геометрия", CourseAccess.Open, student: null);

        var counts = await _service.GetScopeCountsAsync(new CourseFilter(Search: "алгебра"), OwnerViewer);
        var guest = await _service.GetScopeCountsAsync(new CourseFilter(), ResourceViewer.Anonymous);
        var admin = await _service.GetScopeCountsAsync(new CourseFilter(), TestViewers.Administrator());

        Assert.Equal(new CourseScopeCounts(1, 1, 0, 1), counts);
        Assert.Equal(new CourseScopeCounts(0, 0, 0, 0), guest);
        Assert.Equal(4, admin.All);
        Assert.Equal(1, admin.Archive);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("  Дроби   и  \n проценти ", "дроби и проценти")]
    public void NormalizeSearch_OneLineLowerCase(string? text, string? expected)
    {
        Assert.Equal(expected, CourseCatalogService.NormalizeSearch(text));
    }

    [Fact]
    public void NormalizeSearch_CutsLongText()
    {
        Assert.Equal(CourseFilter.MaxSearchLength, CourseCatalogService.NormalizeSearch(new string('а', 300))!.Length);
    }
}
