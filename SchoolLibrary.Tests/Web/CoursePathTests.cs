using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Comments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The course bar on the pages of a course's items: which page gets it and where "Назад/Напред" lead.</summary>
public class CoursePathTests
{
    // Topic 1: a video, a practice, an item no longer available; topic 2: a course exam and a document
    private static readonly CourseItemView Video = new(101, CourseItemKind.Resource, 10, "Видео", "i", "Видео", null);
    private static readonly CourseItemView Practice = new(102, CourseItemKind.Quiz, 20, "Упражнение", "i", "Упражнение", "Реши всички");
    private static readonly CourseItemView Gone = new(103, CourseItemKind.Resource, 40, "Недостъпен", "i", "Ресурс", null, IsAvailable: false);
    private static readonly CourseItemView Exam = new(201, CourseItemKind.Exam, 30, "Изпит", "i", "Изпит", null, IsCourseExam: true);
    private static readonly CourseItemView Document = new(202, CourseItemKind.Resource, 50, "Документ", "i", "Документ", null);

    private static readonly CourseTopicView First = new(1, 1, "Дроби", null, false, new[] { Video, Practice, Gone });
    private static readonly CourseTopicView Second = new(2, 2, "Проценти", null, false, new[] { Exam, Document });

    private static CourseView Course(CourseViewerRole role = CourseViewerRole.Student, bool contentVisible = true) =>
        new(7, "Математика", null, CourseAccess.Private, role, "Учител", null, new List<string>(), new List<string>(),
            false, false, contentVisible, false, false, false, false,
            contentVisible ? new[] { First, Second } : Array.Empty<CourseTopicView>());

