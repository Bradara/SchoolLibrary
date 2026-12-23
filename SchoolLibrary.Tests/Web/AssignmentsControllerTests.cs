using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

public class AssignmentsControllerTests
{
    private readonly Mock<IAssignmentService> _service = new();
    private readonly Mock<ISubmissionService> _submissions = new();
    private readonly Mock<ICourseService> _courses = new();
    private readonly Mock<IGradeScaleService> _scales = new();
    private readonly Assignment _assignment = new()
    {
        Id = 5, CourseId = 3, Course = new Course { Id = 3, Title = "Курс", OwnerId = "owner" }, Title = "Домашно"
    };

    public AssignmentsControllerTests()
    {
        _courses.Setup(c => c.GetPlacementAsync(12, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Success(new CourseTopicPlacement(3, "Курс", 12, "Тема", "owner")));
        _scales.Setup(s => s.GetForOwnerAsync("owner")).ReturnsAsync([new GradeScaleListItem(new GradeScale { Id = 1, Name = "Моя" }, 0)]);
    }

    private AssignmentsController Controller() => new AssignmentsController(_service.Object).WithUser("t1", Roles.Teacher);

    private void Shows(bool canEdit = true) =>
        _service.Setup(s => s.GetAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<AssignmentView>.Success(new AssignmentView(_assignment, canEdit, 0, 0)));

    private void Refuses(ServiceError error) =>
        _service.Setup(s => s.GetAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult<AssignmentView>.Failure(error, "Не"));

    // ---------- The page ----------

    [Fact]
    public async Task Details_ShowsTheTeacherTheManagementPage_AndTheStudentTheirOwn()
    {
        Shows();
        Assert.Null(Assert.IsType<ViewResult>(await Controller().Details(5, null, null, _submissions.Object, _courses.Object)).ViewName);

        Refuses(ServiceError.Forbidden);
        _submissions.Setup(s => s.GetAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<StudentAssignmentView>.Success(new StudentAssignmentView(_assignment, null, [], null)));
        Assert.Equal("Work", Assert.IsType<ViewResult>(await Controller().Details(5, null, null, _submissions.Object, _courses.Object)).ViewName);
    }

    [Theory]
    [InlineData(ServiceError.NotFound)]
    [InlineData(ServiceError.Forbidden)]
    public async Task Details_IsNotFound_ForWhoeverMayNotReadIt(ServiceError error)
    {
        Refuses(error);
        _submissions.Setup(s => s.GetAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<StudentAssignmentView>.Failure(ServiceError.NotFound, "Няма"));

        Assert.IsType<NotFoundResult>(await Controller().Details(5, null, null, _submissions.Object, _courses.Object));
    }

    // ---------- Creating ----------

    [Fact]
    public async Task Create_ShowsTheTopic_AndTheOwnersScales()
    {
        var view = Assert.IsType<ViewResult>(await Controller().Create(12, _courses.Object, _scales.Object));

        var vm = Assert.IsType<AssignmentFormViewModel>(view.Model);
        Assert.Equal("Тема", vm.Placement!.TopicTitle);
        Assert.Single(vm.Scales);
    }

    [Fact]
    public async Task Create_InACourseWithoutAnOwner_OffersNobodysScales()
    {
        _courses.Setup(c => c.GetPlacementAsync(12, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Success(new CourseTopicPlacement(3, "Курс", 12, "Тема")));

        var view = Assert.IsType<ViewResult>(await Controller().Create(12, _courses.Object, _scales.Object));

        Assert.Empty(((AssignmentFormViewModel)view.Model!).Scales);
        _scales.Verify(s => s.GetForOwnerAsync(It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task Create_RefusesAForeignTopic_AndSaysWhyForAnArchivedCourse()
    {
        _courses.SetupSequence(c => c.GetPlacementAsync(9, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Failure(ServiceError.NotFound, "Няма"))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Failure(ServiceError.Forbidden, "Не"))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Failure(ServiceError.Conflict, "Архив"));
        var controller = Controller();

        Assert.IsType<NotFoundResult>(await controller.Create(9, _courses.Object, _scales.Object));
        Assert.IsType<ForbidResult>(await controller.Create(9, _courses.Object, _scales.Object));
        Assert.IsType<RedirectToActionResult>(await controller.Create(9, _courses.Object, _scales.Object));
        Assert.Equal("Архив", controller.TempDataText("ErrorMessage"));
        Assert.IsType<NotFoundResult>(await controller.Create(new AssignmentFormViewModel(), _courses.Object, _scales.Object));
    }

    [Fact]
    public async Task Create_SendsTheFormToTheService_AndOpensTheAssignment()
    {
        var due = new DateTime(2027, 1, 5, 18, 0, 0);
        var vm = new AssignmentFormViewModel
        {
            CourseTopicId = 12, Title = "Т", Content = "У", DueOn = due, AllowLate = false, AcceptsText = false, MaxPoints = 20,
            HasGrade = true, GradingMethod = GradingMethod.TimesSix
        };
        _service.Setup(s => s.CreateAsync(12, new AssignmentInput("Т", "У", due, false, false, true, 20, true, GradingMethod.TimesSix, null), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<int>.Success(5));

        var redirect = Assert.IsType<RedirectToActionResult>(await Controller().Create(vm, _courses.Object, _scales.Object));

        Assert.Equal(("Details", 5), (redirect.ActionName, redirect.RouteValues!["id"]));
    }

    [Fact]
    public async Task Create_ARefusedInput_ShowsTheFormAgain_WithTheText()
    {
        _service.Setup(s => s.CreateAsync(12, It.IsAny<AssignmentInput>(), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Invalid, "Срокът вече е минал."));
        var controller = Controller();

        var view = Assert.IsType<ViewResult>(await controller.Create(
            new AssignmentFormViewModel { CourseTopicId = 12, Title = "Т", Content = "У" }, _courses.Object, _scales.Object));

        var vm = (AssignmentFormViewModel)view.Model!;
        Assert.Equal("У", vm.Content);
        Assert.NotNull(vm.Placement);
        Assert.Equal("Срокът вече е минал.", controller.ModelState[string.Empty]!.Errors.Single().ErrorMessage);
    }

    // ---------- Changing ----------

    [Fact]
    public async Task Edit_FillsTheForm_AndKeepsAScaleOfTheFormerOwner()
    {
        _assignment.DueOn = new DateTime(2027, 1, 5, 16, 0, 0, DateTimeKind.Utc);
        _assignment.Instructions = "У";
        _assignment.GradeScale = new GradeScale { Id = 7, Name = "Стара" };
        _assignment.GradeScaleId = 7;
        Shows();

        var vm = (AssignmentFormViewModel)Assert.IsType<ViewResult>(await Controller().Edit(5, _scales.Object)).Model!;

        Assert.Equal(("Домашно", "У", _assignment.DueOn.Value.ToLocalTime()), (vm.Title, vm.Content, vm.DueOn!.Value));
        Assert.Equal([1, 7], vm.Scales.Select(s => s.Scale.Id));
    }

    [Fact]
    public async Task Edit_IsOnlyForThoseWhoMayChangeIt()
    {
        Shows(canEdit: false);
        Assert.IsType<ForbidResult>(await Controller().Edit(5, _scales.Object));

        _assignment.Course.ArchivedOn = DateTime.UtcNow;
        Assert.IsType<RedirectToActionResult>(await Controller().Edit(5, _scales.Object));

        Refuses(ServiceError.NotFound);
        Assert.IsType<NotFoundResult>(await Controller().Edit(5, new AssignmentFormViewModel(), _scales.Object));
        _service.Verify(s => s.UpdateAsync(It.IsAny<int>(), It.IsAny<AssignmentInput>(), It.IsAny<ResourceViewer>()), Times.Never);
    }

    [Fact]
    public async Task Edit_SavesOrShowsTheError()
    {
        Shows();
        _service.SetupSequence(s => s.UpdateAsync(5, It.IsAny<AssignmentInput>(), It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Invalid, "Вече са дадени 7 точки"))
            .ReturnsAsync(ServiceResult.Success());
        var controller = Controller();
        var vm = new AssignmentFormViewModel { Title = "Т" };

        Assert.Same(_assignment, ((AssignmentFormViewModel)Assert.IsType<ViewResult>(await controller.Edit(5, vm, _scales.Object)).Model!).Existing);
        controller.ModelState.Clear();
        Assert.IsType<RedirectToActionResult>(await controller.Edit(5, vm, _scales.Object));
    }

    [Fact]
    public async Task TheSmallActions_GoBackToTheAssignment_InItsCourse()
    {
        _service.Setup(s => s.SetOpenAsync(5, false, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        _service.Setup(s => s.RemoveFileAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        _service.Setup(s => s.AddFileAsync(5, It.Is<UploadedFile?>(f => f!.FileName == "a.pdf" && f.Length == 3), It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<int>.Success(7));
        _service.Setup(s => s.AddFileAsync(5, null, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете PDF файл."));
        var file = new FormFile(new MemoryStream([1, 2, 3]), 0, 3, "file", "a.pdf") { Headers = new HeaderDictionary(), ContentType = "application/pdf" };

        foreach (var (act, key) in new (Func<AssignmentsController, Task<IActionResult>>, string)[]
        {
            (c => c.SetOpen(5, false, 3, 12), "SuccessMessage"), (c => c.RemoveFile(5, 7, 3, 12), "SuccessMessage"),
            (c => c.AddFile(5, file, 3, 12, default), "SuccessMessage"), (c => c.AddFile(5, null, 3, 12, default), "ErrorMessage")
        })
        {
            var controller = Controller();
            var redirect = Assert.IsType<RedirectToActionResult>(await act(controller));
            Assert.Equal([5, 3, 12], new[] { "id", "course", "courseItem" }.Select(k => redirect.RouteValues![k]));
            Assert.NotNull(controller.TempData[key]);
        }
    }

    [Fact]
    public async Task Delete_GoesToTheCourse_OrBackWithTheReason()
    {
        Shows();
        _service.SetupSequence(s => s.DeleteAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Conflict, "Има решения"))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Forbidden, "Не"))
            .ReturnsAsync(ServiceResult.Success());

        Assert.Null(Assert.IsType<RedirectToActionResult>(await Controller().Delete(5, null, null)).ControllerName);
        Assert.IsType<ForbidResult>(await Controller().Delete(5, null, null));
        var redirect = Assert.IsType<RedirectToActionResult>(await Controller().Delete(5, null, null));
        Assert.Equal(("Courses", 3), (redirect.ControllerName, redirect.RouteValues!["id"]));
    }

    [Fact]
    public async Task File_IsShownInTheBrowser_WithItsName_AndNotKeptByOthers()
    {
        _service.Setup(s => s.OpenFileAsync(7, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<AssignmentDownload>.Success(new AssignmentDownload(Stream.Null, "лист.pdf", "application/pdf")));
        _service.Setup(s => s.OpenFileAsync(8, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<AssignmentDownload>.Failure(ServiceError.NotFound, "Няма"));
        var controller = Controller();

        Assert.Equal("application/pdf", Assert.IsType<FileStreamResult>(await controller.File(7, default)).ContentType);
        Assert.StartsWith("inline; filename*=UTF-8''", controller.Response.Headers.ContentDisposition.ToString());
        Assert.StartsWith("private", controller.Response.Headers.CacheControl.ToString());
        Assert.IsType<NotFoundResult>(await controller.File(8, default));
    }

    // ---------- Labels ----------

    [Fact]
    public void TheForm_NeedsSomethingToHandIn()
    {
        var vm = new AssignmentFormViewModel { Title = "Т", AcceptsText = false, AcceptsFiles = false };

        Assert.Single(vm.Validate(new ValidationContext(vm)));
    }

    [Fact]
    public void TheLabels_SayWhatIsAsked()
    {
        var a = new Assignment { AcceptsText = true, AcceptsFiles = false };
        Assert.Equal("текст", AssignmentLabels.Accepts(a));
        Assert.Equal("само точки, без оценка", AssignmentLabels.Grading(a));
        a.HasGrade = true;
        Assert.Contains("системната", AssignmentLabels.Grading(a));
        a.GradeScale = new GradeScale { Name = "Моя" };
        Assert.Contains("„Моя“", AssignmentLabels.Grading(a));
        a.GradingMethod = GradingMethod.TimesSix;
        Assert.Contains("× 6", AssignmentLabels.Grading(a));
        Assert.Equal(("1 точка", "10 точки", "1 ученик", "2 ученици"),
            (AssignmentLabels.Points(1), AssignmentLabels.Points(10), AssignmentLabels.Students(1), AssignmentLabels.Students(2)));
        Assert.Equal("05.01.2027 18:00", AssignmentLabels.Time(new DateTime(2027, 1, 5, 18, 0, 0, DateTimeKind.Local).ToUniversalTime()));
    }
}
