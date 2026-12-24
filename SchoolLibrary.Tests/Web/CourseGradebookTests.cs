using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

public class CourseGradebookTests
{
    private static readonly GradebookColumn Exam =
        new(GradebookColumnKind.Exam, 3, "Изпит", "Тема", false, ExamGrading.Default, null, true, 4.5m, 0);
    private static readonly GradebookColumn Homework =
        new(GradebookColumnKind.Assignment, 7, "Домашно", null, false, ExamGrading.Formula(Data.Enums.GradingMethod.TwoPlusFour), null, true, null, 1);

    private readonly Mock<ICourseGradebookService> _service = new();

    private static GradebookCell Graded(decimal points, decimal? mark, bool late = false) =>
        new(GradebookState.Graded, 11, points, 10, mark, late);

    private static CourseGradebook Book() => new(new Course { Id = 5, Title = "Курс" }, [Exam, Homework],
    [
        new GradebookRow("a", "Ана", true, [Graded(9, 6), Graded(5, 4)], 5),
        new GradebookRow("b", "Борис", true, [Graded(3, 3), new GradebookCell(GradebookState.Missing)], 3)
    ]);

    private CourseGradebookController Controller(ServiceResult<CourseGradebook> result)
    {
        _service.Setup(s => s.GetAsync(5, It.Is<ResourceViewer>(v => v.UserId == "t1"))).ReturnsAsync(result);
        return new CourseGradebookController(_service.Object).WithUser("t1", Roles.Teacher);
    }

    [Fact]
    public void ThePageNeedsASignedInUser() =>
        Assert.NotNull(typeof(CourseGradebookController).GetCustomAttribute<AuthorizeAttribute>());

    [Fact]
    public async Task Index_IsNotFoundOrForbidden_AsTheServiceSays()
    {
        Assert.IsType<NotFoundResult>(await Controller(ServiceResult<CourseGradebook>.Failure(ServiceError.NotFound, "x")).Index(5));
        Assert.IsType<ForbidResult>(await Controller(ServiceResult<CourseGradebook>.Failure(ServiceError.Forbidden, "x")).Index(5));
    }

    [Theory]
    [InlineData(null, null, 2)]
    [InlineData(GradebookColumnKind.Exam, GradebookColumnKind.Exam, 1)]
    [InlineData((GradebookColumnKind)99, null, 2)]
    public async Task Index_ShowsWhatIsChosen_AndKeepsTheCounts(GradebookColumnKind? show, GradebookColumnKind? expected, int columns)
    {
        var view = Assert.IsType<ViewResult>(await Controller(ServiceResult<CourseGradebook>.Success(Book())).Index(5, show));

        var model = Assert.IsType<GradebookPageViewModel>(view.Model);
        Assert.Equal((expected, columns), (model.Show, model.Shown.Columns.Count));
        Assert.Equal([2, 1, 1], new[] { model.CountOf(null), model.CountOf(GradebookColumnKind.Exam), model.CountOf(GradebookColumnKind.Assignment) });
    }

    private static CourseGradebook GroupBook()
    {
        var (a, b) = (new CourseGroupView(1, "А", 1), new CourseGroupView(2, "Б", 1));
        var none = new GradebookCell(GradebookState.NotForStudent);
        return new(new Course { Id = 5, Title = "Курс" }, [Exam, Homework],
        [
            new GradebookRow("a", "Ана", true, [Graded(9, 6), Graded(5, 4)], 5, a),
            new GradebookRow("b", "Борис", true, [none, Graded(3, 3)], 3, b),
            new GradebookRow("c", "Вяра", true, [none, new GradebookCell(GradebookState.Waiting, 4)], null)
        ], [a, b]);
    }

    [Theory]
    [InlineData(null, null, "a b c", 2, null)]
    [InlineData(1, 1, "a", 2, 4.0)]
    [InlineData(2, 2, "b", 1, 3.0)]
    [InlineData(CourseGradebook.NoGroup, 0, "c", 1, null)]
    [InlineData(99, null, "a b c", 2, null)]
    public async Task Index_ShowsOneGroup_WithoutWhatIsNotForIt(int? group, int? expected, string rows, int columns, double? average)
    {
        var view = Assert.IsType<ViewResult>(await Controller(ServiceResult<CourseGradebook>.Success(GroupBook())).Index(5, null, group));

        var model = Assert.IsType<GradebookPageViewModel>(view.Model);
        Assert.Equal((expected, rows, columns), (model.Group, string.Join(' ', model.Shown.Rows.Select(r => r.UserId)), model.Shown.Columns.Count));
        Assert.Equal(columns, model.CountOf(null));
        if (expected != null)
        {
            Assert.Equal((decimal?)average, model.Shown.Columns[^1].Average);
            Assert.Equal(expected == 0 ? 1 : 0, model.Shown.Columns[^1].Waiting);
        }
    }

