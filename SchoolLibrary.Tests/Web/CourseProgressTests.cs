using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

public class CourseProgressTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    private static CourseProgressWork Work(GradebookColumnKind kind, GradebookState state, int? item = 4, bool awaits = false,
        bool draft = false, DateTime? due = null) =>
        new(new GradebookColumn(kind, 3, "Име", null, false, null, due, true, null, 0), item, new GradebookCell(state), awaits, draft, true);

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    public async Task Index_IsOfTheSignedInUser_AndRefusesAsTheServiceSays(ServiceError error, Type expected)
    {
        var service = new Mock<ICourseProgressService>();
        service.Setup(s => s.GetAsync(5, It.Is<ResourceViewer>(v => v.UserId == "s1")))
            .ReturnsAsync(ServiceResult<CourseProgress>.Failure(error, "x"));

        Assert.IsType(expected, await new CourseProgressController(service.Object).WithUser("s1", Roles.Student).Index(5));
        Assert.NotNull(typeof(CourseProgressController).GetCustomAttribute<AuthorizeAttribute>());
    }

    [Theory]
    [InlineData(GradebookColumnKind.Exam, 4, "Quizzes/CourseExam/3/9/4")]
    [InlineData(GradebookColumnKind.Exam, null, "Quizzes/CourseExam/3//")]
    [InlineData(GradebookColumnKind.Assignment, 4, "Assignments/Details/3/9/4")]
    public void Link_HasTheCourse_OnlyWhileTheItemIsVisible(GradebookColumnKind kind, int? item, string expected)
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.Action(It.IsAny<UrlActionContext>())).Returns((UrlActionContext c) =>
        {
            var v = new Microsoft.AspNetCore.Routing.RouteValueDictionary(c.Values);
            return $"{c.Controller}/{c.Action}/{v["id"]}/{v["course"]}/{v["courseItem"]}";
        });

        Assert.Equal(expected, CourseProgressLabels.Link(url.Object, 9, Work(kind, GradebookState.NotStarted, item)));
    }

    [Fact]
    public void State_SaysWhereTheStudentIs()
    {
        Assert.Null(CourseProgressLabels.State(Work(GradebookColumnKind.Exam, GradebookState.Graded)));
        Assert.Equal("предаден, резултатът още не е обявен", CourseProgressLabels.State(Work(GradebookColumnKind.Exam, GradebookState.Waiting, awaits: true)));
        Assert.Equal("предадено, чака проверка", CourseProgressLabels.State(Work(GradebookColumnKind.Assignment, GradebookState.Waiting)));
        Assert.Equal("започнато, но непредадено", CourseProgressLabels.State(Work(GradebookColumnKind.Assignment, GradebookState.Missing, draft: true)));
        Assert.Equal("пропуснат", CourseProgressLabels.State(Work(GradebookColumnKind.Exam, GradebookState.Missing)));
        foreach (var state in Enum.GetValues<GradebookState>().Except([GradebookState.Graded]))
        {
            Assert.False(string.IsNullOrEmpty(CourseProgressLabels.State(Work(GradebookColumnKind.Assignment, state))));
        }
    }

    [Fact]
    public void ToDo_SaysUntilWhen()
    {
        var future = Now.AddDays(1);
        var past = Now.AddDays(-1);

        Assert.Equal("отворен за решаване", CourseProgressLabels.ToDo(Work(GradebookColumnKind.Exam, GradebookState.NotStarted), Now));
        Assert.Equal("започнат, може да продължи", CourseProgressLabels.ToDo(Work(GradebookColumnKind.Exam, GradebookState.InProgress), Now));
        Assert.Equal("върнато за поправка", CourseProgressLabels.ToDo(Work(GradebookColumnKind.Assignment, GradebookState.Returned, due: past), Now));
        Assert.Equal("без краен срок", CourseProgressLabels.ToDo(Work(GradebookColumnKind.Assignment, GradebookState.NotStarted), Now));
        Assert.Equal("започнато · до " + AssignmentLabels.Time(future),
            CourseProgressLabels.ToDo(Work(GradebookColumnKind.Assignment, GradebookState.NotStarted, draft: true, due: future), Now));
        Assert.Equal($"срокът мина на {AssignmentLabels.Time(past)}, приема се със закъснение",
            CourseProgressLabels.ToDo(Work(GradebookColumnKind.Assignment, GradebookState.Missing, due: past), Now));
    }
}
