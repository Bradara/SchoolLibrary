using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Services.Resources.Pictures;
using SchoolLibrary.Areas.Admin.Controllers;
using SchoolLibrary.Areas.Admin.Models;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Categories;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Statistics;
using SchoolLibrary.Services.Users;

namespace SchoolLibrary.Tests.Web;

public class AdminHomeControllerTests
{
    [Fact]
    public async Task Index_ShowsTheTotalsOfTheDashboard()
    {
        var statistics = new Mock<IStatisticsService>();
        var totals = new DashboardStatistics(10, 44, 31, 2, 3);
        statistics.Setup(s => s.GetDashboardAsync()).ReturnsAsync(totals);
        var controller = new SchoolLibrary.Areas.Admin.Controllers.HomeController(statistics.Object).WithUser("admin", Roles.Administrator);

        var covers = new Mock<IResourceCoverService>();
        covers.Setup(c => c.CountBooksWithoutCoverAsync(It.IsAny<CancellationToken>())).ReturnsAsync(4);
        covers.Setup(c => c.CountDocumentsWithoutCoverAsync(It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var pictures = new Mock<IResourcePictureService>();
        pictures.Setup(p => p.CountMissingAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new MissingPictures(5, 1));

        pictures.Setup(p => p.GetPagesWithoutPictureAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new PageWithoutPicture(7, "Урок", "https://a.github.io/") });

        var videos = new Mock<SchoolLibrary.Services.Resources.Videos.IVideoCheckService>();
        var broken = new[] { new SchoolLibrary.Services.Resources.Videos.UnavailableVideo(9, "Видео", DateTime.UtcNow) };
        videos.Setup(v => v.GetUnavailableAsync(It.IsAny<CancellationToken>())).ReturnsAsync(broken);

        var result = await controller.Index(covers.Object, pictures.Object, videos.Object);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(totals, view.Model);
        Assert.Equal(4, view.ViewData["BooksWithoutCover"]);
        Assert.Equal(2, view.ViewData["DocumentsWithoutCover"]);
        Assert.Equal(new MissingPictures(5, 1), view.ViewData["MissingPictures"]);
        Assert.Equal(1, view.ViewData["PagesWithoutPicture"]);
        Assert.Same(broken, view.ViewData["UnavailableVideos"]);
    }
}

public class AdminResourcePicturesControllerTests
{
    [Theory]
    [InlineData(0, "Няма ресурси")]
    [InlineData(1, "за 1 ресурс.")]
    [InlineData(7, "за 7 ресурса.")]
    public async Task LookUp_QueuesTheResources_AndSaysHowMany(int queued, string expected)
    {
        var pictures = new Mock<IResourcePictureService>();
        pictures.Setup(p => p.QueueMissingAsync(It.IsAny<CancellationToken>())).ReturnsAsync(queued);
        var controller = new ResourcePicturesController(pictures.Object).WithUser("admin", Roles.Administrator);

        var result = Assert.IsType<RedirectToActionResult>(await controller.LookUp(CancellationToken.None));

        Assert.Equal(("Index", "Home"), (result.ActionName, result.ControllerName));
        Assert.Contains(expected, controller.TempDataText("SuccessMessage"));
    }

