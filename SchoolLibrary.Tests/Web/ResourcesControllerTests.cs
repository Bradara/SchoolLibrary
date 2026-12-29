using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Categories;
using SchoolLibrary.Services.Comments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Favorites;
using SchoolLibrary.Services.GradeLevels;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Licenses;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

public class ResourcesControllerTests
{
    private readonly Mock<IResourceService> _resources = new();
    private readonly Mock<IResourceUploadService> _uploads = new();
    private readonly Mock<IFileStorage> _storage = new();
    private readonly Mock<IMarkdownRenderer> _markdown = new();
    private readonly Mock<ICategoryService> _categories = new();
    private readonly Mock<IGradeLevelService> _gradeLevels = new();
    private readonly Mock<ILicenseService> _licenses = new();
    private readonly Mock<IFavoriteService> _favorites = new();
    private readonly Mock<ICommentService> _comments = new();
    private readonly Mock<IReadingPositionService> _reading = new();
    private readonly Mock<IBookmarkService> _bookmarks = new();
    private readonly Mock<IHighlightService> _highlights = new();

    private ResourceFilter? _filter;
    private ResourceFilter? _facetFilter;

    private static readonly CatalogFacets Facets = new(
        new Dictionary<ResourceKind, int> { [ResourceKind.Lesson] = 2 },
        new[] { new SubjectFacet(1, "Математика", "bi-plus-slash-minus", "#2f6fed", 2) });

