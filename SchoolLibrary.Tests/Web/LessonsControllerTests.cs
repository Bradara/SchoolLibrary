using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

public class LessonsControllerTests
{
    private readonly Mock<ILessonService> _lessons = new();

    private LessonsController Controller(string userId = "t1") =>
        new LessonsController(_lessons.Object).WithUser(userId, Roles.Teacher);

    private static LessonPath Path(bool canEdit = true) => new(5, "Дроби", "bi-globe2", canEdit, new List<LessonStep>());

    private static ServiceResult<PagedResult<LessonCandidate>> NoCandidates() =>
        ServiceResult<PagedResult<LessonCandidate>>.Success(new PagedResult<LessonCandidate>(new List<LessonCandidate>(), 0, 1, 10));

    // ---------- Steps ----------

    [Fact]
    public async Task Steps_ForTheTeacher_ShowsThePathAndTheChosenTab()
    {
        _lessons.Setup(l => l.GetPathAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(Path());
        _lessons.Setup(l => l.GetCandidatesAsync(5, It.IsAny<ResourceViewer>(), LessonCandidateSource.Exams, "дроби", false, 2, LessonService.DefaultPageSize))
            .ReturnsAsync(NoCandidates());

        var view = Assert.IsType<ViewResult>(await Controller().Steps(5, LessonCandidateSource.Exams, "дроби", false, 2));

        var model = Assert.IsType<LessonStepsViewModel>(view.Model);
        Assert.Equal(LessonCandidateSource.Exams, model.Source);
        Assert.False(model.HasSubjectFilter);
        Assert.Equal("Дроби", model.Path.LessonTitle);
    }

    [Fact]
    public async Task Steps_NotALesson_IsNotFound_AndSomeoneElses_IsForbidden()
    {
        _lessons.Setup(l => l.GetPathAsync(1, It.IsAny<ResourceViewer>())).ReturnsAsync((LessonPath?)null);
        _lessons.Setup(l => l.GetPathAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(Path(canEdit: false));

        Assert.IsType<NotFoundResult>(await Controller().Steps(1));
        Assert.IsType<ForbidResult>(await Controller().Steps(5));
    }

    [Fact]
    public async Task Steps_UnknownTabAndLongSearch_AreTidied()
    {
        _lessons.Setup(l => l.GetPathAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(Path());
        _lessons.Setup(l => l.GetCandidatesAsync(5, It.IsAny<ResourceViewer>(), It.IsAny<LessonCandidateSource>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(NoCandidates());

        await Controller().Steps(5, (LessonCandidateSource)42, new string('а', 300));

        _lessons.Verify(l => l.GetCandidatesAsync(5, It.IsAny<ResourceViewer>(), LessonCandidateSource.Free,
            It.Is<string?>(s => s!.Length == LessonsController.MaxSearchLength), true, 1, It.IsAny<int>()), Times.Once);
    }

    // ---------- Add ----------

    [Fact]
    public async Task Add_ParsesTheValues_AndReturnsToTheSameTab()
    {
        _lessons.Setup(l => l.AddAsync(5, It.IsAny<ResourceViewer>(), It.IsAny<IEnumerable<LessonTarget>>()))
            .ReturnsAsync(ServiceResult<int>.Success(3));
        var controller = Controller();

        var result = await controller.Add(5, new[] { "r:12", "q:5", "e:3", "x:1", "r:-4", "r:abc", "r:" }, LessonCandidateSource.Quizzes, "дроби", false, 2);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(LessonsController.Steps), redirect.ActionName);
        Assert.Equal(LessonCandidateSource.Quizzes, redirect.RouteValues!["source"]);
        Assert.Equal(2, redirect.RouteValues["page"]);
        Assert.Equal("Добавени са 3 стъпки.", controller.TempDataText("SuccessMessage"));
        _lessons.Verify(l => l.AddAsync(5, It.IsAny<ResourceViewer>(), It.Is<IEnumerable<LessonTarget>>(t => t.SequenceEqual(new[]
        {
            new LessonTarget(LessonStepKind.Resource, 12),
            new LessonTarget(LessonStepKind.Quiz, 5),
            new LessonTarget(LessonStepKind.Exam, 3)
        }))), Times.Once);
    }

    [Fact]
    public async Task Add_Refused_ShowsTheMessage_AndForbiddenIsForbidden()
    {
        _lessons.Setup(l => l.AddAsync(5, It.IsAny<ResourceViewer>(), It.IsAny<IEnumerable<LessonTarget>>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете какво да добавите."));
        _lessons.Setup(l => l.AddAsync(6, It.IsAny<ResourceViewer>(), It.IsAny<IEnumerable<LessonTarget>>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Forbidden, "Нямате право."));
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.Add(5, null));
        Assert.Equal("Изберете какво да добавите.", controller.TempDataText("ErrorMessage"));
        Assert.IsType<ForbidResult>(await Controller().Add(6, new[] { "r:1" }));
    }

    // ---------- Move / Remove / SetNote ----------

    [Fact]
    public async Task Move_GoesBackToTheStep()
    {
        _lessons.Setup(l => l.MoveAsync(12, It.IsAny<ResourceViewer>(), -1)).ReturnsAsync(ServiceResult.Success());

        var redirect = Assert.IsType<RedirectToActionResult>(await Controller().Move(12, 5, -1));

        Assert.Equal(5, redirect.RouteValues!["id"]);
        Assert.Equal("step-12", redirect.Fragment);
    }

    [Fact]
    public async Task Remove_ShowsAMessage_AndRefusalsMapToHttp()
    {
        _lessons.Setup(l => l.RemoveAsync(12, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        _lessons.Setup(l => l.RemoveAsync(13, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Failure(ServiceError.NotFound, "x"));
        _lessons.Setup(l => l.RemoveAsync(14, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Failure(ServiceError.Forbidden, "x"));
        var controller = Controller();

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.Remove(12, 5));

        Assert.Equal("steps", redirect.Fragment);
        Assert.Equal("Стъпката е премахната.", controller.TempDataText("SuccessMessage"));
        Assert.IsType<NotFoundResult>(await Controller().Remove(13, 5));
        Assert.IsType<ForbidResult>(await Controller().Remove(14, 5));
    }

    [Fact]
    public async Task SetNote_TooLong_ShowsTheError()
    {
        _lessons.Setup(l => l.SetNoteAsync(12, It.IsAny<ResourceViewer>(), "дълго"))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Invalid, "Указанието може да е до 200 знака."));
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.SetNote(12, 5, "дълго"));

        Assert.Equal("Указанието може да е до 200 знака.", controller.TempDataText("ErrorMessage"));
    }

    [Fact]
    public void TargetValue_RoundTrips()
    {
        foreach (var kind in Enum.GetValues<LessonStepKind>())
        {
            Assert.Equal(new LessonTarget(kind, 7), Assert.Single(LessonTargetValue.Parse(new[] { LessonTargetValue.Format(kind, 7) })));
        }
    }
}
