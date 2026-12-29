using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Comments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The lesson path on the pages of its steps: which bar a page gets and where the stops lead.</summary>
public class LessonPathTests
{
    private static readonly LessonStep Video = new(1, 2, LessonStepKind.Resource, 10, "Видео", "i", "Видео", null);
    private static readonly LessonStep Practice = new(2, 3, LessonStepKind.Quiz, 20, "Упражнение", "i", "Упражнение", "Реши всички");
    private static readonly LessonStep Exam = new(3, 4, LessonStepKind.Exam, 30, "Изпит", "i", "Изпит", null);
    private static readonly LessonStep Gone = new(4, 5, LessonStepKind.Resource, 40, "Недостъпен ресурс", "i", "Недостъпен", null, IsAvailable: false);

    private static LessonPath Path(bool canEdit = false) => new(7, "Дроби", "i", canEdit, new[] { Video, Practice, Exam, Gone });
    private static LessonPathBarModel Bar(bool canEdit = false, int? courseId = null, int? courseItemId = null) =>
        new(Path(canEdit), 1, courseId, courseItemId);

    // A URL helper that writes the action, the controller and the route values, so the links can be compared
    private static IUrlHelper Url()
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.Action(It.IsAny<UrlActionContext>())).Returns((UrlActionContext c) =>
        {
            var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary(c.Values);
            var query = string.Join("&", values.Where(v => v.Value != null).Select(v => $"{v.Key}={v.Value}"));
            return $"/{c.Controller}/{c.Action}?{query}";
        });
        return url.Object;
    }

    [Fact]
    public void ForStep_OnlyForAStepOfTheLesson()
    {
        var bar = LessonPathBarModel.ForStep(Path(), LessonStepKind.Quiz, 20);

        Assert.NotNull(bar);
        Assert.Equal(3, bar.Current);
        Assert.Equal("Реши всички", bar.CurrentStep!.Note);
        Assert.Same(Video, bar.Previous);
        Assert.Same(Exam, bar.Next);
        Assert.Null(LessonPathBarModel.ForStep(Path(), LessonStepKind.Resource, 20));   // same id, other kind
        Assert.Null(LessonPathBarModel.ForStep(Path(), LessonStepKind.Resource, 40));   // unavailable
        Assert.Null(LessonPathBarModel.ForStep(null, LessonStepKind.Resource, 10));     // lesson hidden or missing
    }

    [Fact]
    public void Links_CarryTheLesson_AndAnExamNeverItsCode()
    {
        var url = Url();

        Assert.Equal("/Resources/Details?id=10&lesson=7", LessonLinks.Step(url, Bar(), Video));
        Assert.Equal("/Quizzes/Solve?id=20&lesson=7", LessonLinks.Step(url, Bar(), Practice));
        Assert.Equal("/Quizzes/Exam?lesson=7&exam=30", LessonLinks.Step(url, Bar(), Exam));
        Assert.Equal("/Exams/Details?id=30&lesson=7", LessonLinks.Step(url, Bar(canEdit: true), Exam));
        Assert.Null(LessonLinks.Step(url, Bar(), Gone));
        Assert.Equal("/Resources/Details?id=7", LessonLinks.Lesson(url, Bar()));
        Assert.Equal("q:20", LessonLinks.Key(Practice));
    }

    [Fact]
    public void Links_CarryCourseContext_WhenLessonIsInACourse()
    {
        var url = Url();
        var bar = Bar(courseId: 5, courseItemId: 42);

        Assert.Contains("course=5", LessonLinks.Step(url, bar, Video)!);
        Assert.Contains("courseItem=42", LessonLinks.Step(url, bar, Video)!);
        Assert.Contains("course=5", LessonLinks.Lesson(url, bar)!);
        Assert.Contains("courseItem=42", LessonLinks.Lesson(url, bar)!);
    }

    [Fact]
    public void Links_NoCourseParams_WhenNotInACourse()
    {
        var url = Url();
        var bar = Bar();

        Assert.DoesNotContain("course=", LessonLinks.Step(url, bar, Video)!);
        Assert.DoesNotContain("courseItem=", LessonLinks.Step(url, bar, Video)!);
        Assert.DoesNotContain("course=", LessonLinks.Lesson(url, bar)!);
    }

    // ---------- practice quiz opened from a lesson ----------

    private readonly Mock<IQuizService> _quizzes = new();
    private readonly Mock<ILessonService> _lessons = new();

    private QuizzesController Quizzes() => new QuizzesController(_quizzes.Object).WithUser(null);

    [Fact]
    public async Task Solve_FromALesson_ShowsItsPath_AndNotForAQuizOutsideIt()
    {
        _quizzes.Setup(s => s.GetPracticeSetAsync(It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<ResourceViewer?>()))
            .ReturnsAsync(ServiceResult<PracticeSet>.Success(new PracticeSet(new Quiz { Id = 20 }, new List<Question>())));
        _lessons.Setup(l => l.GetPathAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(Path());

        var inLesson = Assert.IsType<ViewResult>(await Quizzes().Solve(20, 7, _lessons.Object));
        var outside = Assert.IsType<ViewResult>(await Quizzes().Solve(21, 7, _lessons.Object));
        var plain = Assert.IsType<ViewResult>(await Quizzes().Solve(20));

        Assert.Equal(3, Assert.IsType<LessonPathBarModel>(inLesson.ViewData["LessonPath"]).Current);
        Assert.Null(outside.ViewData["LessonPath"]);
        Assert.Null(plain.ViewData["LessonPath"]);
    }

    [Fact]
    public async Task Solve_Post_FromALesson_KeepsThePathOnTheResult()
    {
        _quizzes.Setup(s => s.GradePracticeAsync(20, It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<IReadOnlyDictionary<int, SubmittedAnswer>>(), It.IsAny<IReadOnlyDictionary<int, int>?>(), It.IsAny<ResourceViewer?>()))
            .ReturnsAsync(ServiceResult<QuizResult>.Success(new QuizResult(new Quiz { Id = 20 }, 1, 1, new List<QuestionResult>())));
        _lessons.Setup(l => l.GetPathAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(Path());

        var view = Assert.IsType<ViewResult>(await Quizzes().Solve(20, questionIds: null, answers: null, lesson: 7, lessons: _lessons.Object));

        Assert.Equal("Result", view.ViewName);
        Assert.Equal(3, Assert.IsType<LessonPathBarModel>(view.ViewData["LessonPath"]).Current);
    }

    // ---------- class exam opened from a lesson ----------

    private static ServiceResult<ExamEntry> Entry(int? examId) =>
        ServiceResult<ExamEntry>.Success(new ExamEntry("ABC123", "Изпит", "5А", 20, true, examId));

    [Fact]
    public async Task Exam_FromALesson_ShowsItsPath_AndCarriesItInTheForm()
    {
        _lessons.Setup(l => l.GetPathAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(Path());

        var inLesson = Assert.IsType<ViewResult>(await Quizzes().Exam(7, 30, lessons: _lessons.Object));
        var otherExam = Assert.IsType<ViewResult>(await Quizzes().Exam(7, 31, lessons: _lessons.Object));

        Assert.Equal(4, Assert.IsType<LessonPathBarModel>(inLesson.ViewData["LessonPath"]).Current);
        var form = Assert.IsType<ExamCodeViewModel>(inLesson.Model);
        Assert.Equal((7, 30), (form.Lesson, form.LessonExam));
        Assert.Null(otherExam.ViewData["LessonPath"]);
        Assert.Null(Assert.IsType<ExamCodeViewModel>(otherExam.Model).Lesson);
    }

    [Fact]
    public async Task Exam_Post_KeepsThePath_OnlyForTheCodeOfTheLessonsExam()
    {
        _lessons.Setup(l => l.GetPathAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(Path());
        _quizzes.Setup(s => s.FindExamAsync("ABC123")).ReturnsAsync(Entry(30));
        _quizzes.Setup(s => s.FindExamAsync("OTHER1")).ReturnsAsync(Entry(99));

        var same = Assert.IsType<ViewResult>(await Quizzes().Exam(new ExamCodeViewModel { Code = "ABC123", Lesson = 7, LessonExam = 30 }, _lessons.Object));
        var other = Assert.IsType<ViewResult>(await Quizzes().Exam(new ExamCodeViewModel { Code = "OTHER1", Lesson = 7, LessonExam = 30 }, _lessons.Object));

        Assert.Equal("ExamStudent", same.ViewName);
        Assert.Equal(4, Assert.IsType<LessonPathBarModel>(same.ViewData["LessonPath"]).Current);
        Assert.Equal(7, Assert.IsType<ExamEntryViewModel>(same.Model).Lesson);
        Assert.Null(other.ViewData["LessonPath"]);
        Assert.Null(Assert.IsType<ExamEntryViewModel>(other.Model).Lesson);
    }

    [Fact]
    public async Task ExamStudent_RefusedStart_KeepsThePath()
    {
        _lessons.Setup(l => l.GetPathAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(Path());
        _quizzes.Setup(s => s.FindExamAsync("ABC123")).ReturnsAsync(Entry(30));
        _quizzes.Setup(s => s.StartExamAsync("ABC123", "Иван", "5", It.IsAny<IReadOnlyCollection<Guid>>()))
            .ReturnsAsync(ServiceResult<QuizAttempt>.Failure(ServiceError.Conflict, "зает номер"));

        var view = Assert.IsType<ViewResult>(await Quizzes().ExamStudent(
            new ExamEntryViewModel { Code = "ABC123", StudentName = "Иван", StudentNumber = "5", Lesson = 7, LessonExam = 30 }, _lessons.Object));

        Assert.Equal(4, Assert.IsType<LessonPathBarModel>(view.ViewData["LessonPath"]).Current);
    }

    [Fact]
    public async Task ExamDetails_FromALesson_ShowsItsPathToTheTeacher()
    {
        var exams = new Mock<SchoolLibrary.Services.Exams.IExamAssignmentService>();
        var exam = new ExamAssignment { Id = 30, Code = "ABC123", Quiz = new Quiz { Title = "Изпит" }, SchoolClass = new SchoolClass { Name = "5А", OwnerId = "t1" } };
        exams.Setup(s => s.GetResultsAsync(30, "t1", false, 1, It.IsAny<int>())).ReturnsAsync(ServiceResult<SchoolLibrary.Services.Exams.ExamResults>.Success(
            new SchoolLibrary.Services.Exams.ExamResults(exam, new PagedResult<QuizAttempt>(new List<QuizAttempt>(), 0, 1, 50))));
        var scales = new Mock<SchoolLibrary.Services.Exams.IGradeScaleService>();
        scales.Setup(s => s.GetForOwnerAsync(It.IsAny<string?>())).ReturnsAsync(new List<SchoolLibrary.Services.Exams.GradeScaleListItem>());
        _lessons.Setup(l => l.GetPathAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(Path(canEdit: true));
        ExamsController Controller() => new ExamsController(Mock.Of<SchoolLibrary.Services.Exams.ISchoolClassService>(), exams.Object, scales.Object)
            .WithUser("t1", new[] { SchoolLibrary.Data.Constants.Roles.Teacher });

        ExamDetailsViewModel Model(IActionResult r) => Assert.IsType<ExamDetailsViewModel>(Assert.IsType<ViewResult>(r).Model);

        Assert.Equal(4, Model(await Controller().Details(30, lesson: 7, lessons: _lessons.Object)).LessonPath!.Current);
        Assert.Null(Model(await Controller().Details(30, lessons: _lessons.Object)).LessonPath);
    }

    // ---------- resource opened from a lesson ----------

    [Fact]
    public async Task ResourceDetails_FromALesson_ShowsItsPath()
    {
        var resources = new Mock<IResourceService>();
        var comments = new Mock<ICommentService>();
        resources.Setup(r => r.GetDetailsAsync(10, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 10, Kind = ResourceKind.External });
        resources.Setup(r => r.GetDetailsAsync(11, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 11, Kind = ResourceKind.External });
        comments.Setup(c => c.GetForResourceAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(new PagedResult<Comment>(new List<Comment>(), 0, 1, 10));
        _lessons.Setup(l => l.GetPathAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(Path());
        ResourcesController Controller() => new ResourcesController(resources.Object, Mock.Of<IResourceUploadService>(),
            Mock.Of<SchoolLibrary.Services.Storage.IFileStorage>(), Mock.Of<SchoolLibrary.Services.Markdown.IMarkdownRenderer>(),
            Mock.Of<SchoolLibrary.Services.Categories.ICategoryService>(), Mock.Of<SchoolLibrary.Services.GradeLevels.IGradeLevelService>(),
            Mock.Of<SchoolLibrary.Services.Licenses.ILicenseService>(), Mock.Of<SchoolLibrary.Services.Favorites.IFavoriteService>(),
            comments.Object, Mock.Of<SchoolLibrary.Services.Reading.IReadingPositionService>(),
            Mock.Of<SchoolLibrary.Services.Reading.IBookmarkService>(), Mock.Of<SchoolLibrary.Services.Reading.IHighlightService>()).WithUser(null);

        LessonPathBarModel? PathOf(IActionResult r) => Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(r).Model).LessonPath;

        Assert.Equal(2, PathOf(await Controller().Details(10, lesson: 7, lessons: _lessons.Object))!.Current);
        Assert.Null(PathOf(await Controller().Details(11, lesson: 7, lessons: _lessons.Object)));
        Assert.Null(PathOf(await Controller().Details(10, lessons: _lessons.Object)));
        Assert.Null(PathOf(await Controller().Details(10, lesson: 0, lessons: _lessons.Object)));
    }
}
