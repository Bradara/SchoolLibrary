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
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.GradeLevels;
using SchoolLibrary.Services.Licenses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The course page actions, the content editor and the member page.</summary>
public class CourseEditorControllersTests
{
    private readonly Mock<ICourseService> _courses = new();
    private readonly Mock<ICourseMembershipService> _members = new();
    private readonly Mock<ICourseCatalogService> _catalog = new();
    private readonly Mock<ICategoryService> _categories = new();
    private readonly Mock<IGradeLevelService> _gradeLevels = new();
    private readonly Mock<ILicenseService> _licenses = new();

    public CourseEditorControllersTests()
    {
        _categories.Setup(c => c.GetOptionsAsync()).ReturnsAsync(new List<Category>());
        _gradeLevels.Setup(g => g.GetAllAsync()).ReturnsAsync(new List<GradeLevel>());
        _licenses.Setup(l => l.GetOptionsAsync()).ReturnsAsync(new List<License>());
    }

    private CoursesController Courses(string? userId = "t1", params string[] roles) =>
        new CoursesController(_catalog.Object, _courses.Object, _categories.Object, _gradeLevels.Object)
            .WithUser(userId, roles.Length == 0 ? new[] { Roles.Teacher } : roles);

    private CourseContentController Content() => new CourseContentController(_courses.Object).WithUser("t1", Roles.Teacher);

    private CourseMembersController Members(string userId = "t1") =>
        new CourseMembersController(_members.Object).WithUser(userId, Roles.Teacher);

    private static CourseView View(int id = 5, CourseViewerRole role = CourseViewerRole.Owner, params CourseTopicView[] topics) =>
        new(id, "Курс", null, CourseAccess.Private, role, "Учител", null, new List<string>(), new List<string>(),
            false, false, true, true, true, true, false, topics);

