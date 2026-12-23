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
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The student's side of an assignment: the draft, the files and handing in.</summary>
public class AssignmentWorkTests
{
    private readonly Mock<ISubmissionService> _submissions = new(MockBehavior.Strict);
    private readonly Assignment _assignment = new() { Id = 5, Title = "Домашно", MaxPoints = 10 };
    private readonly AssignmentsController _controller =
        new AssignmentsController(Mock.Of<IAssignmentService>()).WithUser("s1", Roles.Student);

    public AssignmentWorkTests() => Shows();

    private void Shows(params AssignmentSubmission[] work) =>
        _submissions.Setup(s => s.GetAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<StudentAssignmentView>.Success(new StudentAssignmentView(_assignment, null, work, null)));

    private void Fetch() => _controller.Request.Headers.XRequestedWith = "fetch";

    private void Saves(string? text, ServiceError? error = null) =>
        _submissions.Setup(s => s.SaveTextAsync(5, text, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(error == null ? ServiceResult<DateTime>.Success(DateTime.UtcNow) : ServiceResult<DateTime>.Failure(error.Value, "Не може"));

    private void Submits(string? text) =>
        _submissions.Setup(s => s.SubmitAsync(5, text, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult<int>.Success(1));

    private void Adds(string name, ServiceResult<int> result) =>
        _submissions.Setup(s => s.AddFileAsync(5, It.Is<UploadedFile>(f => f.FileName == name), It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private static IFormFile FormFile(string name) =>
        new FormFile(new MemoryStream([1, 2]), 0, 2, "files", name) { Headers = new HeaderDictionary(), ContentType = "application/pdf" };

    [Fact]
    public async Task SaveWork_AnswersTheScript_AndRedirectsThePlainForm()
    {
        Saves("Текст");
        var redirect = Assert.IsType<RedirectToActionResult>(await _controller.SaveWork(5, "Текст", 0, 3, 7, _submissions.Object));
        Assert.Equal(("Details", "work", 3, 7), (redirect.ActionName, redirect.Fragment, redirect.RouteValues!["course"], redirect.RouteValues["courseItem"]));
        Assert.Equal("Черновата е запазена.", _controller.TempDataText("SuccessMessage"));

        Fetch();
        Assert.IsType<JsonResult>(await _controller.SaveWork(5, "Текст", 0, null, null, _submissions.Object));
    }

    [Fact]
    public async Task ALateSave_AfterTheWorkWasHandedInElsewhere_ChangesNothing()
    {
        Shows(new AssignmentSubmission { Id = 9, Number = 1, Status = SubmissionStatus.Submitted });
        Fetch();

        // Strict mock: any save, upload or submit would throw
        Assert.IsType<ConflictObjectResult>(await _controller.SaveWork(5, "Стар", 0, null, null, _submissions.Object));
        Assert.IsType<PartialViewResult>(await _controller.AddWorkFiles(5, null, [FormFile("a.pdf")], 0, null, null, _submissions.Object, default));
        Assert.Contains("друга страница", (string)_controller.ViewData["FilesError"]!);
        await _controller.RemoveWorkFile(5, 1, null, 0, null, null, _submissions.Object);
        await _controller.SubmitWork(5, "Стар", null, 0, null, null, _submissions.Object, default);
        Assert.Contains("друга страница", _controller.TempDataText("ErrorMessage"));
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    [InlineData(ServiceError.Conflict, typeof(ConflictObjectResult))]
    public async Task SaveWork_TellsTheScriptWhyItWasRefused(ServiceError error, Type expected)
    {
        Saves("Т", error);
        Fetch();
        Assert.IsType(expected, await _controller.SaveWork(5, "Т", 0, null, null, _submissions.Object));
    }

    [Fact]
    public async Task AddWorkFiles_KeepsTheTypedText_AndNamesTheRefusedFile()
    {
        Saves("Текст");
        Adds("a.pdf", ServiceResult<int>.Success(1));
        Adds("b.svg", ServiceResult<int>.Failure(ServiceError.Invalid, "Само PDF и снимки."));

        var result = await _controller.AddWorkFiles(5, "Текст", [FormFile("a.pdf"), FormFile("b.svg"), FormFile("c.pdf")], 0, null, null, _submissions.Object, default);

        Assert.Equal("work", Assert.IsType<RedirectToActionResult>(result).Fragment);
        Assert.Equal("b.svg: Само PDF и снимки.", _controller.TempDataText("ErrorMessage"));
        _submissions.Verify(s => s.SaveTextAsync(5, "Текст", It.IsAny<ResourceViewer>()), Times.Once);
    }

    [Fact]
    public async Task AddWorkFiles_FromTheScript_ReturnsTheList_AndDoesNotTouchTheText()
    {
        Adds("a.pdf", ServiceResult<int>.Success(1));
        Fetch();

        var partial = Assert.IsType<PartialViewResult>(await _controller.AddWorkFiles(5, null, [FormFile("a.pdf")], 0, null, null, _submissions.Object, default));
        Assert.Equal("_WorkFiles", partial.ViewName);
        Assert.Null(_controller.ViewData["FilesError"]);

        await _controller.AddWorkFiles(5, null, null, 0, null, null, _submissions.Object, default);
        Assert.Equal("Изберете файл.", _controller.ViewData["FilesError"]);
    }

    [Fact]
    public async Task RemoveWorkFile_RemovesIt_AndAForeignOneIsNotFound()
    {
        _submissions.Setup(s => s.RemoveFileAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        _submissions.Setup(s => s.RemoveFileAsync(8, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Failure(ServiceError.NotFound, "Няма"));

        Assert.IsType<RedirectToActionResult>(await _controller.RemoveWorkFile(5, 7, null, 0, null, null, _submissions.Object));
        Assert.IsType<NotFoundResult>(await _controller.RemoveWorkFile(5, 8, null, 0, null, null, _submissions.Object));
    }

    [Fact]
    public async Task SubmitWork_TakesTheFilesChosenButNotUploaded()
    {
        Saves("Т");
        Adds("a.pdf", ServiceResult<int>.Success(1));
        Submits("Т");

        var redirect = Assert.IsType<RedirectToActionResult>(await _controller.SubmitWork(5, "Т", [FormFile("a.pdf")], 0, null, null, _submissions.Object, default));

        Assert.Null(redirect.Fragment);
        Assert.Equal("Решението е предадено.", _controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task SubmitWork_DoesNotHandIn_WhenAFileWasRefused()
    {
        Saves("Т");
        Adds("a.pdf", ServiceResult<int>.Failure(ServiceError.Invalid, "Твърде голям."));

        await _controller.SubmitWork(5, "Т", [FormFile("a.pdf")], 0, null, null, _submissions.Object, default);

        Assert.Equal("a.pdf: Твърде голям.", _controller.TempDataText("ErrorMessage"));
        _submissions.Verify(s => s.SubmitAsync(It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<ResourceViewer>()), Times.Never);
    }

    [Fact]
    public async Task StartAndDiscard_GoBackToTheAssignment()
    {
        _submissions.Setup(s => s.StartAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());
        _submissions.Setup(s => s.DiscardDraftAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(ServiceResult.Success());

        Assert.Equal("work", Assert.IsType<RedirectToActionResult>(await _controller.StartWork(5, null, null, _submissions.Object)).Fragment);
        Assert.IsType<RedirectToActionResult>(await _controller.DiscardWork(5, null, null, _submissions.Object));
        Assert.Equal("Черновата е изтрита.", _controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public void PreviewWork_IsTheSameMarkdown_UpToTheLimit()
    {
        var renderer = new MarkdigMarkdownRenderer();

        var html = Assert.IsType<ContentResult>(_controller.PreviewWork("**а** <script>x</script>", renderer)).Content;
        Assert.Contains("<strong>а</strong>", html);
        Assert.DoesNotContain("<script", html);
        Assert.IsType<BadRequestResult>(_controller.PreviewWork(new string('а', AssignmentSubmission.MaxTextLength + 1), renderer));
    }

    [Fact]
    public async Task WorkFile_IsShownPrivately_OrNotFound()
    {
        _submissions.Setup(s => s.OpenFileAsync(7, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<AssignmentDownload>.Success(new AssignmentDownload(new MemoryStream([1]), "а.pdf", "application/pdf")));
        _submissions.Setup(s => s.OpenFileAsync(8, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<AssignmentDownload>.Failure(ServiceError.Forbidden, "Не"));

        Assert.Equal("application/pdf", Assert.IsType<FileStreamResult>(await _controller.WorkFile(7, _submissions.Object, default)).ContentType);
        Assert.Contains("private", _controller.Response.Headers.CacheControl.ToString());
        Assert.IsType<NotFoundResult>(await _controller.WorkFile(8, _submissions.Object, default));
    }

    // ---------- Labels and the course page ----------

    [Theory]
    [InlineData(1, "закъсняло с 1 мин.")]
    [InlineData(3600, "закъсняло с 60 мин.")]
    [InlineData(3601, "закъсняло с 2 ч.")]
    [InlineData(86_400, "закъсняло с 24 ч.")]
    [InlineData(86_401, "закъсняло с 2 дни")]
    public void Late_IsRoundedUp(int seconds, string expected) => Assert.Equal(expected, AssignmentLabels.Late(seconds));

    [Fact]
    public void Result_HasTheGrade_OnlyWhenTheAssignmentHasOne()
    {
        Assert.Equal("7,5 от 10 точки", AssignmentLabels.Result(_assignment, 7.5m));

        _assignment.HasGrade = true;
        Assert.StartsWith("7,5 от 10 точки · ", AssignmentLabels.Result(_assignment, 7.5m));
    }
}
