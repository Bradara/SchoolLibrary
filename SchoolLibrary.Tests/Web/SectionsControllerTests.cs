using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

public class SectionsControllerTests
{
    private readonly Mock<ISectionService> _sections = new();
    private readonly Mock<IQuestionBankService> _questions = new();
    private readonly Mock<SchoolLibrary.Services.Categories.ICategoryService> _categories = new();
    private readonly Mock<SchoolLibrary.Services.GradeLevels.IGradeLevelService> _gradeLevels = new();

    public SectionsControllerTests()
    {
        // The manage page always asks for the owner's other sections (the move-to picker)
        _sections.Setup(s => s.GetAllForOwnerAsync(It.IsAny<string>())).ReturnsAsync(new List<Section>());
    }

    private SectionsController Controller(string userId, params string[] roles) =>
        new SectionsController(_sections.Object, _questions.Object, _categories.Object, _gradeLevels.Object).WithUser(userId, roles);

    private static PagedResult<SectionListItem> EmptyPage() =>
        new(new List<SectionListItem>(), totalCount: 0, page: 1, pageSize: 10);

    // ---------- Index ----------

    [Fact]
    public async Task Index_ForATeacher_ListsOnlyTheirSections()
    {
        _sections.Setup(s => s.GetManagedAsync("t1", It.IsAny<int>(), It.IsAny<int>(), It.IsAny<SectionFilter?>())).ReturnsAsync(EmptyPage());

        Assert.IsType<ViewResult>(await Controller("t1", Roles.Teacher).Index());
        _sections.Verify(s => s.GetManagedAsync("t1", 1, SectionsController.PageSize, SectionFilter.None), Times.Once);
    }

    [Fact]
    public async Task Index_ForAnAdministrator_ListsEverySection()
    {
        _sections.Setup(s => s.GetManagedAsync(null, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<SectionFilter?>())).ReturnsAsync(EmptyPage());

        var result = await Controller("admin", Roles.Administrator).Index();

        Assert.True(Assert.IsType<SectionIndexViewModel>(Assert.IsType<ViewResult>(result).Model).ShowOwner);
        _sections.Verify(s => s.GetManagedAsync(null, 1, It.IsAny<int>(), It.IsAny<SectionFilter?>()), Times.Once);
    }

    [Fact]
    public async Task Index_WithFilters_PassesThemToTheListAndTheTiles()
    {
        var expected = new SectionFilter("дроби", 3, 5);
        _sections.Setup(s => s.GetManagedAsync("t1", 2, It.IsAny<int>(), expected)).ReturnsAsync(EmptyPage());
        _sections.Setup(s => s.GetSubjectFacetsAsync("t1", expected)).ReturnsAsync(new List<SchoolLibrary.Services.Resources.SubjectFacet>
        {
            new(3, "Математика", "bi-calculator", "#1d4ed8", 4)
        });
        _categories.Setup(c => c.GetOptionsAsync()).ReturnsAsync(new List<Category> { new() { Id = 3, Name = "Математика" } });
        _gradeLevels.Setup(g => g.GetAllAsync()).ReturnsAsync(new List<GradeLevel> { new() { Id = 5, Number = 5 } });

        var result = await Controller("t1", Roles.Teacher).Index("  дроби ", 3, 5, 2);

        var model = Assert.IsType<SectionIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(new SectionQuery("дроби", 3, 5), model.Query);
        Assert.False(model.ShowTiles); // a subject is chosen
        Assert.False(model.ShowOwner);
        Assert.Equal(new[] { "„дроби“", "Математика", "V клас" }, model.ActiveFilters.Select(f => f.Label));
        Assert.Equal(new SectionQuery("дроби", null, 5), model.ActiveFilters[1].Without);
    }

    [Fact]
    public async Task Index_BlankSearch_IsNoFilter()
    {
        _sections.Setup(s => s.GetManagedAsync("t1", 1, It.IsAny<int>(), SectionFilter.None)).ReturnsAsync(EmptyPage());

        var result = await Controller("t1", Roles.Teacher).Index("   ");

        Assert.False(Assert.IsType<SectionIndexViewModel>(Assert.IsType<ViewResult>(result).Model).Query.HasFilters);
    }