    private static void AssertBackTo(IActionResult result, int courseId, string? fragment)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Courses", redirect.ControllerName);
        Assert.Equal("Content", redirect.ActionName);
        Assert.Equal(courseId, redirect.RouteValues!["id"]);
        Assert.Equal(fragment, redirect.Fragment);
    }

    private static void AssertBackToTopic(IActionResult result, int topicId, string? fragment)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(("Courses", "EditTopic"), (redirect.ControllerName, redirect.ActionName));
        Assert.Equal((topicId, 5), (redirect.RouteValues!["id"], redirect.RouteValues["courseId"]));
        Assert.Equal(fragment, redirect.Fragment);
    }

    // ---------- The course page ----------

    [Fact]
    public async Task Details_PassesThePreview()
    {
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), new CoursePreview(null))).ReturnsAsync(View() with { IsPreview = true });

        var result = await Courses().Details(5, preview: true);

        Assert.True(Assert.IsType<CourseView>(Assert.IsType<ViewResult>(result).Model).IsPreview);
    }

    private static CourseTopicView TopicWithPractice() =>
        new(1, 1, "Дроби", null, false, new List<CourseItemView>
        {
            new(10, CourseItemKind.Quiz, 3, "Дроби", "bi-card-checklist", "Упражнение", null),
            new(11, CourseItemKind.Resource, 4, "Урок", "bi-mortarboard", "Урок", null)
        });

    [Fact]
    public async Task Details_GivesAStudentTheirPracticeProgress()
    {
        var practice = new Mock<IPracticeService>();
        var progress = new Dictionary<int, PracticeProgress> { [3] = new(false, 80, 90, 2) };
        practice.Setup(p => p.GetProgressAsync("s1", It.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 3 }))))
            .ReturnsAsync(progress);
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null))
            .ReturnsAsync(View(role: CourseViewerRole.Student, topics: TopicWithPractice()));

        var result = Assert.IsType<ViewResult>(await Courses("s1", Roles.Student).Details(5, practice: practice.Object));

        Assert.Same(progress, result.ViewData[CoursesController.PracticeProgressKey]);
    }

    [Fact]
    public async Task Details_AsksNoProgress_ForTheCoursesTeachers_OrAGuest()
    {
        var practice = new Mock<IPracticeService>(MockBehavior.Strict);
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null))
            .ReturnsAsync(View(topics: TopicWithPractice()));

        await Courses().Details(5, practice: practice.Object);
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null))
            .ReturnsAsync(View(role: CourseViewerRole.Guest, topics: TopicWithPractice()));
        var guest = Assert.IsType<ViewResult>(await Courses(null).Details(5, practice: practice.Object));

        Assert.Null(guest.ViewData[CoursesController.PracticeProgressKey]);
    }

    [Fact]
    public async Task Content_IsForThoseWhoEdit_OthersGoToTheCourse()
    {
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(View(topics: TopicWithPractice()));
        Assert.Equal(5, Assert.IsType<CourseView>(Assert.IsType<ViewResult>(await Courses().Content(5)).Model).Id);

        // A student, and the teacher of an archived course
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(View() with { CanEditContent = false });
        var redirect = Assert.IsType<RedirectToActionResult>(await Courses("s1", Roles.Student).Content(5));
        Assert.Equal(("Details", (object?)5), (redirect.ActionName, redirect.RouteValues!["id"]));

        Assert.IsType<NotFoundResult>(await Courses().Content(6));
    }

    [Fact]
    public async Task EditTopic_IsForThoseWhoEdit_OthersGoToTheTopic()
    {
        var course = View(topics: TopicWithPractice());
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(course);

        var model = Assert.IsType<CourseTopicModel>(Assert.IsType<ViewResult>(await Courses().EditTopic(1, 5)).Model);
        Assert.True(model.Edits);
        Assert.Equal(1, model.Topic.Id);

        Assert.IsType<NotFoundResult>(await Courses().EditTopic(99, 5));   // a topic of another course
        Assert.IsType<NotFoundResult>(await Courses().EditTopic(1, 6));    // a course the viewer does not see

        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(course with { CanEditContent = false });
        var redirect = Assert.IsType<RedirectToActionResult>(await Courses("s1", Roles.Student).EditTopic(1, 5));
        Assert.Equal(("Topic", (object?)1, (object?)5), (redirect.ActionName, redirect.RouteValues!["id"], redirect.RouteValues["courseId"]));
    }

    [Fact]
    public async Task EditTopic_LoadsTheAnnouncements_OnlyForTheirTopic()
    {
        var announcements = new Mock<ICourseAnnouncementService>();
        announcements.Setup(a => a.GetForAsync(It.IsAny<CourseView>())).ReturnsAsync(new List<CourseAnnouncementView>());
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(View(topics:
            new[] { new CourseTopicView(2, 0, "Обявления", null, false, new List<CourseItemView>(), true), TopicWithPractice() }));

        async Task<CourseTopicModel> Edit(int id) =>
            Assert.IsType<CourseTopicModel>(Assert.IsType<ViewResult>(await Courses().EditTopic(id, 5, announcements.Object)).Model);

        Assert.NotNull((await Edit(2)).Announcements);
        Assert.Null((await Edit(1)).Announcements);
    }

    [Fact]
    public void AnItem_KnowsWhetherItIsAtAnEnd()
    {
        var topic = TopicWithPractice();
        var list = new CourseTopicModel(View(topics: topic), topic, 0);

        Assert.Equal((true, false), (new CourseItemModel(list, topic.Items[0]).IsFirst, new CourseItemModel(list, topic.Items[0]).IsLast));
        Assert.Equal((false, true), (new CourseItemModel(list, topic.Items[1]).IsFirst, new CourseItemModel(list, topic.Items[1]).IsLast));
    }

    [Fact]
    public void TopicCard_CountsTheKinds_AndShowsTheFirstPictures()
    {
        CourseItemView Item(int id, string label, bool available = true) =>
            new(id, CourseItemKind.Resource, id, "х", "bi-" + label, label, null, IsAvailable: available);
        var topic = new CourseTopicView(1, 1, "Дроби", null, false,
            [Item(1, "Недостъпно", false), Item(2, "Видео"), Item(3, "PDF"), Item(4, "Видео"), Item(5, "Урок")]);

        var card = new TopicCardModel(new CourseTopicModel(View(topics: topic), topic, 0));

        Assert.Equal(new[] { 2, 3, 4 }, card.Shown.Select(i => i.Id));
        Assert.Equal("Видео: 2, PDF: 1, Урок: 1", card.KindsText);
        Assert.Null(new TopicCardModel(new CourseTopicModel(View(), topic with { Items = [] }, 0)).KindsText);
    }

    [Fact]
    public void TopicCard_SaysWhatWaits()
    {
        var topic = new CourseTopicView(1, 1, "Дроби", null, false,
        [
            new(1, CourseItemKind.Quiz, 3, "У", "i", "Упражнение", null), new(2, CourseItemKind.Quiz, 4, "У", "i", "Упражнение", null),
            new(3, CourseItemKind.Assignment, 7, "З", "i", "Задание", null), new(4, CourseItemKind.Assignment, 8, "З", "i", "Задание", null),
            new(5, CourseItemKind.Assignment, 9, "З", "i", "Задание", null)
        ]);
        var student = new TopicCardModel(new CourseTopicModel(View(role: CourseViewerRole.Student, topics: topic), topic, 0,
            new Dictionary<int, PracticeProgress> { [3] = new(true, null, null, 0), [4] = new(false, 80, 80, 1) },
            Submissions: new Dictionary<int, SubmissionState>
            {
                [7] = new(true, null, null, 10), [8] = new(true, SubmissionStatus.Returned, null, 10), [9] = new(false, SubmissionStatus.Submitted, null, 10)
            }));

        Assert.Equal((2, 1, 0), (student.Started, student.Returned, student.Waiting));

        var teacher = new TopicCardModel(new CourseTopicModel(View(topics: topic), topic, 0, WaitingWork: new Dictionary<int, int> { [7] = 2, [9] = 3 }));
        Assert.Equal(5, teacher.Waiting);
    }

    [Fact]
    public void TheTopic_ShowsProgressOnlyForPractisedPractices()
    {
        var topic = TopicWithPractice();
        var model = new CourseTopicModel(View(role: CourseViewerRole.Student, topics: topic), topic, 0,
            new Dictionary<int, PracticeProgress> { [3] = new(true, null, null, 0), [4] = new(false, 50, 50, 1) });

        Assert.True(model.ProgressOf(topic.Items[0])!.InProgress);
        // The resource with id 4 is not a practice, whatever the dictionary says
        Assert.Null(model.ProgressOf(topic.Items[1]));
        Assert.Null(new CourseTopicModel(model.Course, topic, 0).ProgressOf(topic.Items[0]));
    }

    [Fact]
    public async Task Edit_Get_FillsTheForm()
    {
        _courses.Setup(c => c.GetSettingsAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseInput>.Success(new CourseInput("Курс", "Опис", CourseAccess.Open, 2, new[] { 3 }, new[] { 4 })));

        var result = await Courses().Edit(5, _licenses.Object);

        var model = Assert.IsType<CourseFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(("Курс", CourseAccess.Open, 2), (model.Title, model.Access, model.LicenseId));
        Assert.Equal(new[] { 3 }, model.SelectedCategoryIds);
        Assert.Equal(new[] { 4 }, model.SelectedGradeLevelIds);
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    [InlineData(ServiceError.Conflict, typeof(RedirectToActionResult))]
    public async Task Edit_Get_Refused(ServiceError error, Type expected)
    {
        _courses.Setup(c => c.GetSettingsAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseInput>.Failure(error, "Не."));

        Assert.IsType(expected, await Courses().Edit(5, _licenses.Object));
    }

    [Fact]
    public async Task Edit_Post_SavesAndGoesBack()
    {
        _courses.Setup(c => c.UpdateAsync(5, It.IsAny<CourseInput>(), It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        var result = await Courses().Edit(5, _licenses.Object, new CourseFormViewModel { Title = "Нов" });

        Assert.Equal("Details", Assert.IsType<RedirectToActionResult>(result).ActionName);
    }

    [Fact]
    public async Task Edit_Post_InvalidStaysOnTheForm()
    {
        _courses.Setup(c => c.UpdateAsync(5, It.IsAny<CourseInput>(), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Invalid, "Изберете лиценз."));
        var controller = Courses();

        var result = await controller.Edit(5, _licenses.Object, new CourseFormViewModel { Title = "Нов" });

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task Archive_ShowsTheOutcome()
    {
        _courses.Setup(c => c.SetArchivedAsync(5, true, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        var controller = Courses();

        var result = await controller.Archive(5, true);

        Assert.Equal("Details", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal("Курсът е архивиран.", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Delete_Get_OnlyForThoseWhoManage()
    {
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(View(role: CourseViewerRole.Teacher) with { CanManage = false });

        Assert.IsType<ForbidResult>(await Courses().Delete(5));
    }

    [Fact]
    public async Task Delete_Get_ShowsWhatGoesWithTheCourse()
    {
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(View());
        _courses.Setup(c => c.GetOwnContentAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseOwnContent>.Success(new CourseOwnContent(2, 1, false)));

        var model = Assert.IsType<CourseDeleteViewModel>(Assert.IsType<ViewResult>(await Courses().Delete(5)).Model);

        Assert.Equal(new CourseOwnContent(2, 1, false), model.Own);
        Assert.Equal(5, model.Course.Id);
    }

    [Fact]
    public async Task Delete_Post_ConflictIsAMessage()
    {
        _courses.Setup(c => c.DeleteAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Conflict, "Има собствени материали."));
        var controller = Courses();

        var result = await controller.DeleteConfirmed(5);

        Assert.Equal("Details", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal("Има собствени материали.", controller.TempDataText("ErrorMessage"));
    }

    [Fact]
    public async Task Delete_Post_GoesToTheList()
    {
        _courses.Setup(c => c.DeleteAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await Courses().DeleteConfirmed(5)).ActionName);
    }

    [Fact]
    public async Task Join_SaysWhenItWaits()
    {
        _members.Setup(m => m.JoinAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseJoinResult>.Success(new CourseJoinResult(5, IsPending: true)));
        var controller = Courses("s1", Roles.Student);

        await controller.Join(_members.Object, 5);

        Assert.Contains("заявката", controller.TempDataText("SuccessMessage"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Leave_GoesToTheList()
    {
        _members.Setup(m => m.LeaveAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await Courses("s1", Roles.Student).Leave(_members.Object, 5)).ActionName);
    }

    [Fact]
    public async Task Enroll_OpensTheCourse()
    {
        _members.Setup(m => m.JoinByCodeAsync("abcd2345", It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseJoinResult>.Success(new CourseJoinResult(9, false)));

        var result = await Courses("s1", Roles.Student).Enroll(_members.Object, new CourseEnrollViewModel { Code = "abcd2345" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(9, redirect.RouteValues!["id"]);
    }

    [Fact]
    public async Task Enroll_WrongCodeStaysOnTheForm()
    {
        _members.Setup(m => m.JoinByCodeAsync("NOPE", It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseJoinResult>.Failure(ServiceError.NotFound, "Няма курс с този код."));
        var controller = Courses("s1", Roles.Student);

        var result = await controller.Enroll(_members.Object, new CourseEnrollViewModel { Code = "NOPE" });

        Assert.IsType<ViewResult>(result);
        Assert.Contains("Няма курс с този код.", controller.ModelState[string.Empty]!.Errors.Select(e => e.ErrorMessage));
    }

    [Fact]
    public void Enroll_Get_TakesTheCodeFromTheLink()
    {
        var result = Courses("s1", Roles.Student).Enroll("ABCD2345");

        Assert.Equal("ABCD2345", Assert.IsType<CourseEnrollViewModel>(Assert.IsType<ViewResult>(result).Model).Code);
    }

    // ---------- The content editor ----------

    [Fact]
    public async Task AddTopic_GoesToTheNewTopic()
    {
        _courses.Setup(c => c.AddTopicAsync(5, new CourseTopicInput("Дроби", null), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<int>.Success(12));

        AssertBackTo(await Content().AddTopic(5, "Дроби", null), 5, "topic-12");
    }

    [Fact]
    public async Task AddTopic_InvalidShowsTheMessage()
    {
        _courses.Setup(c => c.AddTopicAsync(5, It.IsAny<CourseTopicInput>(), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Invalid, "Въведете име на темата."));
        var controller = Content();

        AssertBackTo(await controller.AddTopic(5, "", null), 5, "new-topic");
        Assert.Equal("Въведете име на темата.", controller.TempDataText("ErrorMessage"));
    }

    [Fact]
    public async Task MoveItem_BackToTheItem()
    {
        _courses.Setup(c => c.MoveItemAsync(7, -1, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        AssertBackToTopic(await Content().MoveItem(7, 5, -1, topicPage: 12), 12, "item-7");
        AssertBackTo(await Content().MoveItem(7, 5, -1), 5, "item-7");
    }

    [Fact]
    public async Task AnItemThatLeavesTheTopic_KeepsTheTeacherThere()
    {
        _courses.Setup(c => c.MoveItemToTopicAsync(7, 13, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        _courses.Setup(c => c.RemoveItemAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        AssertBackToTopic(await Content().MoveItemToTopic(7, 5, topicId: 13, topicPage: 12), 12, "items");
        AssertBackToTopic(await Content().RemoveItem(7, 5, topicPage: 12), 12, "items");
    }

    [Fact]
    public async Task SetTopicHidden_BackToThePageItCameFrom()
    {
        _courses.Setup(c => c.SetTopicHiddenAsync(12, true, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        AssertBackTo(await Content().SetTopicHidden(12, 5, true), 5, "topic-12");
        AssertBackToTopic(await Content().SetTopicHidden(12, 5, true, topicPage: 12), 12, null);
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    public async Task Editing_RefusedAsSuch(ServiceError error, Type expected)
    {
        _courses.Setup(c => c.SetItemHiddenAsync(7, true, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Failure(error, "Не."));

        Assert.IsType(expected, await Content().SetItemHidden(7, 5, true));
    }

    [Fact]
    public async Task SetVisibleFrom_SaysWhenItWillShow()
    {
        var ahead = DateTime.Now.AddDays(2);
        var past = DateTime.Now.AddDays(-2);
        _courses.Setup(c => c.SetTopicVisibleFromAsync(12, ahead, It.IsAny<ResourceViewer>(), true)).ReturnsAsync(ServiceResult.Success());
        _courses.Setup(c => c.SetItemVisibleFromAsync(7, past, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        var (topic, item) = (Content(), Content());

        AssertBackToTopic(await topic.SetTopicVisibleFrom(12, 5, ahead, showLocked: true), 12, null);
        AssertBackToTopic(await item.SetItemVisibleFrom(7, 5, past, topicPage: 12), 12, "item-7");

        Assert.Equal($"Темата ще се покаже на учениците на {ahead:dd.MM.yyyy HH:mm}.", topic.TempDataText("SuccessMessage"));
        Assert.Equal("Избраният час вече е минал, затова елементът се показва веднага.", item.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task SetVisibleFrom_WithoutATime_ChangesNothing()
    {
        var controller = Content();

        AssertBackToTopic(await controller.SetTopicVisibleFrom(12, 5, null), 12, null);
        AssertBackTo(await controller.SetItemVisibleFrom(7, 5, null), 5, "item-7");

        Assert.Equal("Изберете дата и час.", controller.TempDataText("ErrorMessage"));
        _courses.VerifyNoOtherCalls();
    }

    [Fact]
    public void VisibleFromModel_ShowsTheTimeAsTheTeacherTypedIt()
    {
        var typed = new DateTime(2027, 1, 12, 8, 0, 0);
        var model = new VisibleFromModel(true, 5, 12, 12, false, typed.ToUniversalTime());

        Assert.Equal("2027-01-12T08:00", model.InputValue);
        Assert.Equal(("SetTopicVisibleFrom", "SetTopicHidden", "topic-from-12"), (model.TimeAction, model.HiddenAction, model.InputId));
        Assert.Null((model with { ShownFrom = null }).InputValue);
    }

    [Fact]
    public async Task Add_ParsesTheTicks()
    {
        List<CourseTarget>? sent = null;
        _courses.Setup(c => c.AddItemsAsync(12, It.IsAny<IEnumerable<CourseTarget>>(), It.IsAny<ResourceViewer>()))
            .Callback<int, IEnumerable<CourseTarget>, ResourceViewer>((_, t, _) => sent = t.ToList())
            .ReturnsAsync(ServiceResult<int>.Success(3));
        var controller = Content();

        var result = await controller.Add(12, 5, new List<string> { "r:1", "q:2", "e:3" });

        AssertBackToTopic(result, 12, "items");
        Assert.Equal(new[] { new CourseTarget(CourseItemKind.Resource, 1), new CourseTarget(CourseItemKind.Quiz, 2), new CourseTarget(CourseItemKind.Exam, 3) }, sent);
        Assert.Equal("Добавени са 3 елемента.", controller.TempDataText("SuccessMessage"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("x:1")]
    [InlineData("r:-4")]
    public async Task Add_NothingOrForgedTicks_BackToThePicker(string? value)
    {
        var controller = Content();

        var result = await controller.Add(12, 5, value == null ? null : new List<string> { "r:1", value });

        Assert.Equal(nameof(CourseContentController.Pick), Assert.IsType<RedirectToActionResult>(result).ActionName);
        _courses.Verify(c => c.AddItemsAsync(It.IsAny<int>(), It.IsAny<IEnumerable<CourseTarget>>(), It.IsAny<ResourceViewer>()), Times.Never);
    }

    [Fact]
    public async Task Pick_TopicOfAnotherCourse_IsNotFound()
    {
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(View());

        Assert.IsType<NotFoundResult>(await Content().Pick(99, 5));
    }

    [Fact]
    public async Task Pick_ShowsTheTab()
    {
        var topic = new CourseTopicView(12, 1, "Тема", null, false, new List<CourseItemView>());
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(View(5, CourseViewerRole.Owner, topic));
        _courses.Setup(c => c.GetCandidatesAsync(12, CourseItemSource.Quizzes, "дроби", true, 2, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<PagedResult<CourseItemCandidate>>.Success(
                new PagedResult<CourseItemCandidate>(new List<CourseItemCandidate>(), 0, 2, 10)));

        var result = await Content().Pick(12, 5, CourseItemSource.Quizzes, " дроби ", true, 2);

        var model = Assert.IsType<CoursePickViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(CourseItemSource.Quizzes, model.Source);
        Assert.Equal("дроби", model.Search);
        Assert.Equal("Quizzes", model.RouteValues()["source"]);
        Assert.Equal("Lessons", model.RouteValues(CourseItemSource.Lessons)["source"]);
        Assert.False(model.RouteValues(CourseItemSource.Lessons).ContainsKey("search"));
    }

    // ---------- Groups ----------

    [Fact]
    public async Task Details_PreviewsAsAStudentOfAGroup_OnlyInAPreview()
    {
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), new CoursePreview(3))).ReturnsAsync(View() with { IsPreview = true });
        _courses.Setup(c => c.GetAsync(5, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(View());

        Assert.True(Assert.IsType<CourseView>(Assert.IsType<ViewResult>(await Courses().Details(5, true, 3)).Model).IsPreview);
        Assert.False(Assert.IsType<CourseView>(Assert.IsType<ViewResult>(await Courses().Details(5, false, 3)).Model).IsPreview);
    }

    [Fact]
    public async Task TheGroupsOfATopicAndAnItem_AreSaved_AndAWrongValueIsNotForEverybody()
    {
        var groups = new Mock<ICourseGroupService>(MockBehavior.Strict);
        groups.Setup(g => g.SetTopicGroupsAsync(12, new List<int> { 3 }, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        groups.Setup(g => g.SetItemGroupsAsync(7, new List<int>(), It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        var (topic, item, wrong) = (Content(), Content(), Content());
        wrong.ModelState.AddModelError("groupIds", "x");

        AssertBackToTopic(await topic.SetTopicGroups(12, 5, new List<int> { 3 }, groups.Object), 12, null);
        AssertBackToTopic(await item.SetItemGroups(7, 5, null, groups.Object, topicPage: 12), 12, "item-7");
        AssertBackTo(await wrong.SetItemGroups(7, 5, new List<int>(), groups.Object), 5, "item-7");

        Assert.Equal("Темата е само за избраните групи.", topic.TempDataText("SuccessMessage"));
        Assert.Equal("Елементът е за всички, които виждат темата.", item.TempDataText("SuccessMessage"));
        Assert.Equal("Изберете група от курса.", wrong.TempDataText("ErrorMessage"));
        groups.Verify(g => g.SetItemGroupsAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<ResourceViewer>()), Times.Once);
    }

    [Fact]
    public async Task TheMembersPage_ChangesTheGroups_AndGoesBackToThem()
    {
        var groups = new Mock<ICourseGroupService>(MockBehavior.Strict);
        var chosen = new Dictionary<string, int?> { ["s1"] = 3, ["s2"] = null };
        groups.Setup(g => g.AddAsync(5, "А", It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult<int>.Success(3));
        groups.Setup(g => g.RenameAsync(3, "Б", It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Failure(ServiceError.Conflict, "Има такава."));
        groups.Setup(g => g.DeleteAsync(3, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Failure(ServiceError.Forbidden, "Не."));
        groups.Setup(g => g.SetStudentsAsync(5, chosen, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult<int>.Success(1));
        var (add, rename, set, wrong) = (Members(), Members(), Members(), Members());
        wrong.ModelState.AddModelError("groups", "x");

        Assert.Equal("groups", Assert.IsType<RedirectToActionResult>(await add.AddGroup(5, "А", groups.Object)).Fragment);
        Assert.IsType<RedirectToActionResult>(await rename.RenameGroup(5, 3, "Б", groups.Object));
        Assert.IsType<ForbidResult>(await Members().DeleteGroup(5, 3, groups.Object));
        Assert.Equal("students", Assert.IsType<RedirectToActionResult>(await set.SetGroups(5, chosen, groups.Object)).Fragment);
        await wrong.SetGroups(5, chosen, groups.Object);

        Assert.Equal("Има такава.", rename.TempDataText("ErrorMessage"));
        Assert.Equal("Групата на 1 ученик е сменена.", set.TempDataText("SuccessMessage"));
        Assert.Equal("Изберете група от курса.", wrong.TempDataText("ErrorMessage"));
        groups.Verify(g => g.SetStudentsAsync(It.IsAny<int>(), It.IsAny<IReadOnlyDictionary<string, int?>>(), It.IsAny<ResourceViewer>()), Times.Once);
    }

    // ---------- Members ----------

    private static CourseMembersView MembersView(bool manageStudents = true, bool manageTeachers = true, bool transfer = false, string? code = null) =>
        new(5, "Курс", CourseViewerRole.Owner, "t1", "Учител", code, false, false, manageStudents, manageTeachers, transfer,
            new List<CourseMemberView>(), new List<CourseMemberView>(), new List<CourseMemberView>(), new List<CourseGroupView>());

    [Fact]
    public async Task Members_SearchesOnlyWithText()
    {
        _members.Setup(m => m.GetMembersAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseMembersView>.Success(MembersView()));

        var result = await Members().Index(5);

        Assert.Null(Assert.IsType<CourseMembersPageViewModel>(Assert.IsType<ViewResult>(result).Model).Candidates);
        _members.Verify(m => m.FindCandidatesAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CourseRole>(), It.IsAny<int>(), It.IsAny<ResourceViewer>()), Times.Never);
    }

    [Fact]
    public async Task Members_SearchFindsCandidates()
    {
        _members.Setup(m => m.GetMembersAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseMembersView>.Success(MembersView()));
        _members.Setup(m => m.FindCandidatesAsync(5, "иван", CourseRole.Teacher, 2, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<PagedResult<CourseCandidate>>.Success(
                new PagedResult<CourseCandidate>(new List<CourseCandidate> { new("u2", "Иван", "i@example.com", true) }, 11, 2, 10)));

        var result = await Members().Index(5, " иван ", CourseRole.Teacher, 2);

        var model = Assert.IsType<CourseMembersPageViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Single(model.Candidates!.Items);
        Assert.Equal("Teacher", model.RouteValues(3)["role"]);
    }

    [Fact]
    public async Task Members_CoTeacherCannotSearchTeachers()
    {
        _members.Setup(m => m.GetMembersAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseMembersView>.Success(MembersView(manageTeachers: false)));

        var result = await Members().Index(5, "иван", CourseRole.Teacher);

        Assert.Null(Assert.IsType<CourseMembersPageViewModel>(Assert.IsType<ViewResult>(result).Model).Candidates);
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    public async Task Members_ListRefused(ServiceError error, Type expected)
    {
        _members.Setup(m => m.GetMembersAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseMembersView>.Failure(error, "Не."));

        Assert.IsType(expected, await Members().Index(5));
    }

    [Fact]
    public async Task Members_AddCountsThem()
    {
        _members.Setup(m => m.AddMembersAsync(5, It.IsAny<IEnumerable<string>>(), CourseRole.Student, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<int>.Success(2));
        var controller = Members();

        var result = await controller.Add(5, new List<string> { "a", "b" });

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal("Добавени са 2 участници.", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Members_NotAMemberIsAMessageNotA404()
    {
        _members.Setup(m => m.RemoveMemberAsync(5, "x", It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.NotFound, "Потребителят не е член на курса."));
        var controller = Members();

        var result = await controller.Remove(5, "x");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Потребителят не е член на курса.", controller.TempDataText("ErrorMessage"));
    }

    [Fact]
    public async Task Members_UnknownCourseIsA404()
    {
        _members.Setup(m => m.SetCodeAsync(5, true, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<string?>.Failure(ServiceError.NotFound, CourseService.CourseNotFound));

        Assert.IsType<NotFoundResult>(await Members().SetCode(5, true));
    }
}