    public ResourcesControllerTests()
    {
        _resources.Setup(r => r.SearchAsync(It.IsAny<ResourceFilter>()))
            .Callback<ResourceFilter>(f => _filter = f)
            .ReturnsAsync(new PagedResult<Resource>(
                new List<Resource> { new() { Id = 1, Title = "А" }, new() { Id = 2, Title = "Б" } }, 2, 1, 10));
        _resources.Setup(r => r.GetOwnersAsync(It.IsAny<ResourceViewer>())).ReturnsAsync(new List<ResourceOwnerOption>());
        _resources.Setup(r => r.GetCatalogFacetsAsync(It.IsAny<ResourceFilter>()))
            .Callback<ResourceFilter>(f => _facetFilter = f)
            .ReturnsAsync(Facets);
        _categories.Setup(c => c.GetOptionsAsync()).ReturnsAsync(new List<Category> { new() { Id = 1, Name = "Математика" } });
        _gradeLevels.Setup(g => g.GetAllAsync()).ReturnsAsync(new List<GradeLevel> { new() { Id = 1, Number = 5 } });
        _licenses.Setup(l => l.GetOptionsAsync()).ReturnsAsync(new List<License> { new() { Id = 1, Name = "CC BY 4.0" } });
        _comments.Setup(c => c.GetForResourceAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(new PagedResult<Comment>(new List<Comment>(), 0, 1, 10));
    }

    private ResourcesController Controller(string? userId = "u1", params string[] roles) =>
        new ResourcesController(_resources.Object, _uploads.Object, _storage.Object, _markdown.Object,
            _categories.Object, _gradeLevels.Object, _licenses.Object, _favorites.Object, _comments.Object, _reading.Object, _bookmarks.Object, _highlights.Object)
            .WithUser(userId, roles);

    private static ResourceFormViewModel ValidForm() => new()
    {
        Title = "Дроби",
        Author = "Автор",
        Url = "https://example.com/a",
        LicenseId = 1,
        Kind = ResourceKind.External,
        SelectedCategoryIds = { 1 },
        SelectedGradeLevelIds = { 1 }
    };

    // ---------- Download ----------

    private static ResourceFile PdfFile() => new()
    {
        ResourceId = 5,
        StorageKey = "resources/x.pdf",
        ContentType = "application/pdf",
        FileName = "материал.pdf"
    };

    [Fact]
    public async Task Download_ReturnsTheFile_WhenItExists()
    {
        _resources.Setup(r => r.GetFileAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(PdfFile());
        _storage.Setup(s => s.OpenReadAsync("resources/x.pdf", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MemoryStream(new byte[] { 1, 2, 3 }));

        var result = await Controller().Download(5);

        var file = Assert.IsType<FileStreamResult>(result);
        Assert.Equal("application/pdf", file.ContentType);
    }

    [Fact]
    public async Task Download_ReturnsNotFound_WhenResourceHasNoFile()
    {
        _resources.Setup(r => r.GetFileAsync(It.IsAny<int>(), It.IsAny<ResourceViewer>())).ReturnsAsync((ResourceFile?)null);

        Assert.IsType<NotFoundResult>(await Controller().Download(5));
    }

    [Fact]
    public async Task Download_ReturnsNotFound_WhenTheBytesAreMissing()
    {
        _resources.Setup(r => r.GetFileAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(PdfFile());
        _storage.Setup(s => s.OpenReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Stream?)null);

        Assert.IsType<NotFoundResult>(await Controller().Download(5));
    }

    private readonly Mock<IResourcePictureService> _pictures = new();

    [Fact]
    public async Task Cover_ReturnsThePicture_AsAPrivateCachedImage()
    {
        _pictures.Setup(p => p.OpenAsync(5, It.IsAny<ResourceViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StoredResourcePicture(new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF }), "image/jpeg"));
        var controller = Controller();

        var result = await controller.Cover(5, _pictures.Object);

        Assert.Equal("image/jpeg", Assert.IsType<FileStreamResult>(result).ContentType);
        Assert.StartsWith("private", controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Cover_WithoutAPictureTheViewerMaySee_IsNotFound() =>
        Assert.IsType<NotFoundResult>(await Controller().Cover(5, _pictures.Object));

    [Fact]
    public async Task Picture_ShowsWhatTheCardShowsNow()
    {
        var resource = UploadedResource();
        resource.PictureKey = "pictures/0a1b.jpg";
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(resource));

        var view = Assert.IsType<ViewResult>(await Controller().Picture(5, _pictures.Object));

        Assert.Equal("0a1b", Assert.IsType<ResourcePictureViewModel>(view.Model).Thumb!.CoverVersion);
    }

    [Fact]
    public async Task Picture_OfAnotherTeachersResource_IsForbidden()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Forbidden, "x"));
        _pictures.Setup(p => p.SetAsync(5, It.IsAny<UploadedFile?>(), "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Forbidden, "x"));
        _pictures.Setup(p => p.RemoveAsync(5, "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Forbidden, "x"));

        Assert.IsType<ForbidResult>(await Controller().Picture(5, _pictures.Object));
        Assert.IsType<ForbidResult>(await Controller().Picture(5, new ResourcePictureViewModel(), _pictures.Object));
        Assert.IsType<ForbidResult>(await Controller().RemovePicture(5, _pictures.Object));
    }

    [Fact]
    public async Task Picture_Post_SavesAndGoesToTheResource()
    {
        _pictures.Setup(p => p.SetAsync(5, It.Is<UploadedFile?>(f => f!.Length == 3), "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        var controller = Controller();

        var result = Assert.IsType<RedirectToActionResult>(await controller.Picture(5,
            new ResourcePictureViewModel { File = FormFile("a.jpg", new byte[] { 0xFF, 0xD8, 0xFF }) }, _pictures.Object));

        Assert.Equal(nameof(ResourcesController.Details), result.ActionName);
        Assert.Contains("запазена", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Picture_Post_OfThePage_IsSavedAsSuch()
    {
        _pictures.Setup(p => p.SetPageShotAsync(5, It.IsAny<UploadedFile?>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(new Resource()));

        Assert.IsType<RedirectToActionResult>(await Controller().Picture(5,
            new ResourcePictureViewModel { File = FormFile("page.jpg", new byte[] { 0xFF, 0xD8, 0xFF }), IsPageShot = true }, _pictures.Object));

        _pictures.Verify(p => p.SetAsync(It.IsAny<int>(), It.IsAny<UploadedFile?>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Picture_PostRefused_ShowsTheReasonOnTheForm()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        _pictures.Setup(p => p.SetAsync(5, null, "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Invalid, "Изберете картинка."));
        var controller = Controller();

        var view = Assert.IsType<ViewResult>(await controller.Picture(5, new ResourcePictureViewModel(), _pictures.Object));

        Assert.Equal("Picture", view.ViewName);
        Assert.Contains(controller.ModelState[string.Empty]!.Errors, e => e.ErrorMessage == "Изберете картинка.");
    }

    [Fact]
    public async Task LookUpPicture_GoesToTheResource_OrSaysWhyNot()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        _pictures.SetupSequence(p => p.LookUpAsync(5, "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Invalid, "Сайтът не отговори."))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Forbidden, "x"));
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.LookUpPicture(5, _pictures.Object));
        Assert.Equal("Picture", Assert.IsType<ViewResult>(await controller.LookUpPicture(5, _pictures.Object)).ViewName);
        Assert.Contains(controller.ModelState[string.Empty]!.Errors, e => e.ErrorMessage == "Сайтът не отговори.");
        Assert.IsType<ForbidResult>(await controller.LookUpPicture(5, _pictures.Object));
    }

    [Fact]
    public async Task RemovePicture_GoesBackToTheResource()
    {
        _pictures.Setup(p => p.RemoveAsync(5, "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));

        Assert.Equal(nameof(ResourcesController.Details),
            Assert.IsType<RedirectToActionResult>(await Controller().RemovePicture(5, _pictures.Object)).ActionName);
    }

    [Fact]
    public async Task DeleteConfirmed_AlsoRemovesTheChosenPicture()
    {
        var resource = UploadedResource();
        resource.PictureKey = "pictures/a.jpg";
        _resources.Setup(r => r.DeleteAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(resource));

        await Controller().DeleteConfirmed(5);

        _storage.Verify(s => s.DeleteAsync("pictures/a.jpg", It.IsAny<CancellationToken>()), Times.Once);
    }

    private static ServiceResult<Resource> Saved(int id = 5) =>
        ServiceResult<Resource>.Success(new Resource { Id = id, Title = "Дроби", Url = "https://example.com/a" });

    private static ServiceResult<Resource> Failed(ServiceError error, string message = "грешка") =>
        ServiceResult<Resource>.Failure(error, message);

    // ---------- the list ----------

    [Fact]
    public async Task Index_PassesTheFiltersToTheService()
    {
        await Controller().Index(ResourceKind.External, "дроби", 3, 4, "owner", new DateTime(2026, 1, 1), new DateTime(2026, 2, 1),
            ResourceSortOrder.TitleAsc, page: 2);

        Assert.Equal(ResourceKind.External, _filter!.Kind);
        Assert.Equal("дроби", _filter.SearchText);
        Assert.Equal(3, _filter.CategoryId);
        Assert.Equal(4, _filter.GradeLevelId);
        Assert.Equal("owner", _filter.OwnerId);
        Assert.Equal(new DateTime(2026, 1, 1), _filter.FromDate);
        Assert.Equal(new DateTime(2026, 2, 1), _filter.ToDate);
        Assert.Equal(ResourceSortOrder.TitleAsc, _filter.SortOrder);
        Assert.Equal(2, _filter.Page);
    }

    [Fact]
    public async Task Index_NothingChosen_ShowsTheTiles_AndOnlyTheNewestFew()
    {
        var result = await Controller().Index(ResourceKind.Lesson, null, null, 4, null, null, null,
            ResourceSortOrder.TitleAsc, page: 3);

        var model = Assert.IsType<ResourceIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.True(model.Query.ShowsTiles);
        // The newest few, whatever the page and the order in the address
        Assert.Equal(1, _filter!.Page);
        Assert.Equal(ResourceIndexViewModel.NewestOnTiles, _filter.PageSize);
        Assert.Equal(ResourceSortOrder.DateDesc, _filter.SortOrder);
        // The kind and the grade still narrow them; the order stays for the links
        Assert.Equal(ResourceKind.Lesson, _filter.Kind);
        Assert.Equal(4, _filter.GradeLevelId);
        Assert.Equal(ResourceSortOrder.TitleAsc, model.SortOrder);
    }

    [Theory]
    [InlineData("дроби", null, null, false)]
    [InlineData(null, 3, null, false)]
    [InlineData(null, null, "owner", false)]
    [InlineData(null, null, null, true)]
    public async Task Index_ASearchSubjectOwnerOrAll_ShowsTheResultsPage(string? search, int? categoryId, string? ownerId, bool all)
    {
        var result = await Controller().Index(null, search, categoryId, null, ownerId, null, null,
            ResourceSortOrder.TitleAsc, all, page: 2);

        var model = Assert.IsType<ResourceIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.False(model.Query.ShowsTiles);
        Assert.Equal(all, model.All);
        Assert.Equal(2, _filter!.Page);
        Assert.Equal(ResourceFilter.DefaultPageSize, _filter.PageSize);
        Assert.Equal(ResourceSortOrder.TitleAsc, _filter.SortOrder);
    }

    [Fact]
    public async Task Index_ShowsTheCountsForTheSameFilters()
    {
        var result = await Controller("u1", Roles.Teacher).Index(ResourceKind.External, "дроби", 3, 4, null, null, null, null);

        var model = Assert.IsType<ResourceIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Same(Facets, model.Facets);
        Assert.Same(_filter, _facetFilter);
        Assert.Equal("u1", _facetFilter!.Viewer.UserId);
    }

    [Fact]
    public async Task Index_WithoutASortOrder_ShowsTheNewestFirst()
    {
        var result = await Controller().Index(null, null, null, null, null, null, null, null);

        Assert.Equal(ResourceSortOrder.DateDesc, _filter!.SortOrder);
        Assert.Equal(ResourceSortOrder.DateDesc, Assert.IsType<ResourceIndexViewModel>(Assert.IsType<ViewResult>(result).Model).SortOrder);
    }

    [Fact]
    public async Task Index_ShowsThePageAndTheOptionsOfTheFilters()
    {
        var result = await Controller().Index(ResourceKind.Lesson, null, null, null, null, null, null, null);

        var model = Assert.IsType<ResourceIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(ResourceKind.Lesson, model.Kind);
        Assert.Equal(2, model.Resources.Count);
        Assert.Equal(2, model.TotalCount);
        Assert.Single(model.Categories);
        Assert.Single(model.GradeLevels);
    }

    [Fact]
    public async Task Index_ForAVisitor_DoesNotLookUpFavorites()
    {
        var result = await Controller(userId: null).Index(null, null, null, null, null, null, null, null);

        var model = Assert.IsType<ResourceIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Empty(model.FavoriteIds);
        _favorites.Verify(f => f.GetFavoriteIdsAsync(It.IsAny<string>(), It.IsAny<IEnumerable<int>>()), Times.Never);
    }

    [Fact]
    public async Task Index_ForASignedInUser_MarksTheResourcesOfThePageThatAreFavorites()
    {
        _favorites.Setup(f => f.GetFavoriteIdsAsync("u1", It.Is<IEnumerable<int>>(ids => ids.SequenceEqual(new[] { 1, 2 }))))
            .ReturnsAsync(new HashSet<int> { 2 });

        var result = await Controller().Index(null, null, null, null, null, null, null, null);

        var model = Assert.IsType<ResourceIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(new[] { 2 }, model.FavoriteIds);
    }

    // ---------- the details ----------

    [Fact]
    public async Task Details_WithoutAnId_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await Controller().Details(null));
    }

    [Fact]
    public async Task Details_UnknownResource_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await Controller().Details(99));
    }

    [Fact]
    public async Task Details_ShowsTheResourceWithItsFavoritesAndCommentsPage()
    {
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 5, Title = "Дроби" });
        _favorites.Setup(f => f.IsFavoriteAsync("u1", 5)).ReturnsAsync(true);
        _favorites.Setup(f => f.CountAsync(5)).ReturnsAsync(7);
        _comments.Setup(c => c.GetForResourceAsync(5, 3, It.IsAny<int>()))
            .ReturnsAsync(new PagedResult<Comment>(new List<Comment> { new() { Text = "текст" } }, 25, 3, 10));

        var result = await Controller().Details(5, commentPage: 3);

        var model = Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("Дроби", model.Resource.Title);
        Assert.True(model.IsFavorite);
        Assert.Equal(7, model.FavoriteCount);
        Assert.Single(model.Comments);
        Assert.Equal(3, model.CommentPage);
        Assert.Equal(3, model.CommentTotalPages);
        Assert.Equal(25, model.CommentTotal);
    }

    [Fact]
    public async Task Details_ForAVisitor_IsNotAFavoriteAndNobodyIsAsked()
    {
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 5, Title = "Дроби" });

        var result = await Controller(userId: null).Details(5);

        Assert.False(Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(result).Model).IsFavorite);
        _favorites.Verify(f => f.IsFavoriteAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task Details_OfALesson_ShowsItsPathOnlyWhenThereIsSomethingToShow()
    {
        var lessons = new Mock<ILessonService>();
        var step = new LessonStep(1, 2, LessonStepKind.Quiz, 9, "Упражнение", "bi-x", "Упражнение", null);
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 5, Title = "Урок", Kind = ResourceKind.Lesson });
        _resources.Setup(r => r.GetDetailsAsync(6, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 6, Title = "Празен", Kind = ResourceKind.Lesson });
        _resources.Setup(r => r.GetDetailsAsync(7, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 7, Title = "Видео", Kind = ResourceKind.External });
        lessons.Setup(l => l.GetPathAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(new LessonPath(5, "Урок", "bi-x", false, new[] { step }));
        lessons.Setup(l => l.GetPathAsync(6, It.IsAny<ResourceViewer>())).ReturnsAsync(new LessonPath(6, "Празен", "bi-x", false, Array.Empty<LessonStep>()));

        LessonPathBarModel? PathOf(IActionResult r) => Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(r).Model).LessonPath;

        var withSteps = PathOf(await Controller().Details(5, lessons: lessons.Object));
        Assert.NotNull(withSteps);
        Assert.Equal(1, withSteps.Current);
        Assert.Same(step, withSteps.Next);
        Assert.Null(PathOf(await Controller().Details(6, lessons: lessons.Object)));   // empty, and the student cannot add
        Assert.Null(PathOf(await Controller().Details(7, lessons: lessons.Object)));   // not a lesson
        lessons.Verify(l => l.GetPathAsync(7, It.IsAny<ResourceViewer>()), Times.Never);
    }

    [Fact]
    public void LessonPathBar_PreviousAndNextSkipUnavailableSteps()
    {
        var steps = new[]
        {
            new LessonStep(1, 2, LessonStepKind.Resource, 10, "А", "i", "l", null),
            new LessonStep(2, 3, LessonStepKind.Resource, 11, "Б", "i", "l", null, IsAvailable: false),
            new LessonStep(3, 4, LessonStepKind.Quiz, 12, "В", "i", "l", "Реши до края")
        };
        var path = new LessonPath(5, "Урок", "i", true, steps);

        var onLesson = new LessonPathBarModel(path, 1);
        var onFirst = new LessonPathBarModel(path, 2);
        var onLast = new LessonPathBarModel(path, 4);

        Assert.Null(onLesson.CurrentStep);
        Assert.False(onLesson.PreviousIsLesson);
        Assert.Equal("А", onLesson.Next!.Title);
        Assert.True(onFirst.PreviousIsLesson);
        Assert.Equal("В", onFirst.Next!.Title);
        Assert.Equal("А", onLast.Previous!.Title);
        Assert.Null(onLast.Next);
        Assert.Equal("Реши до края", onLast.CurrentStep!.Note);
    }

    [Fact]
    public async Task Details_BringsBackTheRefusedCommentAndItsMessage()
    {
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 5, Title = "Дроби" });
        var controller = Controller();
        controller.TempData["CommentError"] = "Напишете коментар.";
        controller.TempData["CommentDraft"] = "недовършен текст";

        var result = await controller.Details(5);

        var model = Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("Напишете коментар.", model.CommentError);
        Assert.Equal("недовършен текст", model.CommentDraft);
    }

    // ---------- visibility ----------

    [Fact]
    public async Task Index_ListsWhatTheSignedInUserMaySee()
    {
        await Controller("u1", Roles.Teacher).Index(null, null, null, null, null, null, null, null);

        Assert.Equal("u1", _filter!.Viewer.UserId);
        Assert.Equal(ResourceAudience.Guests | ResourceAudience.Teachers, _filter.Viewer.Audience);
    }

    [Fact]
    public async Task Index_ForAVisitor_ListsOnlyPublicResources()
    {
        await Controller(userId: null).Index(null, null, null, null, null, null, null, null);

        Assert.Equal(ResourceViewer.Anonymous, _filter!.Viewer);
    }

    [Fact]
    public async Task Details_ResourceHiddenFromTheUser_ReturnsNotFound()
    {
        _resources.Setup(r => r.GetDetailsAsync(5, It.Is<ResourceViewer>(v => v.Audience.HasFlag(ResourceAudience.Teachers))))
            .ReturnsAsync(new Resource { Id = 5, Title = "Само за учители" });

        Assert.IsType<NotFoundResult>(await Controller("u1", Roles.Student).Details(5));
        Assert.IsType<ViewResult>(await Controller("u1", Roles.Teacher).Details(5));
    }

    [Theory]
    [InlineData("u1", false, true)]
    [InlineData("u2", false, false)]
    [InlineData("u2", true, false)]
    public async Task Details_OnlyTheOwnerMayChangeTheAudience(string userId, bool admin, bool expected)
    {
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(new Resource { Id = 5, Title = "Дроби", OwnerId = "u1" });

        var controller = admin ? Controller(userId, Roles.Administrator) : Controller(userId);
        var model = Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(await controller.Details(5)).Model);

        Assert.Equal(expected, model.CanChangeAudience);
    }

    [Fact]
    public async Task SetAudience_CombinesTheTickedGroups_AndGoesBackToTheDetails()
    {
        _resources.Setup(r => r.SetAudienceAsync(5, ResourceAudience.Students | ResourceAudience.Teachers, "u1", false))
            .ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 5, Audience = ResourceAudience.Students | ResourceAudience.Teachers }));
        var controller = Controller();

        var result = await controller.SetAudience(5, new List<ResourceAudience>
        {
            ResourceAudience.None, ResourceAudience.Students, ResourceAudience.Teachers
        });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(5, redirect.RouteValues!["id"]);
        Assert.Equal("Видимост: Ученици, Учители.", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task SetAudience_NothingTicked_MakesItPrivate()
    {
        _resources.Setup(r => r.SetAudienceAsync(5, ResourceAudience.None, "u1", false))
            .ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 5, Audience = ResourceAudience.None }));
        var controller = Controller();

