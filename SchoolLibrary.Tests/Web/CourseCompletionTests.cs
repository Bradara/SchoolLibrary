using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>What a student has done in a course, on the pages: the mark, the bar and the contents.</summary>
public class CourseCompletionTests
{
    private static readonly CourseItemView Video = new(101, CourseItemKind.Resource, 10, "Видео", "i", "Видео", null);
    private static readonly CourseTopicView Topic = new(1, 1, "Тема", null, false, new[] { Video });

    private static readonly CourseView Course = new(7, "Математика", null, CourseAccess.Private, CourseViewerRole.Student, "Учител", null,
        new List<string>(), new List<string>(), false, false, true, false, false, false, false, new[] { Topic });

    private static readonly CourseCompletion Completion = new(new HashSet<int> { 101 }, [new CourseStep(Topic, Video)], null, null, true);

    private readonly Mock<ICourseCompletionService> _completion = new();
    private readonly Mock<ICourseService> _courses = new();

    private CourseProgressController Controller() =>
        new CourseProgressController(Mock.Of<ICourseProgressService>()).WithUser("s1", Roles.Student);

    [Fact]
    public async Task SetDone_IsOfTheSignedInUser_AndGoesBackToTheMaterialInTheCourse()
    {
        _completion.Setup(c => c.SetDoneAsync(7, 101, false, It.Is<ResourceViewer>(v => v.UserId == "s1"))).ReturnsAsync(ServiceResult.Success());
        _courses.Setup(c => c.GetAsync(7, It.IsAny<ResourceViewer>(), null)).ReturnsAsync(Course);

        var redirect = Assert.IsType<RedirectToActionResult>(await Controller().SetDone(7, 101, false, _completion.Object, _courses.Object));

        Assert.Equal(("Resources", "Details", 10, 7, 101), (redirect.ControllerName, redirect.ActionName,
            redirect.RouteValues!["id"], redirect.RouteValues["course"], redirect.RouteValues["courseItem"]));
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    public async Task SetDone_RefusesAsTheServiceSays(ServiceError error, Type expected)
    {
        _completion.Setup(c => c.SetDoneAsync(7, 101, true, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Failure(error, "x"));

        Assert.IsType(expected, await Controller().SetDone(7, 101, true, _completion.Object, _courses.Object));
    }

    [Fact]
    public async Task TheBar_BringsWhatIsDone_ToTheContents()
    {
        var viewer = TestViewers.Student("s1");
        _completion.Setup(c => c.OpenedAsync(Course, 101, "s1")).ReturnsAsync(Completion);
        var bar = CoursePathBarModel.ForItem(Course, 101, CourseItemKind.Resource, 10);

        var opened = await CoursePathBarModel.OpenedAsync(bar, _completion.Object, viewer);

        Assert.Same(Completion, opened!.Completion);
        Assert.Same(Completion, CourseContentsModel.For(opened)!.Completion);
        Assert.Null(await CoursePathBarModel.OpenedAsync(null, _completion.Object, viewer));
        Assert.Same(bar, await CoursePathBarModel.OpenedAsync(bar, null, viewer));
    }

    [Fact]
    public void Contents_SayThatATopicIsLocked()
    {
        var locked = Topic with { IsLocked = true, ShownFrom = DateTime.UtcNow.AddDays(1) };

        Assert.EndsWith(" · заключена", CourseContentsModel.Hint(locked));
        Assert.StartsWith("показва се от ", CourseContentsModel.Hint(locked));
    }

    [Fact]
    public void VisibleFromModel_OffersTheLockOnlyForAnOrdinaryTopic()
    {
        Assert.Equal((true, true), Of(VisibleFromModel.For(Course, Topic with { IsLocked = true })));
        Assert.Equal((false, false), Of(VisibleFromModel.For(Course, Topic with { IsAnnouncements = true })));
        Assert.Equal((false, false), Of(VisibleFromModel.For(Course, Topic, Video)));

        static (bool, bool) Of(VisibleFromModel model) => (model.CanLock, model.IsLocked);
    }

    [Fact]
    public void TheMark_IsNamedByTheKind() =>
        Assert.Equal(["Разгледано", "Решено", "Предаден", "Предадено"],
            new[] { CourseItemKind.Resource, CourseItemKind.Quiz, CourseItemKind.Exam, CourseItemKind.Assignment }.Select(CourseLabels.Done));
}