    [Fact]
    public void ACourseWithoutGroups_HasNoGroupToChoose() => Assert.Null(Book().KnownGroup(CourseGradebook.NoGroup));

    [Fact]
    public async Task Export_IsOfTheChosenGroup()
    {
        var file = Assert.IsType<FileContentResult>(
            await Controller(ServiceResult<CourseGradebook>.Success(GroupBook())).Export(5, GradebookColumnKind.Exam, 1));

        var text = System.Text.Encoding.UTF8.GetString(file.FileContents);
        Assert.StartsWith("Изпити - Курс - група А - ", file.FileDownloadName);
        Assert.Contains("Ана;А;", text);
        Assert.DoesNotContain("Борис", text);
    }

    [Fact]
    public async Task Export_IsNotFoundOrForbidden_AsTheServiceSays()
    {
        Assert.IsType<NotFoundResult>(await Controller(ServiceResult<CourseGradebook>.Failure(ServiceError.NotFound, "x")).Export(5));
        Assert.IsType<ForbidResult>(await Controller(ServiceResult<CourseGradebook>.Failure(ServiceError.Forbidden, "x")).Export(5));
    }

    [Theory]
    [InlineData(null, "Дневник", true, true)]
    [InlineData(GradebookColumnKind.Assignment, "Задания", false, true)]
    [InlineData((GradebookColumnKind)99, "Дневник", true, true)]
    [InlineData(GradebookColumnKind.Exam, "Изпити", true, false)]
    public async Task Export_GivesWhatThePageShows(GradebookColumnKind? show, string name, bool exam, bool homework)
    {
        var file = Assert.IsType<FileContentResult>(await Controller(ServiceResult<CourseGradebook>.Success(Book())).Export(5, show));

        var text = System.Text.Encoding.UTF8.GetString(file.FileContents);
        Assert.Equal((exam, homework), (text.Contains("Изпит — оценка"), text.Contains("Домашно — оценка")));
        Assert.Equal("text/csv; charset=utf-8", file.ContentType);
        Assert.StartsWith(name + " - Курс - ", file.FileDownloadName);
    }

    [Fact]
    public void Only_KeepsTheCellsOfTheColumns_AndTheirAverage()
    {
        var homework = Book().Only(GradebookColumnKind.Assignment);

        Assert.Equal([Homework], homework.Columns);
        Assert.Equal([4m, null], homework.Rows.Select(r => r.Average));
        Assert.Equal(GradebookState.Missing, Assert.Single(homework.Rows[1].Cells).State);
        var book = Book();
        Assert.Same(book, book.Only(null));
    }

    [Theory]
    [InlineData(GradebookColumnKind.Exam, GradebookState.Graded, "Exams/Attempt/11/")]
    [InlineData(GradebookColumnKind.Exam, GradebookState.InProgress, "Exams/Live/11/")]
    [InlineData(GradebookColumnKind.Assignment, GradebookState.Waiting, "Assignments/Review/7/a")]
    public void ACell_LeadsToTheStudentsWork(GradebookColumnKind kind, GradebookState state, string expected)
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.Action(It.IsAny<UrlActionContext>())).Returns((UrlActionContext c) =>
        {
            var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary(c.Values);
            return $"{c.Controller}/{c.Action}/{values["id"]}/{values["student"]}";
        });
        var cell = new GradebookCellModel(kind == GradebookColumnKind.Exam ? Exam : Homework, new GradebookCell(state, 11), Book().Rows[0]);

        Assert.Equal(expected, cell.Link(url.Object));
    }

    [Fact]
    public void ACell_IsReadAloudWhole()
    {
        var row = Book().Rows[0];

        Assert.Equal("Ана, Домашно: оценка 4,20, 5,5 / 10 точки, закъсняло", new GradebookCellModel(Homework, Graded(5.5m, 4.2m, true), row).AriaLabel);
        Assert.Equal("Ана, Изпит: 5 / 10 точки", new GradebookCellModel(Exam, Graded(5, null), row).AriaLabel);
        Assert.Equal("Ана, Домашно: за проверка", new GradebookCellModel(Homework, new GradebookCell(GradebookState.Waiting, 1), row).AriaLabel);
    }

    [Fact]
    public void Labels_CoverEveryState()
    {
        Assert.Equal("4,50", GradebookText.Average(4.5m));
        foreach (var state in Enum.GetValues<GradebookState>().Except([GradebookState.NotStarted, GradebookState.Graded]))
        {
            Assert.False(string.IsNullOrEmpty(GradebookText.State(state)));
        }

        Assert.Null(GradebookText.State(GradebookState.NotStarted));
        Assert.Equal("text-bg-danger", GradebookLabels.StateClass(GradebookState.Missing));
        Assert.Equal("text-bg-warning", GradebookLabels.StateClass(GradebookState.Waiting));
    }
}