    // A URL helper that writes the action, the controller and the route values, so the links can be compared
    private static IUrlHelper Url()
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.Action(It.IsAny<UrlActionContext>())).Returns((UrlActionContext c) =>
        {
            var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary(c.Values);
            var query = string.Join("&", values.Where(v => v.Value != null).Select(v => $"{v.Key}={v.Value}"));
            return $"/{c.Controller}/{c.Action}?{query}" + (c.Fragment != null ? "#" + c.Fragment : "");
        });
        return url.Object;
    }

    // ---------- the bar ----------

    [Fact]
    public void ForItem_OnlyForAnItemOfTheCourse_PointingToThePage()
    {
        var bar = CoursePathBarModel.ForItem(Course(), 102, CourseItemKind.Quiz, 20);

        Assert.NotNull(bar);
        Assert.Same(First, bar.Topic);
        Assert.Equal("Реши всички", bar.Item.Note);
        Assert.Equal((2, 5), (bar.Position, bar.Count));
        Assert.Null(CoursePathBarModel.ForItem(Course(), 102, CourseItemKind.Quiz, 21));       // the item points elsewhere
        Assert.Null(CoursePathBarModel.ForItem(Course(), 102, CourseItemKind.Resource, 20));   // same id, other kind
        Assert.Null(CoursePathBarModel.ForItem(Course(), 103, CourseItemKind.Resource, 40));   // no longer available
        Assert.Null(CoursePathBarModel.ForItem(Course(), 999, CourseItemKind.Quiz, 20));       // not in the course
        Assert.Null(CoursePathBarModel.ForItem(Course(), null, CourseItemKind.Quiz, 20));
        Assert.Null(CoursePathBarModel.ForItem(null, 102, CourseItemKind.Quiz, 20));
    }

    [Fact]
    public void ForItem_NoBar_WhenTheViewerDoesNotSeeTheContent()
    {
        Assert.Null(CoursePathBarModel.ForItem(Course(CourseViewerRole.Visitor, contentVisible: false), 102, CourseItemKind.Quiz, 20));
    }

    [Fact]
    public void PreviousAndNext_GoThroughTheWholeCourse_SkippingWhatCannotBeOpened()
    {
        Assert.Equal(102, CoursePathBarModel.ForTarget(Course(), CourseItemKind.Quiz, 20)!.Item.Id);
        Assert.Null(CoursePathBarModel.ForTarget(Course(), CourseItemKind.Assignment, 20));   // same id, other kind
        Assert.Null(CoursePathBarModel.ForTarget(null, CourseItemKind.Quiz, 20));

        var practice = CoursePathBarModel.ForItem(Course(), 102, CourseItemKind.Quiz, 20)!;
        var exam = CoursePathBarModel.ForItem(Course(), 201, CourseItemKind.Exam, 30)!;
        var video = CoursePathBarModel.ForItem(Course(), 101, CourseItemKind.Resource, 10)!;
        var document = CoursePathBarModel.ForItem(Course(), 202, CourseItemKind.Resource, 50)!;

        Assert.Same(Video, practice.Previous!.Item);
        // The unavailable item is skipped and the next topic follows
        Assert.Same(Exam, practice.Next!.Item);
        Assert.Same(Second, practice.Next.Topic);
        Assert.Same(Practice, exam.Previous!.Item);
        Assert.Same(First, exam.Previous.Topic);
        Assert.Null(video.Previous);
        Assert.Null(document.Next);
        Assert.Equal(5, document.Position);
    }

    [Fact]
    public void Links_CarryTheCourseAndTheItem()
    {
        var url = Url();
        var course = Course();

        Assert.Equal("/Resources/Details?id=10&course=7&courseItem=101", CourseLinks.Item(url, course, Video));
        Assert.Equal("/Quizzes/Solve?id=20&course=7&courseItem=102", CourseLinks.Item(url, course, Practice));
        Assert.Equal("/Quizzes/CourseExam?id=30&course=7&courseItem=201", CourseLinks.Item(url, course, Exam));
        // The teacher manages the exam, without the bar
        Assert.Equal("/Exams/Details?id=30", CourseLinks.Item(url, Course(CourseViewerRole.Owner), Exam));
        Assert.Null(CourseLinks.Item(url, course, Gone));
        Assert.Equal("/Courses/Topic?id=2&courseId=7", CourseLinks.Topic(url, course, Second));
        Assert.Equal("/Courses/EditTopic?id=2&courseId=7", CourseLinks.TopicEditor(url, course, Second));
    }

    [Fact]
    public void TopicLink_KeepsThePreviewAndItsGroup()
    {
        var preview = Course() with { IsPreview = true };

        Assert.Equal("/Courses/Topic?id=2&courseId=7&preview=true", CourseLinks.Topic(Url(), preview, Second));
        Assert.Equal("/Courses/Topic?id=2&courseId=7&preview=true&group=4",
            CourseLinks.Topic(Url(), preview with { PreviewGroup = new CourseGroupView(4, "А") }, Second));
    }

    [Fact]
    public async Task LoadAsync_AsksNothing_WithoutACourseInTheAddress()
    {
        var courses = new Mock<ICourseService>(MockBehavior.Strict);

        Assert.Null(await CoursePathBarModel.LoadAsync(courses.Object, null, 102, CourseItemKind.Quiz, 20, ResourceViewer.Anonymous));
        Assert.Null(await CoursePathBarModel.LoadAsync(courses.Object, 7, null, CourseItemKind.Quiz, 20, ResourceViewer.Anonymous));
        Assert.Null(await CoursePathBarModel.LoadAsync(courses.Object, 0, 102, CourseItemKind.Quiz, 20, ResourceViewer.Anonymous));
        Assert.Null(await CoursePathBarModel.LoadAsync(null, 7, 102, CourseItemKind.Quiz, 20, ResourceViewer.Anonymous));
    }

    [Fact]
    public async Task LoadAsync_NoBar_ForACourseTheViewerCannotSee()
    {
        var courses = new Mock<ICourseService>();
        courses.Setup(c => c.GetAsync(7, It.IsAny<ResourceViewer>(), null)).ReturnsAsync((CourseView?)null);

        Assert.Null(await CoursePathBarModel.LoadAsync(courses.Object, 7, 102, CourseItemKind.Quiz, 20, ResourceViewer.Anonymous));
    }

    // ---------- the pages ----------

    private readonly Mock<IQuizService> _quizzes = new();
    private readonly Mock<ICourseService> _courses = new();

    public CoursePathTests()
    {
        _courses.Setup(c => c.GetAsync(7, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(Course());
    }

    private QuizzesController Quizzes(string? userId = null) => new QuizzesController(_quizzes.Object).WithUser(userId);

    private static CoursePathBarModel? BarOf(ViewResult view) => view.ViewData[CoursePathBarModel.ViewDataKey] as CoursePathBarModel;

    [Fact]
    public async Task Solve_FromACourse_ShowsTheBar_AndNotForAnotherQuiz()
    {
        _quizzes.Setup(s => s.GetPracticeSetAsync(It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<ResourceViewer?>()))
            .ReturnsAsync(ServiceResult<PracticeSet>.Success(new PracticeSet(new Quiz { Id = 20 }, new List<Question>())));

        var inCourse = Assert.IsType<ViewResult>(await Quizzes().Solve(20, course: 7, courseItem: 102, courses: _courses.Object));
        var otherQuiz = Assert.IsType<ViewResult>(await Quizzes().Solve(21, course: 7, courseItem: 102, courses: _courses.Object));
        var plain = Assert.IsType<ViewResult>(await Quizzes().Solve(20, courses: _courses.Object));

        Assert.Same(Practice, BarOf(inCourse)!.Item);
        Assert.Null(BarOf(otherQuiz));
        Assert.Null(BarOf(plain));
    }

    [Fact]
    public async Task Solve_ForAMember_KeepsTheBarOnTheRun()
    {
        var practice = new Mock<IPracticeService>();
        var run = new PracticeRun(5, new Quiz { Id = 20 }, PracticeKind.Full, new List<Question>(),
            new Dictionary<int, SubmittedAnswer>(), new Dictionary<int, int>(), DateTime.UtcNow, DateTime.UtcNow, null, null);
        practice.Setup(p => p.GetOrStartAsync(20, "s1")).ReturnsAsync(ServiceResult<PracticeRun>.Success(run));

        var view = Assert.IsType<ViewResult>(await Quizzes("s1").Solve(20, practice: practice.Object,
            course: 7, courseItem: 102, courses: _courses.Object));

        Assert.Same(Practice, BarOf(view)!.Item);
    }

    [Fact]
    public async Task Solve_Post_KeepsTheBarOnTheResult()
    {
        _quizzes.Setup(s => s.GradePracticeAsync(20, It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<IReadOnlyDictionary<int, SubmittedAnswer>>(), It.IsAny<IReadOnlyDictionary<int, int>?>(), It.IsAny<ResourceViewer?>()))
            .ReturnsAsync(ServiceResult<QuizResult>.Success(new QuizResult(new Quiz { Id = 20 }, 1, 1, new List<QuestionResult>())));

        var view = Assert.IsType<ViewResult>(await Quizzes().Solve(20, questionIds: null, answers: null,
            course: 7, courseItem: 102, courses: _courses.Object));

        Assert.Equal("Result", view.ViewName);
        Assert.Same(Practice, BarOf(view)!.Item);
    }

    [Fact]
    public async Task Solve_Post_OfAMember_AndRestart_RedirectWithTheCourse()
    {
        var practice = new Mock<IPracticeService>();
        practice.Setup(p => p.SubmitAsync(5, "s1", It.IsAny<IReadOnlyDictionary<int, SubmittedAnswer>>(), It.IsAny<IReadOnlyDictionary<int, int>?>()))
            .ReturnsAsync(ServiceResult<QuizResult>.Success(new QuizResult(new Quiz { Id = 20 }, 1, 1, new List<QuestionResult>())));
        practice.Setup(p => p.RestartAsync(20, "s1", PracticeKind.Full))
            .ReturnsAsync(ServiceResult<PracticeRun>.Failure(ServiceError.Conflict, "без отговори"));

        var submitted = Assert.IsType<RedirectToActionResult>(await Quizzes("s1").Solve(20, questionIds: null, answers: null,
            session: 5, practice: practice.Object, course: 7, courseItem: 102));
        var restarted = Assert.IsType<RedirectToActionResult>(await Quizzes("s1").Restart(20, practice: practice.Object, course: 7, courseItem: 102));

        foreach (var redirect in new[] { submitted, restarted })
        {
            Assert.Equal("Solve", redirect.ActionName);
            Assert.Equal((7, 102), ((int?)redirect.RouteValues!["course"], (int?)redirect.RouteValues["courseItem"]));
        }
    }

    [Fact]
    public async Task CourseExam_FromTheCourse_ShowsTheBar()
    {
        var exams = new Mock<ICourseExamService>();
        exams.Setup(e => e.GetEntryAsync(30, "s1")).ReturnsAsync(ServiceResult<CourseExamEntry>.Success(
            new CourseExamEntry(30, "Изпит", 7, "Математика", null, null, true, false, null, false, false)));

        var inCourse = Assert.IsType<ViewResult>(await Quizzes("s1").CourseExam(30, exams.Object, 7, 201, _courses.Object));
        var wrongItem = Assert.IsType<ViewResult>(await Quizzes("s1").CourseExam(30, exams.Object, 7, 102, _courses.Object));

        Assert.Same(Exam, BarOf(inCourse)!.Item);
        Assert.Same(Second, BarOf(inCourse)!.Topic);
        Assert.Null(BarOf(wrongItem));
    }

    [Fact]
    public async Task StartCourseExam_Refused_GoesBackWithTheCourse()
    {
        var exams = new Mock<ICourseExamService>();
        exams.Setup(e => e.StartAsync(30, "s1")).ReturnsAsync(ServiceResult<QuizAttempt>.Failure(ServiceError.Conflict, "затворен"));

        var redirect = Assert.IsType<RedirectToActionResult>(await Quizzes("s1").StartCourseExam(30, exams.Object, 7, 201));

        Assert.Equal("CourseExam", redirect.ActionName);
        Assert.Equal((7, 201), ((int?)redirect.RouteValues!["course"], (int?)redirect.RouteValues["courseItem"]));
    }

    [Fact]
    public async Task ResourceDetails_FromACourse_ShowsTheBar()
    {
        var resources = new Mock<IResourceService>();
        var comments = new Mock<ICommentService>();
        resources.Setup(r => r.GetDetailsAsync(10, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 10, Kind = ResourceKind.External });
        comments.Setup(c => c.GetForResourceAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(new PagedResult<Comment>(new List<Comment>(), 0, 1, 10));
        ResourcesController Controller() => new ResourcesController(resources.Object, Mock.Of<IResourceUploadService>(),
            Mock.Of<SchoolLibrary.Services.Storage.IFileStorage>(), Mock.Of<SchoolLibrary.Services.Markdown.IMarkdownRenderer>(),
            Mock.Of<SchoolLibrary.Services.Categories.ICategoryService>(), Mock.Of<SchoolLibrary.Services.GradeLevels.IGradeLevelService>(),
            Mock.Of<SchoolLibrary.Services.Licenses.ILicenseService>(), Mock.Of<SchoolLibrary.Services.Favorites.IFavoriteService>(),
            comments.Object, Mock.Of<SchoolLibrary.Services.Reading.IReadingPositionService>(),
            Mock.Of<SchoolLibrary.Services.Reading.IBookmarkService>(), Mock.Of<SchoolLibrary.Services.Reading.IHighlightService>()).WithUser(null);

        CoursePathBarModel? PathOf(IActionResult r) => Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(r).Model).CoursePath;

        Assert.Same(Video, PathOf(await Controller().Details(10, course: 7, courseItem: 101, courses: _courses.Object))!.Item);
        Assert.Null(PathOf(await Controller().Details(10, course: 7, courseItem: 202, courses: _courses.Object)));
        Assert.Null(PathOf(await Controller().Details(10, courses: _courses.Object)));
    }
}