        await controller.SetAudience(5, null);

        Assert.Equal("Видимост: Само аз.", controller.TempDataText("SuccessMessage"));
    }

    [Theory]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    public async Task SetAudience_RefusedByTheService_BecomesTheMatchingResponse(ServiceError error, Type expected)
    {
        _resources.Setup(r => r.SetAudienceAsync(5, It.IsAny<ResourceAudience>(), "u1", false))
            .ReturnsAsync(ServiceResult<Resource>.Failure(error, "не"));

        Assert.IsType(expected, await Controller().SetAudience(5, null));
    }

    [Fact]
    public async Task Create_Post_SendsTheChosenAudience()
    {
        ResourceInput? sent = null;
        _resources.Setup(r => r.CreateAsync(It.IsAny<ResourceInput>(), "u1"))
            .Callback<ResourceInput, string?>((i, _) => sent = i)
            .ReturnsAsync(Saved());
        var form = ValidForm();
        form.Audience = new List<ResourceAudience> { ResourceAudience.None, ResourceAudience.Teachers };

        await Controller().Create(form);

        Assert.Equal(ResourceAudience.Teachers, sent!.Audience);
    }

    [Fact]
    public void NewForms_StartVisibleToEveryone()
    {
        Assert.Equal(ResourceAudience.Everyone, ResourceVisibility.Combine(new ResourceFormViewModel().Audience));
        Assert.Equal(ResourceAudience.Everyone, ResourceVisibility.Combine(new ResourceUploadViewModel().Audience));
    }

    [Fact]
    public async Task Edit_Get_TicksTheSavedAudience()
    {
        var resource = new Resource { Id = 5, Title = "Дроби", Audience = ResourceAudience.Parents | ResourceAudience.Teachers };
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(resource));

        var form = Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(await Controller().Edit(5)).Model);

        Assert.Equal(new[] { ResourceAudience.Parents, ResourceAudience.Teachers }, form.Audience);
    }

    // ---------- the reading position of a book ----------

    private static Resource Book() => new()
    {
        Id = 5,
        Title = "Под игото",
        Kind = ResourceKind.Upload,
        File = new ResourceFile { ResourceId = 5, ContentType = ReadingPositionService.EpubContentType }
    };

    [Fact]
    public async Task Details_OfABook_BringsTheSavedReadingPosition()
    {
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(Book());
        var saved = new ReadingPositionInfo("epubcfi(/6/4!/4/2/1:0)", 40, DateTime.UtcNow);
        _reading.Setup(r => r.GetAsync("u1", 5)).ReturnsAsync(saved);

        var result = await Controller().Details(5);

        Assert.Same(saved, Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(result).Model).ReadingPosition);
    }

    [Fact]
    public async Task Details_OfAPdf_BringsTheSavedPage()
    {
        var pdf = Book();
        pdf.File!.ContentType = ReadingPositionService.PdfContentType;
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(pdf);
        var saved = new ReadingPositionInfo("pdfpage(12)", 30, DateTime.UtcNow);
        _reading.Setup(r => r.GetAsync("u1", 5)).ReturnsAsync(saved);

        var result = await Controller().Details(5);

        Assert.Same(saved, Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(result).Model).ReadingPosition);
    }

    [Fact]
    public async Task Details_ForAVisitor_DoesNotLookForAReadingPosition()
    {
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(Book());

        var result = await Controller(userId: null).Details(5);

        Assert.Null(Assert.IsType<ResourceDetailsViewModel>(Assert.IsType<ViewResult>(result).Model).ReadingPosition);
        _reading.Verify(r => r.GetAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task Details_OfAResourceThatIsNotABook_DoesNotLookForAReadingPosition()
    {
        _resources.Setup(r => r.GetDetailsAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(new Resource { Id = 5, Title = "Дроби" });

        await Controller().Details(5);

        _reading.Verify(r => r.GetAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task SaveReadingPosition_SavesForTheCurrentUser()
    {
        _reading.Setup(r => r.SaveAsync("u1", 5, "epubcfi(/6/4!/4/2/1:0)", 40)).ReturnsAsync(ServiceResult.Success());

        var result = await Controller().SaveReadingPosition(5, "epubcfi(/6/4!/4/2/1:0)", 40);

        Assert.IsType<JsonResult>(result);
        _reading.Verify(r => r.SaveAsync("u1", 5, "epubcfi(/6/4!/4/2/1:0)", 40), Times.Once);
    }

    [Fact]
    public async Task SaveReadingPosition_UnknownBook_ReturnsNotFound()
    {
        _reading.Setup(r => r.SaveAsync("u1", 9, It.IsAny<string?>(), It.IsAny<int>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.NotFound, "Книгата не е намерена."));

        Assert.IsType<NotFoundResult>(await Controller().SaveReadingPosition(9, "epubcfi(/6)", 1));
    }

    [Fact]
    public async Task SaveReadingPosition_InvalidPosition_ReturnsBadRequest()
    {
        _reading.Setup(r => r.SaveAsync("u1", 5, It.IsAny<string?>(), It.IsAny<int>()))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.Invalid, "Невалидна позиция в книгата."));

        Assert.IsType<BadRequestObjectResult>(await Controller().SaveReadingPosition(5, "x", 1));
    }

    // ---------- bookmarks ----------

    [Fact]
    public async Task Bookmarks_ReturnsTheCurrentUsersBookmarks()
    {
        _bookmarks.Setup(b => b.GetAsync("u1", 5))
            .ReturnsAsync(new List<BookmarkInfo> { new(7, "epubcfi(/6/2)", "Начало", 3) });

        var result = Assert.IsType<JsonResult>(await Controller().Bookmarks(5));

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value);
        Assert.Contains("\"id\":7", json);
        Assert.Contains("epubcfi(/6/2)", json);
    }

    [Fact]
    public async Task AddBookmark_AddsForTheCurrentUser()
    {
        _bookmarks.Setup(b => b.AddAsync("u1", 5, "epubcfi(/6/2)", "Начало", 3))
            .ReturnsAsync(ServiceResult<BookmarkInfo>.Success(new BookmarkInfo(7, "epubcfi(/6/2)", "Начало", 3)));

        var result = await Controller().AddBookmark(5, "epubcfi(/6/2)", "Начало", 3);

        Assert.IsType<JsonResult>(result);
        _bookmarks.Verify(b => b.AddAsync("u1", 5, "epubcfi(/6/2)", "Начало", 3), Times.Once);
    }

    [Fact]
    public async Task AddBookmark_UnknownBook_ReturnsNotFound()
    {
        _bookmarks.Setup(b => b.AddAsync("u1", 9, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>()))
            .ReturnsAsync(ServiceResult<BookmarkInfo>.Failure(ServiceError.NotFound, "Книгата не е намерена."));

        Assert.IsType<NotFoundResult>(await Controller().AddBookmark(9, "epubcfi(/6)", "x", 1));
    }

    [Fact]
    public async Task AddBookmark_OverTheLimit_ReturnsBadRequestWithTheMessage()
    {
        _bookmarks.Setup(b => b.AddAsync("u1", 5, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int>()))
            .ReturnsAsync(ServiceResult<BookmarkInfo>.Failure(ServiceError.Conflict, "Твърде много отметки."));

        var result = Assert.IsType<BadRequestObjectResult>(await Controller().AddBookmark(5, "epubcfi(/6)", "x", 1));
        Assert.Equal("Твърде много отметки.", result.Value!.GetType().GetProperty("message")!.GetValue(result.Value));
    }

    [Fact]
    public async Task DeleteBookmark_RemovesTheCurrentUsersBookmark()
    {
        _bookmarks.Setup(b => b.RemoveAsync("u1", 7)).ReturnsAsync(ServiceResult.Success());

        Assert.IsType<JsonResult>(await Controller().DeleteBookmark(7));
        _bookmarks.Verify(b => b.RemoveAsync("u1", 7), Times.Once);
    }

    [Fact]
    public async Task DeleteBookmark_SomeoneElses_ReturnsNotFound()
    {
        _bookmarks.Setup(b => b.RemoveAsync("u1", 7))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.NotFound, "Отметката не е намерена."));

        Assert.IsType<NotFoundResult>(await Controller().DeleteBookmark(7));
    }

    // ---------- highlights and notes ----------

    private static readonly HighlightInfo SavedHighlight = new(4, "epubcfi(/6/2,/1:0,/1:5)", "текст", "green", "бележка", 3);

    private static object? Field(object? value, string name) => value!.GetType().GetProperty(name)!.GetValue(value);

    [Fact]
    public async Task Highlights_ReturnsTheCurrentUsersHighlights()
    {
        _highlights.Setup(h => h.GetAsync("u1", 5)).ReturnsAsync(new List<HighlightInfo> { SavedHighlight });

        var result = Assert.IsType<JsonResult>(await Controller().Highlights(5));

        var item = Assert.Single((IEnumerable<object>)result.Value!);
        Assert.Equal("бележка", Field(item, "note"));
        Assert.Equal("green", Field(item, "color"));
    }

    [Fact]
    public async Task AddHighlight_PassesTheSelectionForTheCurrentUser()
    {
        HighlightInput? sent = null;
        _highlights.Setup(h => h.AddAsync("u1", 5, It.IsAny<HighlightInput>()))
            .Callback<string, int, HighlightInput>((_, _, input) => sent = input)
            .ReturnsAsync(ServiceResult<HighlightInfo>.Success(SavedHighlight));

        var result = Assert.IsType<JsonResult>(await Controller().AddHighlight(5, "epubcfi(/6/2,/1:0,/1:5)", "текст", "green", "бележка", 3));

        Assert.Equal(new HighlightInput("epubcfi(/6/2,/1:0,/1:5)", "текст", "green", "бележка", 3), sent);
        Assert.Equal(4, Field(Field(result.Value, "highlight"), "id"));
    }

    [Fact]
    public async Task AddHighlight_UnknownBook_ReturnsNotFound()
    {
        _highlights.Setup(h => h.AddAsync("u1", 9, It.IsAny<HighlightInput>()))
            .ReturnsAsync(ServiceResult<HighlightInfo>.Failure(ServiceError.NotFound, "Книгата не е намерена."));

        Assert.IsType<NotFoundResult>(await Controller().AddHighlight(9, "epubcfi(/6)", "x", null, null, 0));
    }

    [Fact]
    public async Task UpdateHighlight_Refused_ReturnsBadRequestWithTheMessage()
    {
        _highlights.Setup(h => h.UpdateAsync("u1", 4, "blue", It.IsAny<string?>()))
            .ReturnsAsync(ServiceResult<HighlightInfo>.Failure(ServiceError.Invalid, "Бележката е твърде дълга."));

        var result = Assert.IsType<BadRequestObjectResult>(await Controller().UpdateHighlight(4, "blue", "много"));

        Assert.Equal("Бележката е твърде дълга.", Field(result.Value, "message"));
    }

    [Fact]
    public async Task UpdateHighlight_SomeoneElses_ReturnsNotFound()
    {
        _highlights.Setup(h => h.UpdateAsync("u1", 4, It.IsAny<string?>(), It.IsAny<string?>()))
            .ReturnsAsync(ServiceResult<HighlightInfo>.Failure(ServiceError.NotFound, "Подчертаването не е намерено."));

        Assert.IsType<NotFoundResult>(await Controller().UpdateHighlight(4, "blue", null));
    }

    [Fact]
    public async Task DeleteHighlight_RemovesForTheCurrentUser()
    {
        _highlights.Setup(h => h.RemoveAsync("u1", 4)).ReturnsAsync(ServiceResult.Success());
        _highlights.Setup(h => h.RemoveAsync("u1", 8))
            .ReturnsAsync(ServiceResult.Failure(ServiceError.NotFound, "Подчертаването не е намерено."));

        Assert.IsType<JsonResult>(await Controller().DeleteHighlight(4));
        Assert.IsType<NotFoundResult>(await Controller().DeleteHighlight(8));
    }

    // ---------- adding ----------

    [Fact]
    public async Task Create_Get_StartsInTheSectionTheUserCameFrom()
    {
        var result = await Controller().Create(ResourceKind.External);

        var model = Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(ResourceKind.External, model.Kind);
        Assert.Single(model.AllCategories);
        Assert.Single(model.AllGradeLevels);
        Assert.Single(model.AllLicenses);
    }

    // ---------- Creating in a course ----------

    private static readonly CourseTopicPlacement Placement = new(3, "Курс", 7, "Тема");

    private static Mock<ICourseService> CoursesAllowing()
    {
        var courses = new Mock<ICourseService>();
        courses.Setup(c => c.GetPlacementAsync(7, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Success(Placement));
        return courses;
    }

    [Fact]
    public async Task Create_Get_FromACourseTopic_ShowsWhereItGoes()
    {
        var result = await Controller().Create(ResourceKind.Lesson, 7, CoursesAllowing().Object);

        var model = Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(Placement, model.Placement);
        Assert.Equal(7, model.CourseTopicId);
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    [InlineData(ServiceError.Conflict, typeof(RedirectToActionResult))]
    public async Task Create_Get_FromATopicTheUserMayNotChange_IsRefused(ServiceError error, Type expected)
    {
        var courses = new Mock<ICourseService>();
        courses.Setup(c => c.GetPlacementAsync(7, It.IsAny<ResourceViewer>()))
            .ReturnsAsync(ServiceResult<CourseTopicPlacement>.Failure(error, "Не."));

        Assert.IsType(expected, await Controller().Create(ResourceKind.Lesson, 7, courses.Object));
        Assert.IsType(expected, await Controller().Upload(7, courses.Object));
        Assert.IsType(expected, await Controller().Write(7, courses.Object));
    }

    [Fact]
    public async Task Create_Post_InACourse_LooksForTheSameLinkOnlyInThatCourse()
    {
        _resources.Setup(r => r.CreateAsync(It.IsAny<ResourceInput>(), "u1")).ReturnsAsync(Failed(ServiceError.Conflict, "Вече е в курса."));
        _resources.Setup(r => r.FindByUrlAsync("https://example.com/a", 3)).ReturnsAsync(new Resource { Id = 42 });
        var form = ValidForm();
        form.CourseTopicId = 7;

        var result = await Controller().Create(form, CoursesAllowing().Object);

        Assert.Equal(42, Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(result).Model).DuplicateOfId);
        _resources.Verify(r => r.FindByUrlAsync(It.IsAny<string>(), null), Times.Never);
    }

    [Fact]
    public async Task Create_Post_InACourse_SendsTheTopic_AndGoesBackToTheCourse()
    {
        _resources.Setup(r => r.CreateAsync(It.Is<ResourceInput>(i => i.CourseTopicId == 7), "u1"))
            .ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 9, Title = "Дроби" }));
        var form = ValidForm();
        form.CourseTopicId = 7;

        var result = await Controller().Create(form, CoursesAllowing().Object);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Courses", redirect.ControllerName);
        Assert.Equal("EditTopic", redirect.ActionName);
        Assert.Equal(7, redirect.RouteValues!["id"]);
        Assert.Equal(3, redirect.RouteValues["courseId"]);
    }

    [Fact]
    public async Task Create_Post_WithoutATopic_StaysInTheCatalog()
    {
        _resources.Setup(r => r.CreateAsync(It.Is<ResourceInput>(i => i.CourseTopicId == null), "u1"))
            .ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 9, Title = "Дроби" }));

        var result = await Controller().Create(ValidForm());

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
    }

    [Fact]
    public async Task Create_Post_WithoutSubjectsAndGrades_ShowsTheErrorsNextToTheChoices_AndSavesNothing()
    {
        var controller = Controller();
        var form = ValidForm();
        form.SelectedCategoryIds.Clear();
        form.SelectedGradeLevelIds.Clear();

        var result = await controller.Create(form);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(nameof(ResourceFormViewModel.SelectedCategoryIds)));
        Assert.True(controller.ModelState.ContainsKey(nameof(ResourceFormViewModel.SelectedGradeLevelIds)));
        _resources.Verify(r => r.CreateAsync(It.IsAny<ResourceInput>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task Create_Post_SendsTheFormToTheService_AsTheSignedInUser()
    {
        ResourceInput? sent = null;
        _resources.Setup(r => r.CreateAsync(It.IsAny<ResourceInput>(), "u1"))
            .Callback<ResourceInput, string?>((i, _) => sent = i)
            .ReturnsAsync(Saved());
        var controller = Controller();

        var result = await controller.Create(ValidForm());

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("Дроби", controller.TempDataText("SuccessMessage"));
        Assert.Equal("Дроби", sent!.Title);
        Assert.Equal("Автор", sent.Author);
        Assert.Equal("https://example.com/a", sent.Url);
        Assert.Equal(1, sent.LicenseId);
        Assert.Equal(ResourceKind.External, sent.Kind);
        Assert.Equal(new[] { 1 }, sent.CategoryIds);
        Assert.Equal(new[] { 1 }, sent.GradeLevelIds);
    }

    [Fact]
    public async Task Create_Post_ALinkThatIsAlreadyInTheLibrary_OffersAnAddressOfTheExistingResource()
    {
        _resources.Setup(r => r.CreateAsync(It.IsAny<ResourceInput>(), "u1")).ReturnsAsync(Failed(ServiceError.Conflict, "Вече съществува."));
        _resources.Setup(r => r.FindByUrlAsync("https://example.com/a", null)).ReturnsAsync(new Resource { Id = 42 });
        var controller = Controller();

        var result = await controller.Create(ValidForm());

        var model = Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(42, model.DuplicateOfId);
        Assert.Contains(controller.ModelState[string.Empty]!.Errors, e => e.ErrorMessage == "Вече съществува.");
        Assert.Null(controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Create_Post_ARefusedForm_ShowsTheMessageAndKeepsTheOptions()
    {
        _resources.Setup(r => r.CreateAsync(It.IsAny<ResourceInput>(), "u1")).ReturnsAsync(Failed(ServiceError.Invalid, "Невалиден адрес."));
        var controller = Controller();

        var result = await controller.Create(ValidForm());

        var model = Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.DuplicateOfId);
        Assert.Single(model.AllCategories);
        Assert.Contains(controller.ModelState[string.Empty]!.Errors, e => e.ErrorMessage == "Невалиден адрес.");
    }

    // ---------- editing ----------

    [Fact]
    public async Task Edit_Get_FillsTheFormWithTheResource()
    {
        var resource = new Resource
        {
            Id = 5, Title = "Дроби", Author = "А", Url = "https://example.com/a", Kind = ResourceKind.External, LicenseId = 1,
            Categories = { new Category { Id = 1 } }, GradeLevels = { new GradeLevel { Id = 1 } }
        };
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(resource));

        var result = await Controller().Edit(5);

        var form = Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(5, form.Id);
        Assert.Equal("Дроби", form.Title);
        Assert.Equal(ResourceKind.External, form.Kind);
        Assert.Equal(1, form.LicenseId);
        Assert.Equal(new[] { 1 }, form.SelectedCategoryIds);
        Assert.Equal(new[] { 1 }, form.SelectedGradeLevelIds);
    }

    [Fact]
    public async Task Edit_Get_WithoutAnId_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await Controller().Edit((int?)null));
    }

    [Theory]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    public async Task Edit_Get_RefusedByTheService_BecomesTheMatchingResponse(ServiceError error, Type expected)
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(Failed(error));

        Assert.IsType(expected, await Controller().Edit(5));
    }

    [Fact]
    public async Task Edit_Get_AsAnAdministrator_AsksAsAnAdministrator()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "admin", true)).ReturnsAsync(Saved());

        await Controller("admin", Roles.Administrator).Edit(5);

        _resources.Verify(r => r.GetForEditAsync(5, "admin", true), Times.Once);
    }

    [Fact]
    public async Task Edit_Post_AnotherId_ReturnsNotFound_WithoutSaving()
    {
        var form = ValidForm();
        form.Id = 6;

        Assert.IsType<NotFoundResult>(await Controller().Edit(5, form));
        _resources.Verify(r => r.UpdateAsync(It.IsAny<int>(), It.IsAny<ResourceInput>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task Edit_Post_Saves_AndGoesToTheList()
    {
        var form = ValidForm();
        form.Id = 5;
        _resources.Setup(r => r.UpdateAsync(5, It.IsAny<ResourceInput>(), "u1", false)).ReturnsAsync(Saved());
        var controller = Controller();

        var result = await controller.Edit(5, form);

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("редактиран", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Edit_Post_AsAnAdministrator_UpdatesAsAnAdministrator()
    {
        var form = ValidForm();
        form.Id = 5;
        _resources.Setup(r => r.UpdateAsync(5, It.IsAny<ResourceInput>(), "admin", true)).ReturnsAsync(Saved());

        await Controller("admin", Roles.Administrator).Edit(5, form);

        _resources.Verify(r => r.UpdateAsync(5, It.IsAny<ResourceInput>(), "admin", true), Times.Once);
    }

    [Theory]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    public async Task Edit_Post_RefusedByTheService_BecomesTheMatchingResponse(ServiceError error, Type expected)
    {
        var form = ValidForm();
        form.Id = 5;
        _resources.Setup(r => r.UpdateAsync(5, It.IsAny<ResourceInput>(), "u1", false)).ReturnsAsync(Failed(error));

        Assert.IsType(expected, await Controller().Edit(5, form));
    }

    [Theory]
    [InlineData(ServiceError.Invalid)]
    [InlineData(ServiceError.Conflict)]
    public async Task Edit_Post_AFormProblem_ShowsTheFormAgainWithTheMessage(ServiceError error)
    {
        var form = ValidForm();
        form.Id = 5;
        _resources.Setup(r => r.UpdateAsync(5, It.IsAny<ResourceInput>(), "u1", false)).ReturnsAsync(Failed(error, "Проблем с формата."));
        _resources.Setup(r => r.FindByUrlAsync(It.IsAny<string>(), It.IsAny<int?>())).ReturnsAsync(new Resource { Id = 42 });
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 5 }));
        var controller = Controller();

        var result = await controller.Edit(5, form);

        Assert.IsType<ViewResult>(result);
        Assert.Contains(controller.ModelState[string.Empty]!.Errors, e => e.ErrorMessage == "Проблем с формата.");
    }

    [Fact]
    public async Task Edit_Post_ALinkAlreadyInTheCourse_OffersTheCoursesMaterial_AndStaysACoursesForm()
    {
        var form = ValidForm();
        form.Id = 5;
        _resources.Setup(r => r.UpdateAsync(5, It.IsAny<ResourceInput>(), "u1", false)).ReturnsAsync(Failed(ServiceError.Conflict, "Вече е в курса."));
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 5, CourseId = 3 }));
        _resources.Setup(r => r.FindByUrlAsync("https://example.com/a", 3)).ReturnsAsync(new Resource { Id = 42 });

        var result = await Controller().Edit(5, form);

        var model = Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(42, model.DuplicateOfId);
        Assert.True(model.InCourse);
    }

    // ---------- deleting ----------

    [Fact]
    public async Task Delete_Get_WithoutAnId_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await Controller().Delete(null));
    }

    [Fact]
    public async Task Delete_Get_ShowsTheConfirmationOfAResourceTheUserMayDelete()
    {
        var resource = new Resource { Id = 5, Title = "Дроби" };
        _resources.Setup(r => r.GetForDeleteAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(resource));

        var result = await Controller().Delete(5);

        Assert.Same(resource, Assert.IsType<ViewResult>(result).Model);
    }

    [Fact]
    public async Task Delete_Get_AnotherUsersResource_IsForbidden()
    {
        _resources.Setup(r => r.GetForDeleteAsync(5, "u1", false)).ReturnsAsync(Failed(ServiceError.Forbidden));

        Assert.IsType<ForbidResult>(await Controller().Delete(5));
    }

    [Fact]
    public async Task DeleteConfirmed_Deletes_AndSaysSo()
    {
        _resources.Setup(r => r.DeleteAsync(5, "u1", false)).ReturnsAsync(Saved());
        var controller = Controller();

        var result = await controller.DeleteConfirmed(5);

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("изтрит", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task DeleteConfirmed_AsAnAdministrator_DeletesAsAnAdministrator()
    {
        _resources.Setup(r => r.DeleteAsync(5, "admin", true)).ReturnsAsync(Saved());

        await Controller("admin", Roles.Administrator).DeleteConfirmed(5);

        _resources.Verify(r => r.DeleteAsync(5, "admin", true), Times.Once);
    }

    [Theory]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Invalid, typeof(BadRequestObjectResult))]
    public async Task DeleteConfirmed_Refused_BecomesTheMatchingResponse(ServiceError error, Type expected)
    {
        _resources.Setup(r => r.DeleteAsync(5, "u1", false)).ReturnsAsync(Failed(error));

        Assert.IsType(expected, await Controller().DeleteConfirmed(5));
    }

    [Fact]
    public async Task DeleteConfirmed_AlsoRemovesTheStoredFile_ForAnUpload()
    {
        _resources.Setup(r => r.GetFileAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(PdfFile());
        _resources.Setup(r => r.DeleteAsync(5, "u1", false)).ReturnsAsync(Saved());

        await Controller().DeleteConfirmed(5);

        _storage.Verify(s => s.DeleteAsync("resources/x.pdf", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteConfirmed_AlsoRemovesTheCoverOfABook()
    {
        var book = new ResourceFile
        {
            ResourceId = 5, StorageKey = "resources/b.epub", ContentType = "application/epub+zip",
            CoverKey = "covers/c.jpg", CoverContentType = "image/jpeg"
        };
        _resources.Setup(r => r.GetFileAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(book);
        _resources.Setup(r => r.DeleteAsync(5, "u1", false)).ReturnsAsync(Saved());

        await Controller().DeleteConfirmed(5);

        _storage.Verify(s => s.DeleteAsync("resources/b.epub", It.IsAny<CancellationToken>()), Times.Once);
        _storage.Verify(s => s.DeleteAsync("covers/c.jpg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteConfirmed_DoesNotTouchStorage_WhenResourceHasNoFile()
    {
        _resources.Setup(r => r.GetFileAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync((ResourceFile?)null);
        _resources.Setup(r => r.DeleteAsync(5, "u1", false)).ReturnsAsync(Saved());

        await Controller().DeleteConfirmed(5);

        _storage.Verify(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteConfirmed_WhenRefused_DoesNotRemoveTheFile()
    {
        _resources.Setup(r => r.GetFileAsync(5, It.IsAny<ResourceViewer>())).ReturnsAsync(PdfFile());
        _resources.Setup(r => r.DeleteAsync(5, "u1", false)).ReturnsAsync(Failed(ServiceError.Forbidden));

        await Controller().DeleteConfirmed(5);

        _storage.Verify(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---------- uploading ----------

    [Fact]
    public async Task Upload_Get_ReturnsTheFormWithOptions()
    {
        var result = await Controller().Upload();

        var model = Assert.IsType<ResourceUploadViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.NotEmpty(model.AllLicenses);
        Assert.NotEmpty(model.AllCategories);
        Assert.NotEmpty(model.AllGradeLevels);
    }

    // ---------- writing a document in the editor ----------

    private static ResourceWriteViewModel ValidDocument() => new()
    {
        Title = "Дроби",
        Author = "Автор",
        Content = "# Дроби\n\n$\\frac{1}{2}$",
        LicenseId = 1,
        SelectedCategoryIds = { 1 },
        SelectedGradeLevelIds = { 1 }
    };

    [Fact]
    public async Task Write_Get_ReturnsAnEmptyFormWithOptions()
    {
        var result = await Controller(roles: Roles.Teacher).Write();

        var model = Assert.IsType<ResourceWriteViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(string.Empty, model.Content);
        Assert.NotEmpty(model.AllLicenses);
        Assert.NotEmpty(model.AllCategories);
        Assert.NotEmpty(model.AllGradeLevels);
    }

    [Fact]
    public async Task Write_Post_SavesTheDocumentAndOpensIt()
    {
        _uploads.Setup(u => u.CreateDocumentAsync(It.IsAny<ResourceInput>(), "# Дроби\n\n$\\frac{1}{2}$", "u1", It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 42, Title = "Дроби" }));
        var controller = Controller(roles: Roles.Teacher);

        var result = await controller.Write(ValidDocument());

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ResourcesController.Details), redirect.ActionName);
        Assert.Equal(42, redirect.RouteValues!["id"]);
        Assert.Equal("Документът Дроби е запазен.", controller.TempData["SuccessMessage"]);
        _uploads.Verify(u => u.CreateDocumentAsync(
            It.Is<ResourceInput>(i => i.Title == "Дроби" && i.Kind == ResourceKind.Upload && i.LicenseId == 1),
            It.IsAny<string>(), "u1", It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Write_Post_WithoutSubjectsOrGrades_ShowsTheFormAgain()
    {
        var form = ValidDocument();
        form.SelectedCategoryIds.Clear();
        form.SelectedGradeLevelIds.Clear();
        var controller = Controller(roles: Roles.Teacher);

        var result = await controller.Write(form);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(form, view.Model);
        Assert.True(controller.ModelState.ContainsKey(nameof(ResourceWriteViewModel.SelectedCategoryIds)));
        Assert.True(controller.ModelState.ContainsKey(nameof(ResourceWriteViewModel.SelectedGradeLevelIds)));
        Assert.NotEmpty(form.AllLicenses);
        _uploads.Verify(u => u.CreateDocumentAsync(It.IsAny<ResourceInput>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Write_Post_WhenTheServiceRefuses_KeepsTheTextAndShowsTheReason()
    {
        _uploads.Setup(u => u.CreateDocumentAsync(It.IsAny<ResourceInput>(), It.IsAny<string>(), "u1", It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Conflict, "Този файл вече е качен в библиотеката."));
        var form = ValidDocument();
        var controller = Controller(roles: Roles.Teacher);

        var result = await controller.Write(form);

        var model = Assert.IsType<ResourceWriteViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(form.Content, model.Content);
        Assert.Equal("Този файл вече е качен в библиотеката.", controller.ModelState[string.Empty]!.Errors[0].ErrorMessage);
    }

    [Fact]
    public void PreviewMarkdown_ReturnsTheRenderedHtml()
    {
        _markdown.Setup(m => m.RenderToHtml("# Урок\n\nТекст")).Returns("<h1>Урок</h1>");

        var result = Controller(roles: Roles.Teacher).PreviewMarkdown("# Урок\r\n\r\nТекст");

        var content = Assert.IsType<ContentResult>(result);
        Assert.Equal("<h1>Урок</h1>", content.Content);
        Assert.StartsWith("text/html", content.ContentType);
    }

    [Fact]
    public void PreviewMarkdown_Empty_IsAnEmptyPreview()
    {
        _markdown.Setup(m => m.RenderToHtml(string.Empty)).Returns(string.Empty);

        var content = Assert.IsType<ContentResult>(Controller(roles: Roles.Teacher).PreviewMarkdown(null));

        Assert.Equal(string.Empty, content.Content);
    }

    [Fact]
    public void PreviewMarkdown_TooLong_IsRefused()
    {
        var result = Controller(roles: Roles.Teacher).PreviewMarkdown(new string('а', MarkdownDocument.MaxLength + 1));

        Assert.IsType<BadRequestResult>(result);
        _markdown.Verify(m => m.RenderToHtml(It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(nameof(ResourcesController.Write), new[] { typeof(ResourceWriteViewModel), typeof(SchoolLibrary.Services.Courses.ICourseService) })]
    [InlineData(nameof(ResourcesController.EditText), new[] { typeof(int), typeof(ResourceEditTextViewModel) })]
    [InlineData(nameof(ResourcesController.PreviewMarkdown), new[] { typeof(string) })]
    public void WriteAndPreview_AreOnlyForTeachersAndAdministrators(string action, Type[] parameters)
    {
        var method = typeof(ResourcesController).GetMethod(action, parameters)!;
        var authorize = method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single();

        Assert.Equal(Roles.TeacherOrAdministrator, authorize.Roles);
        Assert.NotEmpty(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
        Assert.NotEmpty(method.GetCustomAttributes(typeof(RequestSizeLimitAttribute), false));
    }

    // ---------- editing the text of a document ----------

    [Fact]
    public async Task EditText_Get_ShowsTheText()
    {
        _uploads.Setup(u => u.GetDocumentTextAsync(5, "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<DocumentText>.Success(new DocumentText(5, "Дроби", "# Дроби")));

        var result = await Controller(roles: Roles.Teacher).EditText(5);

        var model = Assert.IsType<ResourceEditTextViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(5, model.Id);
        Assert.Equal("Дроби", model.Title);
        Assert.Equal("# Дроби", model.Content);
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    public async Task EditText_Get_WhenRefused_IsTheErrorPage(ServiceError error, Type expected)
    {
        _uploads.Setup(u => u.GetDocumentTextAsync(5, "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<DocumentText>.Failure(error, "не"));

        var result = await Controller(roles: Roles.Teacher).EditText(5);

        Assert.IsType(expected, result);
    }

    [Fact]
    public async Task EditText_Post_SavesAndOpensTheDocument()
    {
        _uploads.Setup(u => u.UpdateDocumentAsync(5, "# Нов", "u1", false, It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 5, Title = "Дроби" }));
        var controller = Controller(roles: Roles.Teacher);

        var result = await controller.EditText(5, new ResourceEditTextViewModel { Id = 5, Content = "# Нов" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ResourcesController.Details), redirect.ActionName);
        Assert.Equal(5, redirect.RouteValues!["id"]);
        Assert.Equal("Документът Дроби е запазен.", controller.TempData["SuccessMessage"]);
    }

    [Fact]
    public async Task EditText_Post_WhenRefused_KeepsTheTextAndTakesTheTitleFromTheDocument()
    {
        _uploads.Setup(u => u.UpdateDocumentAsync(5, It.IsAny<string>(), "u1", false, It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Conflict, "Този файл вече е качен в библиотеката."));
        _uploads.Setup(u => u.GetDocumentTextAsync(5, "u1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<DocumentText>.Success(new DocumentText(5, "Дроби", "# Стар")));
        var controller = Controller(roles: Roles.Teacher);

        // A title sent with the form is never used
        var result = await controller.EditText(5, new ResourceEditTextViewModel { Id = 5, Title = "<подменено>", Content = "# Нов" });

        var model = Assert.IsType<ResourceEditTextViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("# Нов", model.Content);
        Assert.Equal("Дроби", model.Title);
        Assert.Equal("Този файл вече е качен в библиотеката.", controller.ModelState[string.Empty]!.Errors[0].ErrorMessage);
    }

    [Fact]
    public async Task EditText_Post_Forbidden_IsForbid()
    {
        _uploads.Setup(u => u.UpdateDocumentAsync(5, It.IsAny<string>(), "u1", false, It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Forbidden, "не"));

        var result = await Controller(roles: Roles.Teacher).EditText(5, new ResourceEditTextViewModel { Id = 5, Content = "# Нов" });

        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task EditText_Post_WithAnotherId_IsNotFound()
    {
        var result = await Controller(roles: Roles.Teacher).EditText(5, new ResourceEditTextViewModel { Id = 6, Content = "# Нов" });

        Assert.IsType<NotFoundResult>(result);
        _uploads.Verify(u => u.UpdateDocumentAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---------- pictures in written documents ----------

    // Url.Action without routing: "/{controller}/{action}/{id}" from the values the controller passes
    private static void UseSimpleUrls(Controller controller)
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.Action(It.IsAny<Microsoft.AspNetCore.Mvc.Routing.UrlActionContext>()))
            .Returns((Microsoft.AspNetCore.Mvc.Routing.UrlActionContext c) =>
                $"/Resources/{c.Action}/{new Microsoft.AspNetCore.Routing.RouteValueDictionary(c.Values)["id"]}");
        controller.Url = url.Object;
    }

    [Fact]
    public async Task UploadImage_ReturnsTheAddressAndTheName()
    {
        var images = new Mock<IDocumentImageService>();
        images.Setup(i => i.UploadAsync(It.Is<UploadedFile>(f => f.FileName == "схема.png"), "u1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<DocumentImage>.Success(new DocumentImage
            {
                StorageKey = "documents/0f8fad5bd9cb469fa16570867728950e.png", FileName = "схема.png"
            }));
        var controller = Controller(roles: Roles.Teacher);
        UseSimpleUrls(controller);

        var result = await controller.UploadImage(FormFile("схема.png", new byte[] { 1, 2, 3 }), images.Object, default);

        var json = Assert.IsType<JsonResult>(result);
        var data = System.Text.Json.JsonSerializer.SerializeToElement(json.Value);
        Assert.Equal("/Resources/Image/0f8fad5bd9cb469fa16570867728950e", data.GetProperty("url").GetString());
        Assert.Equal("схема", data.GetProperty("name").GetString());
    }

    [Fact]
    public async Task UploadImage_Refused_IsABadRequestWithTheReason()
    {
        var images = new Mock<IDocumentImageService>();
        images.Setup(i => i.UploadAsync(It.IsAny<UploadedFile>(), "u1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<DocumentImage>.Failure(ServiceError.Invalid, "Разрешени са само изображения PNG, JPEG, GIF и WebP."));

        var result = await Controller(roles: Roles.Teacher).UploadImage(FormFile("a.svg", new byte[] { 1 }), images.Object, default);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var data = System.Text.Json.JsonSerializer.SerializeToElement(bad.Value);
        Assert.Contains("PNG", data.GetProperty("error").GetString());
    }

    [Fact]
    public async Task UploadImage_WithoutAFile_IsABadRequest()
    {
        var images = new Mock<IDocumentImageService>();

        var result = await Controller(roles: Roles.Teacher).UploadImage(null, images.Object, default);

        Assert.IsType<BadRequestObjectResult>(result);
        images.Verify(i => i.UploadAsync(It.IsAny<UploadedFile>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Image_ReturnsThePictureForAKnownId()
    {
        var id = Guid.NewGuid();
        var images = new Mock<IDocumentImageService>();
        images.Setup(i => i.OpenAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StoredDocumentImage(new MemoryStream(new byte[] { 1 }), "image/png"));
        var controller = Controller(null);

        var result = await controller.Image(id.ToString("N"), images.Object, default);

        var file = Assert.IsType<FileStreamResult>(result);
        Assert.Equal("image/png", file.ContentType);
        Assert.Contains("max-age", controller.Response.Headers.CacheControl.ToString());
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("")]
    public async Task Image_BadOrUnknownId_IsNotFound(string id)
    {
        var images = new Mock<IDocumentImageService>();

        Assert.IsType<NotFoundResult>(await Controller(null).Image(id, images.Object, default));
    }

    [Fact]
    public void UploadImage_IsOnlyForTeachersAndAdministrators_AndImageIsOpen()
    {
        var upload = typeof(ResourcesController).GetMethod(nameof(ResourcesController.UploadImage))!;
        var authorize = upload.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single();
        Assert.Equal(Roles.TeacherOrAdministrator, authorize.Roles);
        Assert.NotEmpty(upload.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
        Assert.NotEmpty(upload.GetCustomAttributes(typeof(RequestSizeLimitAttribute), false));

        var image = typeof(ResourcesController).GetMethod(nameof(ResourcesController.Image))!;
        Assert.NotEmpty(image.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), false));
    }

    // ---------- editing an uploaded resource and replacing its file ----------

    private static Resource UploadedResource() => new()
    {
        Id = 5,
        Title = "Учебник",
        Kind = ResourceKind.Upload,
        OwnerId = "u1",
        File = new ResourceFile { ResourceId = 5, FileName = "учебник.pdf", SizeBytes = 2048, ContentType = "application/pdf" }
    };

    private static Microsoft.AspNetCore.Http.IFormFile FormFile(string name, byte[] bytes) =>
        new Microsoft.AspNetCore.Http.FormFile(new MemoryStream(bytes), 0, bytes.Length, "File", name)
        {
            Headers = new Microsoft.AspNetCore.Http.HeaderDictionary(),
            ContentType = "application/octet-stream"
        };

    [Fact]
    public async Task Edit_OfAnUpload_ShowsTheFileInsteadOfTheLink()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));

        var form = Assert.IsType<ResourceFormViewModel>(Assert.IsType<ViewResult>(await Controller().Edit(5)).Model);

        Assert.True(form.IsUpload);
        Assert.Equal("учебник.pdf", form.FileName);
        Assert.Equal(2048, form.FileSizeBytes);
    }

    [Fact]
    public async Task Edit_PostOfAnUpload_DoesNotNeedALink()
    {
        var form = ValidForm();
        form.Id = 5;
        form.Kind = ResourceKind.Upload;
        form.Url = string.Empty;
        var controller = Controller();
        controller.ModelState.AddModelError(nameof(form.Url), "Уеб адресът е задължителен");
        _resources.Setup(r => r.UpdateAsync(5, It.IsAny<ResourceInput>(), "u1", false))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));

        var result = await controller.Edit(5, form);

        Assert.IsType<RedirectToActionResult>(result);
        _resources.Verify(r => r.UpdateAsync(5, It.Is<ResourceInput>(i => i.Kind == ResourceKind.Upload), "u1", false));
    }

    [Fact]
    public async Task Edit_PostOfAnUpload_WhenRefused_ShowsTheFileAgain()
    {
        var form = ValidForm();
        form.Id = 5;
        form.Kind = ResourceKind.Upload;
        _resources.Setup(r => r.UpdateAsync(5, It.IsAny<ResourceInput>(), "u1", false))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Invalid, "Невалидно"));
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));

        var view = Assert.IsType<ViewResult>(await Controller().Edit(5, form));

        Assert.Equal("учебник.pdf", Assert.IsType<ResourceFormViewModel>(view.Model).FileName);
    }

    [Fact]
    public async Task ReplaceFile_ShowsTheCurrentFile()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));

        var view = Assert.IsType<ViewResult>(await Controller().ReplaceFile(5));

        var model = Assert.IsType<ResourceReplaceFileViewModel>(view.Model);
        Assert.Equal("Учебник", model.Title);
        Assert.Equal("учебник.pdf", model.CurrentFileName);
    }

    [Fact]
    public async Task ReplaceFile_OfAResourceWithALink_IsNotFound()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false))
            .ReturnsAsync(ServiceResult<Resource>.Success(new Resource { Id = 5, Title = "Връзка", Kind = ResourceKind.Lesson }));

        Assert.IsType<NotFoundResult>(await Controller().ReplaceFile(5));
    }

    [Fact]
    public async Task ReplaceFile_OfAnotherTeachersUpload_IsForbidden()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Forbidden, "Не"));

        Assert.IsType<ForbidResult>(await Controller().ReplaceFile(5));
    }

    [Fact]
    public async Task ReplaceFile_Post_ReplacesAndGoesToTheDetails()
    {
        _uploads.Setup(u => u.ReplaceFileAsync(5, It.IsAny<UploadedFile>(), "u1", false, It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        var controller = Controller();

        var result = Assert.IsType<RedirectToActionResult>(await controller.ReplaceFile(5,
            new ResourceReplaceFileViewModel { Id = 5, File = FormFile("нов.pdf", new byte[] { 0x25, 0x50 }) }));

        Assert.Equal(nameof(ResourcesController.Details), result.ActionName);
        Assert.Contains("сменен", controller.TempDataText("SuccessMessage"));
        _uploads.Verify(u => u.ReplaceFileAsync(5, It.Is<UploadedFile>(f => f.FileName == "нов.pdf"), "u1", false,
            null, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task ReplaceFile_SentInTheBackground_ReturnsTheAddressToOpen()
    {
        _uploads.Setup(u => u.ReplaceFileAsync(5, It.IsAny<UploadedFile>(), "u1", false, It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.Action(It.Is<Microsoft.AspNetCore.Mvc.Routing.UrlActionContext>(c => c.Action == nameof(ResourcesController.Details))))
            .Returns("/Resources/Details/5");
        var controller = Controller();
        controller.Url = url.Object;
        controller.Request.Headers.XRequestedWith = "fetch";

        var result = Assert.IsType<JsonResult>(await controller.ReplaceFile(5,
            new ResourceReplaceFileViewModel { Id = 5, File = FormFile("нов.pdf", new byte[] { 0x25, 0x50 }) }));

        Assert.Equal("{ url = /Resources/Details/5 }", result.Value!.ToString());
        Assert.Contains("сменен", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task WrittenDocument_PassesItsPicture()
    {
        _uploads.Setup(u => u.CreateDocumentAsync(It.IsAny<ResourceInput>(), It.IsAny<string>(), "u1", It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        _uploads.Setup(u => u.UpdateDocumentAsync(5, "# Нов", "u1", false, It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        var form = ValidDocument();
        form.Cover = FormFile("cover.jpg", new byte[] { 0xFF, 0xD8, 0xFF });

        await Controller(roles: Roles.Teacher).Write(form);
        await Controller(roles: Roles.Teacher).EditText(5, new ResourceEditTextViewModel { Id = 5, Content = "# Нов", Cover = form.Cover });

        _uploads.Verify(u => u.CreateDocumentAsync(It.IsAny<ResourceInput>(), It.IsAny<string>(), "u1",
            It.Is<UploadedFile?>(c => c != null && c.Length == 3), It.IsAny<CancellationToken>()));
        _uploads.Verify(u => u.UpdateDocumentAsync(5, "# Нов", "u1", false,
            It.Is<UploadedFile?>(c => c != null && c.Length == 3), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task ReplaceFile_Post_PassesTheCoverOfAPdf()
    {
        _uploads.Setup(u => u.ReplaceFileAsync(5, It.IsAny<UploadedFile>(), "u1", false, It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));

        await Controller().ReplaceFile(5, new ResourceReplaceFileViewModel
        {
            Id = 5,
            File = FormFile("нов.pdf", new byte[] { 0x25, 0x50 }),
            Cover = FormFile("cover.jpg", new byte[] { 0xFF, 0xD8, 0xFF })
        });

        _uploads.Verify(u => u.ReplaceFileAsync(5, It.IsAny<UploadedFile>(), "u1", false,
            It.Is<UploadedFile?>(c => c != null && c.FileName == "cover.jpg"), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task ReplaceFile_PostWithoutAFile_ShowsTheFormAgain()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        var controller = Controller();

        var view = Assert.IsType<ViewResult>(await controller.ReplaceFile(5, new ResourceReplaceFileViewModel { Id = 5 }));

        Assert.False(controller.ModelState.IsValid);
        Assert.Equal("учебник.pdf", Assert.IsType<ResourceReplaceFileViewModel>(view.Model).CurrentFileName);
        _uploads.Verify(u => u.ReplaceFileAsync(It.IsAny<int>(), It.IsAny<UploadedFile>(), It.IsAny<string>(), It.IsAny<bool>(),
            It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReplaceFile_PostRefused_ShowsTheReason()
    {
        _resources.Setup(r => r.GetForEditAsync(5, "u1", false)).ReturnsAsync(ServiceResult<Resource>.Success(UploadedResource()));
        _uploads.Setup(u => u.ReplaceFileAsync(5, It.IsAny<UploadedFile>(), "u1", false, It.IsAny<UploadedFile?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<Resource>.Failure(ServiceError.Conflict, "Това е същият файл, който вече е качен."));
        var controller = Controller();

        Assert.IsType<ViewResult>(await controller.ReplaceFile(5,
            new ResourceReplaceFileViewModel { Id = 5, File = FormFile("same.pdf", new byte[] { 0x25 }) }));

        Assert.Contains(controller.ModelState[string.Empty]!.Errors, e => e.ErrorMessage.Contains("същият файл"));
    }

    [Fact]
    public async Task ReplaceFile_PostWithAnotherId_IsNotFound()
    {
        Assert.IsType<NotFoundResult>(await Controller().ReplaceFile(5, new ResourceReplaceFileViewModel { Id = 6 }));
    }
}