    [Fact]
    public async Task Index_WithoutASubject_NamesTheFilter()
    {
        _sections.Setup(s => s.GetManagedAsync("t1", 1, It.IsAny<int>(), new SectionFilter(null, SectionFilter.NoSubject, null))).ReturnsAsync(EmptyPage());

        var result = await Controller("t1", Roles.Teacher).Index(categoryId: SectionFilter.NoSubject);

        var model = Assert.IsType<SectionIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("Без предмет", Assert.Single(model.ActiveFilters).Label);
    }

    // ---------- Questions ----------

    [Fact]
    public async Task Questions_OffersEverySectionToMoveTo_GroupedByTeacher()
    {
        var bank = new Mock<IQuizCompositionService>();
        bank.Setup(b => b.SearchBankAsync(null, It.IsAny<BankFilter>(), 1, It.IsAny<int>()))
            .ReturnsAsync(new BankOffer([], new PagedResult<BankQuestion>([], 0, 1, 20), null));
        _sections.Setup(s => s.GetAllForOwnerAsync(null, null, null)).ReturnsAsync(new List<Section>
        {
            new() { Id = 1, Name = "Математика", OwnerId = "t1", Owner = new ApplicationUser { FirstName = "Ана", LastName = "А" } },
            new() { Id = 2, Name = "Дроби", ParentId = 1, OwnerId = "t1" },
            new() { Id = 3, Name = "История" }
        });

        var result = await Controller("admin", Roles.Administrator).Questions(bank.Object, new BankQuery("дроби"));

        var model = Assert.IsType<BankQuestionsViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.True(model.ShowOwners);
        Assert.Equal(new[] { "Ана А", "Изтрит профил" }, model.Targets.Select(t => t.Owner));
        Assert.Equal(new[] { "Математика", "Математика > Дроби" }, model.Targets[0].Sections.Select(s => s.Path));
    }

    [Fact]
    public async Task MoveAndDelete_FromTheQuestionsView_ReturnThere()
    {
        const string back = "/Sections/Questions?search=x";
        _questions.Setup(q => q.MoveQuestionsAsync(It.IsAny<IReadOnlyCollection<int>>(), 8, "t1", false)).ReturnsAsync(ServiceResult<int>.Success(1));
        _questions.Setup(q => q.DeleteQuestionsAsync(It.IsAny<IReadOnlyCollection<int>>(), "t1", false))
            .ReturnsAsync(ServiceResult<QuestionDeleteSummary>.Success(new QuestionDeleteSummary(2, 0)));
        var controller = Controller("t1", Roles.Teacher);
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.IsLocalUrl(back)).Returns(true);
        controller.Url = url.Object;

