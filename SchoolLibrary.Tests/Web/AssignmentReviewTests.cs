using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The teacher's side of the handed-in work.</summary>
public class AssignmentReviewTests
{
    private readonly Mock<IReviewService> _reviews = new(MockBehavior.Strict);
    private readonly ICourseService _courses = Mock.Of<ICourseService>();
    private readonly AssignmentsController _controller =
        new AssignmentsController(Mock.Of<IAssignmentService>()).WithUser("t1", Roles.Teacher);

    private void Shows(string? next = "s2") =>
        _reviews.Setup(r => r.GetAsync(5, "s1", It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult<ReviewView>.Success(new ReviewView(
            new Assignment { Id = 5, Title = "Домашно", MaxPoints = 10 }, "s1", "Ана Т",
            [new AssignmentSubmission { Id = 9, Status = SubmissionStatus.Graded, Points = 7.5m, Comment = "Добре" }], true, next, 1)));

    private void Grades(decimal? points, ServiceResult result) =>
        _reviews.Setup(r => r.GradeAsync(5, "s1", 9, points, "К", It.IsAny<ResourceViewer>())).ReturnsAsync(result);

    private Task<IActionResult> Post(string? points, bool giveBack = false, bool next = false) =>
        _controller.Review(5, "s1", 9, points, "К", giveBack, next, 3, 7, _reviews.Object, _courses);

    [Fact]
    public async Task Review_ShowsTheSavedPoints_OrNotFound()
    {
        Shows();
        var page = Assert.IsType<ReviewPageModel>(Assert.IsType<ViewResult>(await _controller.Review(5, "s1", null, null, _reviews.Object, _courses)).Model);
        Assert.Equal(("7,5", "Добре", null), (page.Points, page.Comment, page.Error));

        _reviews.Setup(r => r.GetAsync(5, "", It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult<ReviewView>.Failure(ServiceError.NotFound, "Няма"));
        Assert.IsType<NotFoundResult>(await _controller.Review(5, null, null, null, _reviews.Object, _courses));
    }

    [Theory]
    [InlineData(false, "s2", "s1")]
    [InlineData(true, "s2", "s2")]
    [InlineData(true, null, "s1")]
    public async Task Grade_AcceptsAComma_AndGoesOnWhenAsked(bool next, string? waiting, string expected)
    {
        Shows(waiting);
        Grades(7.5m, ServiceResult.Success());

        var redirect = Assert.IsType<RedirectToActionResult>(await Post("7,5", next: next));

        Assert.Equal([5, expected, 3, 7], new[] { "id", "student", "course", "courseItem" }.Select(k => redirect.RouteValues![k]));
        Assert.Equal("Ана Т: 7,5 от 10 точки.", _controller.TempDataText("SuccessMessage"));
    }

    [Theory]
    [InlineData("седем", "число")]
    [InlineData("70", "Твърде много")]
    public async Task ARefusedGrade_KeepsWhatWasTyped(string points, string error)
    {
        Shows();
        Grades(70, ServiceResult.Failure(ServiceError.Invalid, "Твърде много"));

        var page = Assert.IsType<ReviewPageModel>(Assert.IsType<ViewResult>(await Post(points)).Model);

        Assert.Equal((points, "К"), (page.Points, page.Comment));
        Assert.Contains(error, page.Error);
    }

    [Fact]
    public async Task GiveBack_IgnoresThePoints()
    {
        Shows();
        _reviews.Setup(r => r.ReturnAsync(5, "s1", 9, "К", It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        Assert.IsType<RedirectToActionResult>(await Post("не е число", giveBack: true));
        Assert.Contains("върнато за поправка", _controller.TempDataText("SuccessMessage"));
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    public async Task ThoseWithoutTheRight_AreRefused(ServiceError error, Type expected)
    {
        Grades(null, ServiceResult.Failure(error, "Не"));
        Assert.IsType(expected, await Post(null));
    }
}