    [Theory]
    [InlineData(ServiceError.None, typeof(JsonResult))]
    [InlineData(ServiceError.NotFound, typeof(NotFoundObjectResult))]
    [InlineData(ServiceError.Conflict, typeof(ConflictObjectResult))]
    [InlineData(ServiceError.Invalid, typeof(BadRequestObjectResult))]
    public async Task SetPageShot_AnswersWithTheResult(ServiceError error, Type expected)
    {
        var pictures = new Mock<IResourcePictureService>();
        pictures.Setup(p => p.SetMissingPageShotAsync(5, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(error == ServiceError.None
                ? ServiceResult<Resource>.Success(new Resource())
                : ServiceResult<Resource>.Failure(error, "Причина"));
        var controller = new ResourcePicturesController(pictures.Object).WithUser("admin", Roles.Administrator);

        Assert.IsType(expected, await controller.SetPageShot(5, null, CancellationToken.None));
    }
}

public class AdminBookCoversControllerTests
{
    private readonly Mock<IResourceCoverService> _covers = new();

    private BookCoversController Controller() => new BookCoversController(_covers.Object).WithUser("admin", Roles.Administrator);

    private void Returns(CoverExtractionResult result) =>
        _covers.Setup(c => c.ExtractMissingAsync(It.IsAny<CancellationToken>())).ReturnsAsync(result);

    [Fact]
    public async Task Extract_SaysHowManyCoversWereAdded_AndGoesBackToTheDashboard()
    {
        Returns(new CoverExtractionResult(3, 2, 1, 0));
        var controller = Controller();

        var result = Assert.IsType<RedirectToActionResult>(await controller.Extract(CancellationToken.None));

        Assert.Equal(("Index", "Home"), (result.ActionName, result.ControllerName));
        var message = controller.TempDataText("SuccessMessage");
        Assert.Contains("Проверени книги: 3", message);
        Assert.Contains("Добавени обложки: 2", message);
        Assert.Contains("Без обложка във файла: 1", message);
    }

    [Fact]
    public async Task Extract_WithMissingFiles_ShowsAnError()
    {
        Returns(new CoverExtractionResult(2, 1, 0, 1));
        var controller = Controller();

        await controller.Extract(CancellationToken.None);

        Assert.Contains("Липсващ файл: 1", controller.TempDataText("ErrorMessage"));
    }

    [Fact]
    public async Task Extract_WhenNothingIsMissing_SaysSo()
    {
        Returns(new CoverExtractionResult(0, 0, 0, 0));
        var controller = Controller();

        await controller.Extract(CancellationToken.None);

        Assert.Equal("Всички книги вече имат обложки.", controller.TempDataText("SuccessMessage"));
    }

    // ---------- PDF covers drawn by the browser ----------

    private static Microsoft.AspNetCore.Http.IFormFile Picture(byte[] bytes) =>
        new Microsoft.AspNetCore.Http.FormFile(new MemoryStream(bytes), 0, bytes.Length, "picture", "cover.jpg");

    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2 };

    [Fact]
    public async Task Documents_ListsTheFilesWithoutACover()
    {
        var list = new List<DocumentWithoutCover> { new(5, "Учебник", false) };
        _covers.Setup(c => c.GetDocumentsWithoutCoverAsync(It.IsAny<CancellationToken>())).ReturnsAsync(list);

        var result = Assert.IsType<ViewResult>(await Controller().Documents(CancellationToken.None));

        Assert.Same(list, result.Model);
    }

    [Fact]
    public async Task SetDrawnCover_PassesThePictureOn()
    {
        _covers.Setup(c => c.SetDrawnCoverAsync(5, It.IsAny<byte[]?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult.Success());

        var result = await Controller().SetDrawnCover(5, Picture(Jpeg), CancellationToken.None);

        Assert.IsType<JsonResult>(result);
        _covers.Verify(c => c.SetDrawnCoverAsync(5, It.Is<byte[]?>(b => b != null && b.SequenceEqual(Jpeg)), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task SetDrawnCover_TooLargePicture_IsNotRead()
    {
        _covers.Setup(c => c.SetDrawnCoverAsync(5, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Invalid, "лошо"));
        var large = new byte[ResourceCovers.MaxDrawnCoverBytes + 1];

        var result = await Controller().SetDrawnCover(5, Picture(large), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
        _covers.Verify(c => c.SetDrawnCoverAsync(5, null, It.IsAny<CancellationToken>()));
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundObjectResult))]
    [InlineData(ServiceError.Conflict, typeof(ConflictObjectResult))]
    [InlineData(ServiceError.Invalid, typeof(BadRequestObjectResult))]
    public async Task SetDrawnCover_Refused_ReturnsTheMatchingStatus(ServiceError error, Type expected)
    {
        _covers.Setup(c => c.SetDrawnCoverAsync(It.IsAny<int>(), It.IsAny<byte[]?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult.Failure(error, "не"));

        var result = await Controller().SetDrawnCover(5, null, CancellationToken.None);

        Assert.IsType(expected, result);
    }
}

public class AdminCategoriesControllerTests
{
    private readonly Mock<ICategoryService> _service = new();

    private CategoriesController Controller() => new CategoriesController(_service.Object).WithUser("admin", Roles.Administrator);

    private static ServiceResult<Category> Ok(string name = "Музика") => ServiceResult<Category>.Success(new Category { Id = 3, Name = name });

    private static ServiceResult<Category> Fail(ServiceError error, string message = "грешка") => ServiceResult<Category>.Failure(error, message);

    [Fact]
    public async Task Index_ListsTheSubjects()
    {
        var categories = new List<Category> { new() { Name = "А" }, new() { Name = "Б" } };
        _service.Setup(s => s.GetAllAsync()).ReturnsAsync(categories);

        var result = await Controller().Index();

        Assert.Equal(2, Assert.IsAssignableFrom<IEnumerable<Category>>(Assert.IsType<ViewResult>(result).Model).Count());
    }

    [Theory]
    [InlineData(null, typeof(NotFoundResult))]
    [InlineData(99, typeof(NotFoundResult))]
    [InlineData(3, typeof(ViewResult))]
    public async Task Details_NeedsAnExistingSubject(int? id, Type expected)
    {
        _service.Setup(s => s.GetWithResourcesAsync(3)).ReturnsAsync(new Category { Id = 3, Name = "Музика" });

        Assert.IsType(expected, await Controller().Details(id));
    }

    [Fact]
    public void Create_Get_ShowsAnEmptyForm()
    {
        Assert.IsType<ViewResult>(Controller().Create());
    }

    [Fact]
    public async Task Create_Post_Success_SaysSo_AndGoesToTheList()
    {
        _service.Setup(s => s.CreateAsync(new CategoryInput("Музика", null, null))).ReturnsAsync(Ok());
        var controller = Controller();

        var result = await controller.Create(new CategoryFormViewModel { Name = "Музика" });

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("Музика", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Create_Post_InvalidModel_ShowsTheFormAgainWithoutSaving()
    {
        var controller = Controller();
        controller.ModelState.AddModelError("Name", "Името е задължително");

        var result = await controller.Create(new CategoryFormViewModel());

        Assert.IsType<ViewResult>(result);
        _service.Verify(s => s.CreateAsync(It.IsAny<CategoryInput>()), Times.Never);
    }

    [Fact]
    public async Task Create_Post_ANameThatIsTaken_ShowsTheMessageOnTheNameField()
    {
        _service.Setup(s => s.CreateAsync(new CategoryInput("Музика", null, null))).ReturnsAsync(Fail(ServiceError.Conflict, "Предмет с име Музика вече съществува."));
        var controller = Controller();

        var result = await controller.Create(new CategoryFormViewModel { Name = "Музика" });

        Assert.IsType<ViewResult>(result);
        Assert.Contains(controller.ModelState["Name"]!.Errors, e => e.ErrorMessage.Contains("вече съществува"));
    }

    [Theory]
    [InlineData(null, typeof(NotFoundResult))]
    [InlineData(99, typeof(NotFoundResult))]
    [InlineData(3, typeof(ViewResult))]
    public async Task Edit_Get_NeedsAnExistingSubject(int? id, Type expected)
    {
        _service.Setup(s => s.GetByIdAsync(3)).ReturnsAsync(new Category { Id = 3, Name = "Музика" });

        Assert.IsType(expected, await Controller().Edit(id));
    }

    [Fact]
    public async Task Edit_Get_FillsTheFormWithTheNameAndTheLook()
    {
        _service.Setup(s => s.GetByIdAsync(3)).ReturnsAsync(new Category { Id = 3, Name = "Музика", Icon = "bi-music-note-beamed", Color = "#d6336c" });

        var model = Assert.IsType<CategoryFormViewModel>(Assert.IsType<ViewResult>(await Controller().Edit(3)).Model);

        Assert.Equal((3, "Музика", "bi-music-note-beamed", "#d6336c"), (model.Id, model.Name, model.Icon, model.Color));
    }

    [Fact]
    public void Create_Get_LeavesTheLookUnchosen()
    {
        var model = Assert.IsType<CategoryFormViewModel>(Assert.IsType<ViewResult>(Controller().Create()).Model);

        Assert.Null(model.Icon);
        Assert.Null(model.Color);
    }

    [Fact]
    public async Task Create_Post_PassesTheChosenLookToTheService()
    {
        var input = new CategoryInput("Музика", "bi-palette", "#9c36b5");
        _service.Setup(s => s.CreateAsync(input)).ReturnsAsync(Ok());

        var result = await Controller().Create(new CategoryFormViewModel { Name = "Музика", Icon = "bi-palette", Color = "#9c36b5" });

        Assert.IsType<RedirectToActionResult>(result);
        _service.Verify(s => s.CreateAsync(input), Times.Once);
    }

    [Fact]
    public async Task Edit_Post_PassesTheChosenLookToTheService()
    {
        var input = new CategoryInput("Музика", "bi-palette", "#9c36b5");
        _service.Setup(s => s.UpdateAsync(3, input)).ReturnsAsync(Ok());

        var result = await Controller().Edit(3, new CategoryFormViewModel { Id = 3, Name = "Музика", Icon = "bi-palette", Color = "#9c36b5" });

        Assert.IsType<RedirectToActionResult>(result);
        _service.Verify(s => s.UpdateAsync(3, input), Times.Once);
    }

    [Fact]
    public async Task Edit_Post_AnotherId_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await Controller().Edit(3, new CategoryFormViewModel { Id = 4, Name = "Музика" }));
    }

    [Fact]
    public async Task Edit_Post_Success_SaysSo_AndGoesToTheList()
    {
        _service.Setup(s => s.UpdateAsync(3, new CategoryInput("Музика", null, null))).ReturnsAsync(Ok());
        var controller = Controller();

        var result = await controller.Edit(3, new CategoryFormViewModel { Id = 3, Name = "Музика" });

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("променен", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Edit_Post_InvalidModel_ShowsTheFormAgain()
    {
        var controller = Controller();
        controller.ModelState.AddModelError("Name", "Името е задължително");

        Assert.IsType<ViewResult>(await controller.Edit(3, new CategoryFormViewModel { Id = 3 }));
        _service.Verify(s => s.UpdateAsync(It.IsAny<int>(), It.IsAny<CategoryInput>()), Times.Never);
    }

    [Fact]
    public async Task Edit_Post_UnknownSubject_ReturnsNotFound()
    {
        _service.Setup(s => s.UpdateAsync(3, new CategoryInput("Музика", null, null))).ReturnsAsync(Fail(ServiceError.NotFound));

        Assert.IsType<NotFoundResult>(await Controller().Edit(3, new CategoryFormViewModel { Id = 3, Name = "Музика" }));
    }

    [Fact]
    public async Task Edit_Post_ANameThatIsTaken_ShowsTheMessageOnTheNameField()
    {
        _service.Setup(s => s.UpdateAsync(3, new CategoryInput("Музика", null, null))).ReturnsAsync(Fail(ServiceError.Conflict, "вече съществува"));
        var controller = Controller();

        var result = await controller.Edit(3, new CategoryFormViewModel { Id = 3, Name = "Музика" });

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState["Name"]!.Errors.Count > 0);
    }

    [Theory]
    [InlineData(null, typeof(NotFoundResult))]
    [InlineData(99, typeof(NotFoundResult))]
    [InlineData(3, typeof(ViewResult))]
    public async Task Delete_Get_NeedsAnExistingSubject(int? id, Type expected)
    {
        _service.Setup(s => s.GetByIdAsync(3)).ReturnsAsync(new Category { Id = 3, Name = "Музика" });

        Assert.IsType(expected, await Controller().Delete(id));
    }

    [Fact]
    public async Task DeleteConfirmed_Success_SaysSo()
    {
        _service.Setup(s => s.DeleteAsync(3)).ReturnsAsync(Ok());
        var controller = Controller();

        var result = await controller.DeleteConfirmed(3);

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("изтрит", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task DeleteConfirmed_ASubjectThatStillHasResources_ShowsWhy_AndKeepsIt()
    {
        _service.Setup(s => s.DeleteAsync(3)).ReturnsAsync(Fail(ServiceError.Conflict, "Предметът не може да бъде изтрит — има 4 свързани ресурса."));
        var controller = Controller();

        var result = await controller.DeleteConfirmed(3);

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("не може да бъде изтрит", controller.TempDataText("ErrorMessage"));
        Assert.Null(controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task DeleteConfirmed_UnknownSubject_ReturnsNotFound()
    {
        _service.Setup(s => s.DeleteAsync(99)).ReturnsAsync(Fail(ServiceError.NotFound));

        Assert.IsType<NotFoundResult>(await Controller().DeleteConfirmed(99));
    }
}

public class AdminUsersControllerTests
{
    private readonly Mock<IUserService> _service = new();

    private UsersController Controller() => new UsersController(_service.Object).WithUser("admin", Roles.Administrator);

    private static UserListItem Item(string name = "Иван Петров") =>
        new("u1", name, "ivan@example.com", DateTime.UtcNow, false, new List<string>());

    [Fact]
    public async Task Index_PassesTheSearchAndShowsThePaging()
    {
        UserFilter? filter = null;
        _service.Setup(s => s.SearchAsync(It.IsAny<UserFilter>()))
            .Callback<UserFilter>(f => filter = f)
            .ReturnsAsync(new PagedResult<UserListItem>(new List<UserListItem> { Item() }, 25, 2, 10));

        var result = await Controller().Index("иван", pending: true, page: 2);

        Assert.Equal("иван", filter!.SearchText);
        Assert.True(filter.OnlyPendingTeachers);
        Assert.Equal(2, filter.Page);
        var model = Assert.IsType<UserIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("иван", model.Search);
        Assert.True(model.Pending);
        Assert.Single(model.Users);
        Assert.Equal(3, model.TotalPages);
        Assert.Equal("admin", model.CurrentUserId);
    }

    [Fact]
    public async Task ApproveTeacher_Success_NamesTheTeacher()
    {
        _service.Setup(s => s.ApproveTeacherAsync("u1")).ReturnsAsync(ServiceResult<UserListItem>.Success(Item()));
        var controller = Controller();

        var result = await controller.ApproveTeacher("u1");

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("Иван Петров вече е учител", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task RejectTeacher_Success_NamesTheTeacher()
    {
        _service.Setup(s => s.RejectTeacherAsync("u1")).ReturnsAsync(ServiceResult<UserListItem>.Success(Item()));
        var controller = Controller();

        await controller.RejectTeacher("u1");

        Assert.Contains("Иван Петров", controller.TempDataText("SuccessMessage"));
        Assert.Contains("отхвърлена", controller.TempDataText("SuccessMessage"));
    }

    [Theory]
    [InlineData(true, "добавена е роля „Учител“")]
    [InlineData(false, "премахната е роля „Учител“")]
    public async Task SetRole_SaysWhichRoleWasAddedOrRemoved_AsTheSignedInAdministrator(bool enabled, string messagePart)
    {
        _service.Setup(s => s.SetRoleAsync("u1", Roles.Teacher, enabled, "admin")).ReturnsAsync(ServiceResult<UserListItem>.Success(Item()));
        var controller = Controller();

        await controller.SetRole("u1", Roles.Teacher, enabled);

        Assert.Contains(messagePart, controller.TempDataText("SuccessMessage"));
        _service.Verify(s => s.SetRoleAsync("u1", Roles.Teacher, enabled, "admin"), Times.Once);
    }

    [Fact]
    public async Task AnAction_RefusedByTheService_ShowsTheError()
    {
        _service.Setup(s => s.SetRoleAsync("admin", Roles.Administrator, false, "admin"))
            .ReturnsAsync(ServiceResult<UserListItem>.Failure(ServiceError.Forbidden, "Не можете да премахнете собствената си администраторска роля."));
        var controller = Controller();

        var result = await controller.SetRole("admin", Roles.Administrator, false);

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("собствената си", controller.TempDataText("ErrorMessage"));
        Assert.Null(controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task AnAction_OnAnUnknownUser_ReturnsNotFound()
    {
        var notFound = ServiceResult<UserListItem>.Failure(ServiceError.NotFound, "Потребителят не е намерен.");
        _service.Setup(s => s.ApproveTeacherAsync("x")).ReturnsAsync(notFound);
        _service.Setup(s => s.RejectTeacherAsync("x")).ReturnsAsync(notFound);
        _service.Setup(s => s.SetRoleAsync("x", Roles.Teacher, true, "admin")).ReturnsAsync(notFound);

        Assert.IsType<NotFoundResult>(await Controller().ApproveTeacher("x"));
        Assert.IsType<NotFoundResult>(await Controller().RejectTeacher("x"));
        Assert.IsType<NotFoundResult>(await Controller().SetRole("x", Roles.Teacher, true));
    }

    [Fact]
    public async Task Delete_Success_NamesTheUser_AsTheSignedInAdministrator()
    {
        _service.Setup(s => s.DeleteAsync("u1", "admin")).ReturnsAsync(ServiceResult<UserListItem>.Success(Item()));
        var controller = Controller();

        var result = await controller.Delete("u1");

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("Профилът на Иван Петров е изтрит", controller.TempDataText("SuccessMessage"));
        _service.Verify(s => s.DeleteAsync("u1", "admin"), Times.Once);
    }

    [Fact]
    public async Task Delete_RefusedByTheService_ShowsTheError()
    {
        _service.Setup(s => s.DeleteAsync("admin", "admin"))
            .ReturnsAsync(ServiceResult<UserListItem>.Failure(ServiceError.Forbidden, "Не можете да изтриете собствения си профил оттук."));
        var controller = Controller();

        var result = await controller.Delete("admin");

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("собствения си профил", controller.TempDataText("ErrorMessage"));
        Assert.Null(controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Delete_UnknownUser_ReturnsNotFound()
    {
        _service.Setup(s => s.DeleteAsync("x", "admin"))
            .ReturnsAsync(ServiceResult<UserListItem>.Failure(ServiceError.NotFound, "Потребителят не е намерен."));

        Assert.IsType<NotFoundResult>(await Controller().Delete("x"));
    }
}

public class AdminRoleNamesTests
{
    [Theory]
    [InlineData(Roles.Administrator, "Администратор")]
    [InlineData(Roles.Teacher, "Учител")]
    [InlineData(Roles.Student, "Ученик")]
    [InlineData(Roles.Parent, "Родител")]
    [InlineData(Roles.User, "User")]
    [InlineData("Нещо", "Нещо")]
    public void Label_IsBulgarianForTheAssignableRoles_AndTheNameForTheOthers(string role, string expected)
    {
        Assert.Equal(expected, RoleNames.Label(role));
    }
}