        Assert.Equal(back, Assert.IsType<LocalRedirectResult>(await controller.MoveQuestions(0, [1, 2, 3], 8, back)).Url);
        Assert.StartsWith("Не са преместени 2", controller.TempDataText("ErrorMessage"));
        Assert.Equal(back, Assert.IsType<LocalRedirectResult>(await controller.DeleteQuestions(0, [1, 2], back)).Url);
        Assert.Equal(back, Assert.IsType<LocalRedirectResult>(await controller.DeleteQuestions(0, [], back)).Url);
    }

    [Theory]
    [InlineData(Roles.Teacher, "t1")]
    [InlineData(Roles.Administrator, null)]
    public async Task Questions_SearchesTheOwnBank_OrEveryoneForAnAdministrator(string role, string? ownerId)
    {
        var offer = new BankOffer([], new PagedResult<BankQuestion>([], 0, 1, 20), SectionId: null);
        var bank = new Mock<IQuizCompositionService>();
        bank.Setup(b => b.SearchBankAsync(ownerId, new BankFilter("дроби", 3, 5, 7), 2, It.IsAny<int>())).ReturnsAsync(offer);

        var result = await Controller("t1", role).Questions(bank.Object, new BankQuery("дроби", 3, 5, 7), 2);

        var model = Assert.IsType<BankQuestionsViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Same(offer, model.Offer);
        Assert.Equal(new BankQuery("дроби", 3, 5), model.Query); // the topic is not among the offered ones
    }

    [Theory]
    [InlineData("/Sections/Questions?page=2#q-9", true)]
    [InlineData("https://evil.example/", false)]
    public async Task EditQuestion_Post_ReturnsOnlyToALocalAddress(string returnUrl, bool local)
    {
        _questions.Setup(q => q.UpdateAsync(9, It.IsAny<QuestionInput>(), "t1", false))
            .ReturnsAsync(ServiceResult<Question>.Success(new Question()));
        var controller = Controller("t1", Roles.Teacher);
        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.IsLocalUrl(It.IsAny<string>())).Returns((string u) => u.StartsWith('/'));
        controller.Url = url.Object;

        var result = await controller.EditQuestion(5, 9, new QuestionFormViewModel(), returnUrl);

        if (local)
        {
            Assert.Equal(returnUrl, Assert.IsType<LocalRedirectResult>(result).Url);
        }
        else
        {
            Assert.Equal("Details", Assert.IsType<RedirectToActionResult>(result).ActionName);
        }
    }

    // ---------- Details ----------

    [Fact]
    public async Task Details_ForOwnSection_ShowsItWithSubsectionsAndQuestions()
    {
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync(new Section { Id = 5, OwnerId = "t1", Name = "Дроби" });
        _sections.Setup(s => s.GetChildrenAsync(5)).ReturnsAsync(new List<SectionListItem>());
        _sections.Setup(s => s.GetAncestorsAsync(5)).ReturnsAsync(new List<Section>());
        _questions.Setup(q => q.GetBySectionAsync(5)).ReturnsAsync(new List<Question>());

        var result = await Controller("t1", Roles.Teacher).Details(5);

        var model = Assert.IsType<SectionManageViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(5, model.Section.Id);
    }

    // ---------- Create (subsection) ----------

    [Fact]
    public async Task Create_Get_WithParent_ShowsTheParentContext()
    {
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync(new Section { Id = 5, OwnerId = "t1", Name = "Корен" });

        var result = await Controller("t1", Roles.Teacher).Create(parentId: 5);

        var model = Assert.IsType<SectionFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(5, model.ParentId);
        Assert.Equal("Корен", model.ParentName);
    }

    [Fact]
    public async Task Create_Get_WithMissingParent_ReturnsNotFound()
    {
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync((Section?)null);

        Assert.IsType<NotFoundResult>(await Controller("t1", Roles.Teacher).Create(parentId: 5));
    }

    [Fact]
    public async Task Create_Get_WithAnotherTeachersParent_ReturnsForbid()
    {
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync(new Section { Id = 5, OwnerId = "someone-else" });

        Assert.IsType<ForbidResult>(await Controller("t1", Roles.Teacher).Create(parentId: 5));
    }

    [Fact]
    public async Task Create_Post_WithParent_CreatesTheSubsection()
    {
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync(new Section { Id = 5, OwnerId = "t1", Name = "Корен" });
        _sections.Setup(s => s.CreateAsync(It.IsAny<SectionInput>(), "t1", 5))
            .ReturnsAsync(ServiceResult<Section>.Success(new Section { Id = 8, Name = "Дете" }));

        var result = await Controller("t1", Roles.Teacher)
            .Create(new SectionFormViewModel { Name = "Дете", ParentId = 5 });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(8, redirect.RouteValues!["id"]);
        _sections.Verify(s => s.CreateAsync(It.IsAny<SectionInput>(), "t1", 5), Times.Once);
    }

    [Fact]
    public async Task Details_Missing_ReturnsNotFound()
    {
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync((Section?)null);

        Assert.IsType<NotFoundResult>(await Controller("t1", Roles.Teacher).Details(5));
    }

    [Fact]
    public async Task Details_ForAnotherTeachersSection_ReturnsForbid()
    {
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync(new Section { Id = 5, OwnerId = "someone-else" });

        Assert.IsType<ForbidResult>(await Controller("t1", Roles.Teacher).Details(5));
    }

    // ---------- Create ----------

    [Fact]
    public async Task Create_Post_Success_RedirectsToTheNewSection()
    {
        _sections.Setup(s => s.CreateAsync(It.Is<SectionInput>(i => i.Name == "Дроби"), "t1"))
            .ReturnsAsync(ServiceResult<Section>.Success(new Section { Id = 7, Name = "Дроби" }));

        var result = await Controller("t1", Roles.Teacher).Create(new SectionFormViewModel { Name = "Дроби" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(7, redirect.RouteValues!["id"]);
    }

    [Fact]
    public async Task Create_Post_PassesTheChosenSubjectsAndGrades()
    {
        _sections.Setup(s => s.CreateAsync(It.IsAny<SectionInput>(), "t1", null))
            .ReturnsAsync(ServiceResult<Section>.Success(new Section { Id = 7, Name = "Дроби" }));

        await Controller("t1", Roles.Teacher).Create(new SectionFormViewModel
        {
            Name = "Дроби",
            SelectedCategoryIds = [3, 4],
            SelectedGradeLevelIds = [5]
        });

        _sections.Verify(s => s.CreateAsync(It.Is<SectionInput>(i =>
            i.CategoryIds!.SequenceEqual(new[] { 3, 4 }) && i.GradeLevelIds!.SequenceEqual(new[] { 5 })), "t1", null), Times.Once);
    }

    [Fact]
    public async Task Create_Post_ServiceRefuses_RedisplaysTheFormWithTheChoices()
    {
        _sections.Setup(s => s.CreateAsync(It.IsAny<SectionInput>(), "t1", null))
            .ReturnsAsync(ServiceResult<Section>.Failure(ServiceError.Invalid, "Избран е непознат предмет."));
        _categories.Setup(c => c.GetOptionsAsync()).ReturnsAsync(new List<Category> { new() { Id = 3, Name = "Математика" } });

        var controller = Controller("t1", Roles.Teacher);
        var result = await controller.Create(new SectionFormViewModel { Name = "Дроби", SelectedCategoryIds = [999] });

        var model = Assert.IsType<SectionFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Single(model.AllCategories);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task Create_Post_Invalid_RedisplaysForm()
    {
        var controller = Controller("t1", Roles.Teacher);
        controller.ModelState.AddModelError("Name", "задължително");

        Assert.IsType<ViewResult>(await controller.Create(new SectionFormViewModel()));
        _sections.Verify(s => s.CreateAsync(It.IsAny<SectionInput>(), It.IsAny<string>()), Times.Never);
    }

    // ---------- Edit ----------

    [Fact]
    public async Task Edit_Get_MapsTheSectionIntoTheForm()
    {
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync(new Section { Id = 5, OwnerId = "t1", Name = "Старо", Description = "описание" });
        _sections.Setup(s => s.GetParentCandidatesAsync(5, "t1")).ReturnsAsync(new List<Section>
        {
            new() { Id = 1, Name = "Информатика" },
            new() { Id = 2, Name = "9 клас", ParentId = 1 }
        });

        var result = await Controller("t1", Roles.Teacher).Edit(5);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<SectionFormViewModel>(view.Model);
        Assert.Equal("Старо", model.Name);
        Assert.Equal("описание", model.Description);
        var choices = Assert.IsAssignableFrom<IReadOnlyList<SectionOption>>(view.ViewData["ParentChoices"]);
        Assert.Equal(new[] { "Информатика", "Информатика > 9 клас" }, choices.Select(c => c.Path));
    }

    [Fact]
    public async Task Edit_Post_Success_RedirectsToDetails()
    {
        _sections.Setup(s => s.UpdateAsync(5, It.IsAny<SectionInput>(), "t1", false))
            .ReturnsAsync(ServiceResult<Section>.Success(new Section { Id = 5 }));

        var result = await Controller("t1", Roles.Teacher).Edit(5, new SectionFormViewModel { Name = "Ново" });

        Assert.Equal("Details", Assert.IsType<RedirectToActionResult>(result).ActionName);
    }

    // ---------- Delete ----------

    [Fact]
    public async Task Delete_Success_RedirectsToIndex()
    {
        _sections.Setup(s => s.DeleteAsync(5, "t1", false))
            .ReturnsAsync(ServiceResult<Section>.Success(new Section { Id = 5, Name = "Дроби" }));

        var result = await Controller("t1", Roles.Teacher).Delete(5);

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
    }

    [Fact]
    public async Task Delete_Conflict_RedirectsToDetailsWithAnError()
    {
        _sections.Setup(s => s.DeleteAsync(5, It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(ServiceResult<Section>.Failure(ServiceError.Conflict, "съдържа въпроси"));

        var controller = Controller("t1", Roles.Teacher);
        var result = await controller.Delete(5);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal("съдържа въпроси", controller.TempDataText("ErrorMessage"));
    }

    // ---------- AddQuestion ----------

    [Fact]
    public async Task AddQuestion_Success_RedirectsToDetails()
    {
        _questions.Setup(q => q.CreateAsync(5, It.IsAny<QuestionInput>(), "t1", false))
            .ReturnsAsync(ServiceResult<Question>.Success(new Question()));

        var vm = new QuestionFormViewModel { Text = "В?", Options = new List<string> { "a", "b" }, CorrectIndex = 0 };
        var result = await Controller("t1", Roles.Teacher).AddQuestion(5, vm);

        Assert.Equal("Details", Assert.IsType<RedirectToActionResult>(result).ActionName);
    }

    [Fact]
    public async Task AddQuestion_Invalid_RedisplaysTheSectionPageWithTheQuestionKept()
    {
        _questions.Setup(q => q.CreateAsync(5, It.IsAny<QuestionInput>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(ServiceResult<Question>.Failure(ServiceError.Invalid, "Посочете кой е верният отговор."));
        _sections.Setup(s => s.GetByIdAsync(5)).ReturnsAsync(new Section { Id = 5, OwnerId = "t1" });
        _questions.Setup(q => q.GetBySectionAsync(5)).ReturnsAsync(new List<Question>());

        var controller = Controller("t1", Roles.Teacher);
        var vm = new QuestionFormViewModel { Text = "Моят въпрос", Options = new List<string> { "a", "b" }, CorrectIndex = -1 };
        var result = await controller.AddQuestion(5, vm);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Details", view.ViewName);
        var model = Assert.IsType<SectionManageViewModel>(view.Model);
        Assert.Equal("Моят въпрос", model.NewQuestion.Text);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task AddQuestion_MissingSection_ReturnsNotFound()
    {
        _questions.Setup(q => q.CreateAsync(It.IsAny<int>(), It.IsAny<QuestionInput>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(ServiceResult<Question>.Failure(ServiceError.NotFound, "Разделът не е намерен."));

        var vm = new QuestionFormViewModel { Text = "В?", Options = new List<string> { "a", "b" }, CorrectIndex = 0 };
        Assert.IsType<NotFoundResult>(await Controller("t1", Roles.Teacher).AddQuestion(5, vm));
    }

    // ---------- EditQuestion ----------

    [Fact]
    public async Task EditQuestion_Get_MapsTheBankQuestionIntoTheForm()
    {
        _questions.Setup(q => q.GetQuestionAsync(9)).ReturnsAsync(new Question
        {
            Id = 9,
            SectionId = 5,
            Text = "Въпрос?",
            Points = 3,
            Section = new Section { Id = 5, OwnerId = "t1" },
            Options = new List<AnswerOption>
            {
                new() { Text = "A", Order = 1, IsCorrect = false },
                new() { Text = "B", Order = 2, IsCorrect = true }
            }
        });

        var result = await Controller("t1", Roles.Teacher).EditQuestion(5, 9);

        var model = Assert.IsType<QuestionFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("Въпрос?", model.Text);
        Assert.Equal(new[] { "A", "B" }, model.Options);
        Assert.Equal(1, model.CorrectIndex);
        Assert.Equal(3, model.Points);
    }

    [Fact]
    public async Task EditQuestion_Get_ForAnotherTeachersSection_ReturnsForbid()
    {
        _questions.Setup(q => q.GetQuestionAsync(9)).ReturnsAsync(new Question
        {
            Id = 9,
            SectionId = 5,
            Section = new Section { Id = 5, OwnerId = "someone-else" }
        });

        Assert.IsType<ForbidResult>(await Controller("t1", Roles.Teacher).EditQuestion(5, 9));
    }

    [Fact]
    public async Task DeleteQuestion_Success_RedirectsToDetails()
    {
        _questions.Setup(q => q.DeleteAsync(9, "t1", false))
            .ReturnsAsync(ServiceResult<Question>.Success(new Question()));

        var result = await Controller("t1", Roles.Teacher).DeleteQuestion(5, 9);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(5, redirect.RouteValues!["id"]);
    }

    // ---------- MoveQuestions ----------

    [Fact]
    public async Task MoveQuestions_Success_RedirectsToDetailsWithACount()
    {
        _questions.Setup(q => q.MoveQuestionsAsync(It.IsAny<IReadOnlyCollection<int>>(), 8, "t1", false))
            .ReturnsAsync(ServiceResult<int>.Success(2));

        var controller = Controller("t1", Roles.Teacher);
        var result = await controller.MoveQuestions(5, new[] { 1, 2 }, targetSectionId: 8);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(5, redirect.RouteValues!["id"]);
        Assert.Equal("Преместени въпроси: 2.", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task MoveQuestions_WithNoSelection_RedirectsWithAnErrorWithoutCallingTheService()
    {
        var controller = Controller("t1", Roles.Teacher);
        var result = await controller.MoveQuestions(5, Array.Empty<int>(), targetSectionId: 8);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal("Изберете поне един въпрос.", controller.TempDataText("ErrorMessage"));
        _questions.Verify(q => q.MoveQuestionsAsync(It.IsAny<IReadOnlyCollection<int>>(),
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task MoveQuestions_MissingTarget_ReturnsNotFound()
    {
        _questions.Setup(q => q.MoveQuestionsAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.NotFound, "Разделът не е намерен."));

        Assert.IsType<NotFoundResult>(await Controller("t1", Roles.Teacher).MoveQuestions(5, new[] { 1 }, 8));
    }

    [Fact]
    public async Task MoveQuestions_ForAnotherTeachersTarget_ReturnsForbid()
    {
        _questions.Setup(q => q.MoveQuestionsAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Forbidden, "Нямате права за това действие."));

        Assert.IsType<ForbidResult>(await Controller("t1", Roles.Teacher).MoveQuestions(5, new[] { 1 }, 8));
    }

    // ---------- Import ----------

    [Fact]
    public async Task Import_Success_RedirectsToDetailsWithACount()
    {
        _questions.Setup(q => q.ImportAsync(5, It.IsAny<string>(), "t1", false))
            .ReturnsAsync(ServiceResult<ImportSummary>.Success(new ImportSummary(3, new List<string>())));

        var controller = Controller("t1", Roles.Teacher);
        var result = await controller.Import(5, "some aiken");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal("Импортирани въпроси: 3.", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Import_MissingSection_ReturnsNotFound()
    {
        _questions.Setup(q => q.ImportAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(ServiceResult<ImportSummary>.Failure(ServiceError.NotFound, "Разделът не е намерен."));

        Assert.IsType<NotFoundResult>(await Controller("t1", Roles.Teacher).Import(5, "x"));
    }

    [Fact]
    public void Import_AcceptsFilesWithPictures_UpTo20Megabytes()
    {
        var method = typeof(SectionsController).GetMethod(nameof(SectionsController.Import))!;
        var size = Attribute.GetCustomAttribute(method, typeof(RequestSizeLimitAttribute));
        var form = (RequestFormLimitsAttribute)Attribute.GetCustomAttribute(method, typeof(RequestFormLimitsAttribute))!;
        var bytes = SectionsController.MaxImportMegabytes * 1024L * 1024L;

        Assert.Equal(20, SectionsController.MaxImportMegabytes);
        Assert.Equal(bytes, form.MultipartBodyLengthLimit);
        Assert.Equal(bytes, form.ValueLengthLimit);
        Assert.NotNull(size); // its value is not public; the constant and the form limits are checked
    }
}
