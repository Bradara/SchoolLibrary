using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Web;

public class PracticesControllerTests
{
    private readonly Mock<IPracticeService> _practice = new();

    private PracticesController Controller() => new PracticesController(_practice.Object).WithUser("student-1");

    private void Returns(DateTime? archivedOn)
        => _practice.Setup(p => p.GetRunAsync(9, "student-1")).ReturnsAsync(ServiceResult<PracticeRun>.Success(
            new PracticeRun(9, new Quiz { Id = 5 }, PracticeKind.Full, new List<Question>(), new Dictionary<int, SubmittedAnswer>(),
                new Dictionary<int, int>(), DateTime.UtcNow, DateTime.UtcNow, null, null, ArchivedOn: archivedOn)));

    [Fact]
    public async Task Index_ShowsTheRunsOfTheSignedInUser()
    {
        var list = new PagedResult<PracticeQuizItem>(new List<PracticeQuizItem>(), 0, 1, 10);
        _practice.Setup(p => p.GetOwnAsync("student-1", 2, 10)).ReturnsAsync(list);

        Assert.Same(list, Assert.IsType<ViewResult>(await Controller().Index(2)).Model);
    }

    [Fact]
    public async Task Details_OfAnArchivedRun_ShowsIt()
    {
        Returns(DateTime.UtcNow);

        Assert.IsType<PracticeRun>(Assert.IsType<ViewResult>(await Controller().Details(9)).Model);
    }

    [Fact]
    public async Task Details_OfTheCurrentRun_OpensThePractice()
    {
        Returns(null);

        var redirect = Assert.IsType<RedirectToActionResult>(await Controller().Details(9));

        Assert.Equal(("Solve", "Quizzes"), (redirect.ActionName, redirect.ControllerName));
        Assert.Equal(5, redirect.RouteValues!["id"]);
    }

    [Fact]
    public async Task Details_OfSomeoneElsesRun_IsNotFound()
    {
        _practice.Setup(p => p.GetRunAsync(9, "student-1"))
            .ReturnsAsync(ServiceResult<PracticeRun>.Failure(ServiceError.NotFound, "Няма."));

        Assert.IsType<NotFoundResult>(await Controller().Details(9));
    }
}
