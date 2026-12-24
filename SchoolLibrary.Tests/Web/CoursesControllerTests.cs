using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Categories;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.GradeLevels;
using SchoolLibrary.Services.Licenses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

public class CoursesControllerTests
{
    private readonly Mock<ICourseCatalogService> _catalog = new();
    private readonly Mock<ICourseService> _courses = new();
    private readonly Mock<ICategoryService> _categories = new();
    private readonly Mock<IGradeLevelService> _gradeLevels = new();
    private readonly Mock<ILicenseService> _licenses = new();
    private CourseScopeCounts _counts = new(0, 3, 0, 0);
    private CourseFilter? _searched;

    public CoursesControllerTests()
    {
        _catalog.Setup(c => c.GetScopeCountsAsync(It.IsAny<CourseFilter>(), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(() => _counts);
        _catalog.Setup(c => c.SearchAsync(It.IsAny<CourseFilter>(), It.IsAny<ResourceViewer>()))
            .Callback<CourseFilter, ResourceViewer>((f, _) => _searched = f)
            .ReturnsAsync(new PagedResult<CourseListItem>(new List<CourseListItem>(), 0, 1, CourseFilter.DefaultPageSize));
        _catalog.Setup(c => c.GetSubjectFacetsAsync(It.IsAny<CourseFilter>(), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(new List<SubjectFacet>());
        _categories.Setup(c => c.GetOptionsAsync()).ReturnsAsync(new List<Category>());
        _gradeLevels.Setup(g => g.GetAllAsync()).ReturnsAsync(new List<GradeLevel>());
        _licenses.Setup(l => l.GetOptionsAsync()).ReturnsAsync(new List<License> { new() { Id = 1, Name = "CC BY 4.0" } });
    }

    private CoursesController Controller(string? userId, params string[] roles) =>
        new CoursesController(_catalog.Object, _courses.Object, _categories.Object, _gradeLevels.Object).WithUser(userId, roles);

    private static CourseIndexViewModel ModelOf(IActionResult result) =>
        Assert.IsType<CourseIndexViewModel>(Assert.IsType<ViewResult>(result).Model);

    // ---------- The scope ----------

    [Theory]
    [InlineData(null, 2, CourseScope.Mine)]
    [InlineData(null, 0, CourseScope.Shared)]
    [InlineData(CourseScope.Shared, 2, CourseScope.Shared)]
    [InlineData(CourseScope.Archive, 0, CourseScope.Archive)]
    [InlineData(CourseScope.All, 2, CourseScope.Mine)]
    [InlineData((CourseScope)9, 0, CourseScope.Shared)]
    public void ResolveScope_SignedIn(CourseScope? requested, int mine, CourseScope expected)
    {
        var scope = CoursesController.ResolveScope(requested, TestViewers.Student("u1"), new CourseScopeCounts(mine, 1, 0, 0));

        Assert.Equal(expected, scope);
    }

    [Theory]
    [InlineData(CourseScope.Mine)]
    [InlineData(CourseScope.Archive)]
    [InlineData(CourseScope.All)]
    public void ResolveScope_GuestGetsOnlyTheOpenCourses(CourseScope requested)
    {
        Assert.Equal(CourseScope.Shared,
            CoursesController.ResolveScope(requested, ResourceViewer.Anonymous, new CourseScopeCounts(0, 1, 0, 0)));
    }

    [Fact]
    public void ResolveScope_AdministratorSeesAll()
    {
        Assert.Equal(CourseScope.All,
            CoursesController.ResolveScope(CourseScope.All, TestViewers.Administrator(), new CourseScopeCounts(0, 1, 5, 0)));
    }

    // ---------- The list ----------

    [Fact]
    public async Task Index_Guest_OneTabAndNoCreate()
    {
        var model = ModelOf(await Controller(null).Index());

        Assert.Equal(new[] { CourseScope.Shared }, model.Tabs.Select(t => t.Scope));
        Assert.Equal(CourseScope.Shared, model.Scope);
        Assert.False(model.CanCreate);
        Assert.False(model.IsSignedIn);
    }

    [Fact]
    public async Task Index_TeacherWithCourses_StartsOnTheirOwn()
    {
        _counts = new CourseScopeCounts(2, 3, 0, 1);

        var model = ModelOf(await Controller("t1", Roles.Teacher).Index());

        Assert.Equal(new[] { CourseScope.Mine, CourseScope.Shared, CourseScope.Archive }, model.Tabs.Select(t => t.Scope));
        Assert.Equal(new[] { 2, 3, 1 }, model.Tabs.Select(t => t.Count));
        Assert.Equal(CourseScope.Mine, _searched!.Scope);
        Assert.True(model.CanCreate);
    }

    [Fact]
    public async Task Index_ArchiveTabOnlyWhenThereIsAnArchive()
    {
        var model = ModelOf(await Controller("s1", Roles.Student).Index());

        Assert.DoesNotContain(model.Tabs, t => t.Scope == CourseScope.Archive);
        Assert.False(model.CanCreate);
    }

    [Fact]
    public async Task Index_AdministratorHasTheAllTabButDoesNotCreate()
    {
        var model = ModelOf(await Controller("a1", Roles.Administrator).Index(CourseScope.All));

        Assert.Contains(model.Tabs, t => t.Scope == CourseScope.All);
        Assert.Equal(CourseScope.All, _searched!.Scope);
        Assert.False(model.CanCreate);
    }

    [Fact]
    public async Task Index_PassesTheFilters()
    {
        var model = ModelOf(await Controller("s1", Roles.Student)
            .Index(CourseScope.Shared, "  дроби ", 3, 5, CourseSort.Title, 2));

        Assert.Equal(new CourseFilter(CourseScope.Shared, "дроби", 3, 5, CourseSort.Title, 2), _searched);
        Assert.Equal(new CourseQuery(CourseScope.Shared, "дроби", 3, 5, CourseSort.Title), model.Query);
    }

    [Fact]
    public async Task Index_EmptySearchAndUnknownSortAreIgnored()
    {
        var model = ModelOf(await Controller(null).Index(search: "   ", sort: (CourseSort)9));

        Assert.Null(model.Query.Search);
        Assert.Equal(CourseSort.Newest, model.Query.Sort);
    }

    // ---------- Details ----------

    // ---------- The page of a topic ----------

    private static readonly CourseTopicView Announcements = new(1, 0, "Обявления", null, false, [], true);
    private static readonly CourseTopicView Fractions = new(2, 1, "Дроби", null, false,
        [new(21, CourseItemKind.Quiz, 30, "Упражнение", "i", "Упражнение", null), new(22, CourseItemKind.Assignment, 40, "Есе", "i", "Задание", null)]);
    private static readonly CourseTopicView Percents = new(3, 2, "Проценти", null, false,
        [new(31, CourseItemKind.Quiz, 31, "Друго", "i", "Упражнение", null)]);

    private void HasCourse(CourseViewerRole role, bool contentVisible = true) =>
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), It.IsAny<CoursePreview?>()))
            .ReturnsAsync((int _, ResourceViewer _, CoursePreview? preview) =>
                new CourseView(5, "Математика", null, CourseAccess.Private, role, "Учител", null, [], [], false, false, contentVisible,
                    role == CourseViewerRole.Owner, false, false, false, contentVisible ? [Announcements, Fractions, Percents] : [])
                { IsPreview = preview != null });

    private static CourseTopicModel TopicOf(IActionResult result) =>
        Assert.IsType<CourseTopicModel>(Assert.IsType<ViewResult>(result).Model);

    [Fact]
    public async Task Topic_ShowsTheTopic_WithItsNeighbors()
    {
        HasCourse(CourseViewerRole.Student);
        var controller = Controller("s1", Roles.Student);

        var model = TopicOf(await controller.Topic(2, 5));
        Assert.Same(Fractions, model.Topic);
        Assert.Equal((Announcements, Percents), (model.Previous, model.Next));
        Assert.Null(TopicOf(await controller.Topic(1, 5)).Previous);
        Assert.Null(TopicOf(await controller.Topic(3, 5)).Next);
    }

    [Fact]
    public async Task Topic_AsksForTheStudentsStates_OnlyOfItsItems()
    {
        HasCourse(CourseViewerRole.Student);
        var practice = new Mock<IPracticeService>();
        var submissions = new Mock<ISubmissionService>();
        practice.Setup(p => p.GetProgressAsync("s1", It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, PracticeProgress>());
        submissions.Setup(s => s.GetStatesAsync("s1", It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, SubmissionState>());

        await Controller("s1", Roles.Student).Topic(2, 5, practice: practice.Object, submissions: submissions.Object);

        practice.Verify(p => p.GetProgressAsync("s1", It.Is<IReadOnlyCollection<int>>(ids => ids.Single() == 30)));
        submissions.Verify(s => s.GetStatesAsync("s1", It.Is<IReadOnlyCollection<int>>(ids => ids.Single() == 40)));
    }

    [Fact]
    public async Task Topic_OnlyShows_TheTeacherEditsOnTheCoursePage()
    {
        HasCourse(CourseViewerRole.Owner);
        var controller = Controller("t1", Roles.Teacher);

        var model = TopicOf(await controller.Topic(2, 5));
        Assert.Equal((true, false), (model.MayEdit, model.Edits));
        Assert.False(TopicOf(await controller.Topic(2, 5, preview: true)).MayEdit);
    }

    [Fact]
    public async Task Topic_NotSeen_IsNotFound_AndAClosedCourseGoesToItsPage()
    {
        Assert.IsType<NotFoundResult>(await Controller("s1", Roles.Student).Topic(2, 6));

        HasCourse(CourseViewerRole.Student);
        Assert.IsType<NotFoundResult>(await Controller("s1", Roles.Student).Topic(99, 5));

        HasCourse(CourseViewerRole.Pending, contentVisible: false);
        var redirect = Assert.IsType<RedirectToActionResult>(await Controller("s1", Roles.Student).Topic(2, 5));
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(5, redirect.RouteValues!["id"]);
    }

    [Fact]
    public async Task Details_NotSeen_IsNotFound()
    {
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync((CourseView?)null);

        Assert.IsType<NotFoundResult>(await Controller("s1", Roles.Student).Details(5));
    }

    // ---------- Create ----------

    [Fact]
    public async Task Create_Get_OffersTheChoices()
    {
        var result = await Controller("t1", Roles.Teacher).Create(_licenses.Object);

        var model = Assert.IsType<CourseFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Single(model.Licenses);
        Assert.Equal(CourseAccess.Private, model.Access);
    }

    [Fact]
    public async Task Create_Post_OpensTheNewCourse()
    {
        CourseInput? sent = null;
        _courses.Setup(c => c.CreateAsync(It.IsAny<CourseInput>(), It.IsAny<ResourceViewer>()))
            .Callback<CourseInput, ResourceViewer>((i, _) => sent = i)
            .ReturnsAsync(ServiceResult<int>.Success(7));
        var controller = Controller("t1", Roles.Teacher);

        var result = await controller.Create(_licenses.Object, new CourseFormViewModel
        {
            Title = "Курс",
            Access = CourseAccess.Open,
            LicenseId = 1,
            SelectedCategoryIds = { 2 },
            SelectedGradeLevelIds = { 5 }
        });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(CoursesController.Details), redirect.ActionName);
        Assert.Equal(7, redirect.RouteValues!["id"]);
        Assert.NotNull(controller.TempDataText("SuccessMessage"));
        Assert.Equal(new[] { 2 }, sent!.CategoryIds);
        Assert.Equal(new[] { 5 }, sent.GradeLevelIds);
        Assert.Equal(1, sent.LicenseId);
    }

    [Fact]
    public async Task Create_Post_ShowsTheServiceError()
    {
        _courses.Setup(c => c.CreateAsync(It.IsAny<CourseInput>(), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете лиценз."));
        var controller = Controller("t1", Roles.Teacher);

        var result = await controller.Create(_licenses.Object, new CourseFormViewModel { Title = "Курс", Access = CourseAccess.Public });

        var view = Assert.IsType<ViewResult>(result);
        Assert.Single(Assert.IsType<CourseFormViewModel>(view.Model).Licenses);
        Assert.Contains("Изберете лиценз.", controller.ModelState[string.Empty]!.Errors.Select(e => e.ErrorMessage));
    }

    [Fact]
    public async Task Create_Post_Forbidden()
    {
        _courses.Setup(c => c.CreateAsync(It.IsAny<CourseInput>(), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Forbidden, "Само учители."));

        Assert.IsType<ForbidResult>(await Controller("t1", Roles.Teacher).Create(_licenses.Object, new CourseFormViewModel { Title = "Курс" }));
    }

    [Fact]
    public void Create_IsForTeachersOnly()
    {
        var actions = typeof(CoursesController).GetMethods().Where(m => m.Name == nameof(CoursesController.Create));

        Assert.All(actions, m => Assert.Equal(Roles.Teacher,
            Assert.Single(m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
                .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()).Roles));
    }

    // ---------- The query ----------

    [Fact]
    public void Query_RouteValues_LeaveOutDefaults()
    {
        Assert.Empty(new CourseQuery().ToRouteValues());
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["scope"] = "Mine", ["search"] = "дроби", ["categoryId"] = "0", ["gradeLevelId"] = "5", ["sort"] = "Title", ["page"] = "3"
            },
            new CourseQuery(CourseScope.Mine, " дроби ", 0, 5, CourseSort.Title).ToRouteValues(3));
    }

    [Fact]
    public void ActiveFilters_EachWithoutItself()
    {
        var model = new CourseIndexViewModel
        {
            Query = new CourseQuery(CourseScope.Shared, "дроби", CourseFilter.NoSubject, 5),
            GradeLevels = new List<GradeLevel> { new() { Id = 5, Number = 5 } }
        };

        var filters = model.ActiveFilters;

        Assert.Equal(new[] { "„дроби“", CourseFilter.NoSubjectName, "V клас" }, filters.Select(f => f.Label));
        Assert.Null(filters[0].Without.Search);
        Assert.Null(filters[1].Without.CategoryId);
        Assert.Null(filters[2].Without.GradeLevelId);
        Assert.Equal(CourseScope.Shared, filters[2].Without.Scope);
    }

    [Fact]
    public void CardModel_PlainShortDescriptionAndTopicCount()
    {
        var item = new CourseListItem(1, "Курс", "**Дроби** и " + new string('я', 400), CourseAccess.Public, "Учител",
            new List<Category>(), new List<GradeLevel>(), 5, CourseViewerRole.Guest, false, false, DateTime.UtcNow);

        var card = new CourseCardModel(item);

        Assert.StartsWith("Дроби и я", card.PlainDescription);
        Assert.EndsWith("…", card.PlainDescription);
        Assert.Equal("5 теми", card.TopicCountText);
        Assert.Equal("1 тема", new CourseCardModel(item with { TopicCount = 1 }).TopicCountText);
    }

    [Theory]
    [InlineData("Дроби $\\frac{1}{2}$ и $$x^2$$.", "Дроби [формула] и [формула].")]
    [InlineData("Цена 5 $ и 10 $", "Цена 5 $ и 10 $")]
    public void CardModel_NamesFormulas(string description, string expected)
    {
        var item = new CourseListItem(1, "Курс", description, CourseAccess.Public, null,
            new List<Category>(), new List<GradeLevel>(), 0, CourseViewerRole.Guest, false, false, DateTime.UtcNow);

        Assert.Equal(expected, new CourseCardModel(item).PlainDescription);
    }

    // ---------- Copying ----------

    private readonly Mock<ICourseCopyService> _copies = new();

    private static CourseCopy Copied(int unavailable = 0, string? section = null, params string[] notAllowed) =>
        new(9, "Копие на Дроби", Array.Empty<string>(), unavailable, 0, Array.Empty<string>(), section, notAllowed);

    private void CopyGives(ServiceResult<CourseCopy> result) =>
        _copies.Setup(c => c.CopyAsync(5, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);

    [Fact]
    public async Task Copy_Get_ShowsThePreview_AndCopiesNothing()
    {
        var preview = new CourseCopyPreview(5, "Дроби", true, "Олга", "CC BY 4.0", 1, 2, 3, 0, 0, Copied());
        _copies.Setup(c => c.PreviewAsync(5, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<CourseCopyPreview>.Success(preview));

        var result = await Controller("t1", Roles.Teacher).Copy(5, _copies.Object, default);

        Assert.Same(preview, Assert.IsType<ViewResult>(result).Model);
        _copies.Verify(c => c.CopyAsync(It.IsAny<int>(), It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Copy_Refused_TellsWhyOnTheCoursePage_AndAnUnseenCourseIsNotFound()
    {
        CopyGives(ServiceResult<CourseCopy>.Failure(ServiceError.Forbidden, "Лицензът не позволява."));
        _copies.Setup(c => c.PreviewAsync(5, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<CourseCopyPreview>.Failure(ServiceError.NotFound, "Няма."));
        var controller = Controller("t1", Roles.Teacher);

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.CopyConfirmed(5, _copies.Object, archive: true));

        Assert.Equal(("Details", 5), (redirect.ActionName, redirect.RouteValues!["id"]));
        Assert.Equal("Лицензът не позволява.", controller.TempData["ErrorMessage"]);
        _courses.Verify(c => c.SetArchivedAsync(It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<ResourceViewer>()), Times.Never);
        Assert.IsType<NotFoundResult>(await controller.Copy(5, _copies.Object, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Copy_Post_OpensTheNewCourse_AndArchivesTheOldOneOnlyWhenAsked(bool archive)
    {
        CopyGives(ServiceResult<CourseCopy>.Success(Copied()));
        _courses.Setup(c => c.SetArchivedAsync(5, true, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        var controller = Controller("t1", Roles.Teacher);

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.CopyConfirmed(5, _copies.Object, archive));

        Assert.Equal(("Details", 9), (redirect.ActionName, redirect.RouteValues!["id"]));
        Assert.Equal(archive, ((string)controller.TempData["SuccessMessage"]!).Contains("архивиран"));
        _courses.Verify(c => c.SetArchivedAsync(5, true, It.IsAny<ResourceViewer>()), archive ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task Copy_Post_WhenTheOldCourseCannotBeArchived_TheCopyStillOpens()
    {
        CopyGives(ServiceResult<CourseCopy>.Success(Copied()));
        _courses.Setup(c => c.SetArchivedAsync(5, true, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Forbidden, "Нямате право."));
        var controller = Controller("t1", Roles.Teacher);

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.CopyConfirmed(5, _copies.Object, archive: true));

        Assert.Equal(9, redirect.RouteValues!["id"]);
        Assert.Contains("Нямате право.", (string)controller.TempData["ErrorMessage"]!);
        Assert.StartsWith("Курсът е копиран.", (string)controller.TempData["SuccessMessage"]!);
    }

    [Fact]
    public void TheMessageAfterCopying_NamesTheBankSection_AndCountsWhatWasLeftOut()
    {
        Assert.DoesNotContain("Не са копирани", CourseCopyLabels.Done(Copied()));
        Assert.EndsWith("Не са копирани: 1 елемент.", CourseCopyLabels.Done(Copied(notAllowed: "Файл")));

        var message = CourseCopyLabels.Done(Copied(unavailable: 2, section: "Въпроси от „Дроби“", notAllowed: "Файл"));
        Assert.Contains("раздел Въпроси от „Дроби“.", message);
        Assert.EndsWith("Не са копирани: 3 елемента.", message);
    }
}
