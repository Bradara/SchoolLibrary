using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Tests.Web;

public class CourseAnnouncementsControllerTests
{
    private readonly Mock<ICourseAnnouncementService> _service = new();

    private CourseAnnouncementsController Controller() =>
        new CourseAnnouncementsController(_service.Object).WithUser("t1", Roles.Teacher);

    [Fact]
    public async Task EachAction_GoesBackToTheAnnouncements_WithAMessage()
    {
        _service.Setup(s => s.AddAsync(5, "Т", It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult<int>.Success(1));
        _service.Setup(s => s.UpdateAsync(1, "Т", It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        _service.Setup(s => s.DeleteAsync(1, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        foreach (var act in new Func<CourseAnnouncementsController, Task<IActionResult>>[]
            { c => c.Add(5, 12, "Т"), c => c.Update(1, 5, 12, "Т"), c => c.Delete(1, 5, 12) })
        {
            var controller = Controller();
            var redirect = Assert.IsType<RedirectToActionResult>(await act(controller));
            Assert.Equal("announcements", redirect.Fragment);
            Assert.Equal(("EditTopic", (object?)12, (object?)5), (redirect.ActionName, redirect.RouteValues!["id"], redirect.RouteValues["courseId"]));
            Assert.NotNull(controller.TempData["SuccessMessage"]);
        }
    }

    [Fact]
    public async Task Errors_AreNotFound_Forbidden_OrAMessage()
    {
        _service.SetupSequence(s => s.DeleteAsync(1, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.NotFound, "Няма"))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Forbidden, "Не"))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Conflict, "Архив"));
        var controller = Controller();

        Assert.IsType<NotFoundResult>(await controller.Delete(1, 5, 12));
        Assert.IsType<ForbidResult>(await controller.Delete(1, 5, 12));
        Assert.IsType<RedirectToActionResult>(await controller.Delete(1, 5, 12));
        Assert.Equal("Архив", controller.TempData["ErrorMessage"]);
    }
}
