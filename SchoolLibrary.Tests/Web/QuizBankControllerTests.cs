using Microsoft.AspNetCore.Mvc;
using Moq;
using SchoolLibrary.Controllers;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.GradeLevels;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The page that adds bank questions to a quiz.</summary>
public class QuizBankControllerTests
{
    private readonly Mock<IQuizService> _quizzes = new();
    private readonly Mock<IQuizItemService> _items = new();
    private readonly Mock<IQuizCompositionService> _composition = new();

    private static readonly BankQuery Query = new("дроби", 2, 1, 7, QuestionType.Matching);

    private QuizBankController Controller()
        => new QuizBankController(_quizzes.Object, _items.Object, _composition.Object, Mock.Of<ISectionService>(), Mock.Of<IGradeLevelService>())
            .WithUser("t1", Roles.Teacher);

    [Fact]
    public async Task Pick_ShowsTheOffer_AndForgetsATopicOutsideTheFilter()
    {
        var quiz = new Quiz { Id = 5, OwnerId = "t1" };
        var offer = new BankOffer([], new PagedResult<BankQuestion>([], 0, 1, 20), SectionId: null);
        _quizzes.Setup(q => q.GetByIdAsync(5)).ReturnsAsync(quiz);
        _composition.Setup(c => c.GetOfferAsync(quiz, new BankFilter("дроби", 2, 1, 7, QuestionType.Matching), 3, It.IsAny<int>())).ReturnsAsync(offer);

        var model = Assert.IsType<BankPickViewModel>(Assert.IsType<ViewResult>(await Controller().Pick(5, Query, 3)).Model);

        Assert.Same(offer, model.Offer);
        Assert.Equal(Query with { SectionId = null }, model.Query);
    }

    [Fact]
    public async Task Pick_ChecksTheQuizAndTheRights()
    {
        _quizzes.Setup(q => q.GetByIdAsync(6)).ReturnsAsync(new Quiz { Id = 6, OwnerId = "t2" });

        Assert.IsType<NotFoundResult>(await Controller().Pick(5, new BankQuery()));
        Assert.IsType<ForbidResult>(await Controller().Pick(6, new BankQuery()));
    }

    [Fact]
    public async Task Add_ReturnsToTheSameFiltersAndPage()
    {
        _items.Setup(i => i.AddQuestionsAsync(5, new[] { 8, 9 }, "t1", false)).ReturnsAsync(ServiceResult<int>.Success(2));
        var controller = Controller();

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.Add(5, [8, 9], Query, 2));

        Assert.Equal("Pick", redirect.ActionName);
        Assert.Equal(5, redirect.RouteValues!["id"]);
        Assert.Equal("дроби", redirect.RouteValues["search"]);
        Assert.Equal("7", redirect.RouteValues["sectionId"]);
        Assert.Equal("Matching", redirect.RouteValues["type"]);
        Assert.Equal("2", redirect.RouteValues["page"]);
        Assert.Equal("Добавени са 2 въпроса.", controller.TempDataText("SuccessMessage"));
    }

    [Fact]
    public async Task Add_NothingTicked_ShowsTheMessage()
    {
        _items.Setup(i => i.AddQuestionsAsync(5, It.Is<IReadOnlyCollection<int>>(ids => ids.Count == 0), "t1", false))
            .ReturnsAsync(ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете поне един въпрос."));
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.Add(5, null, new BankQuery()));

        Assert.Equal("Изберете поне един въпрос.", controller.TempDataText("ErrorMessage"));
    }

    [Theory]
    [InlineData(ServiceError.NotFound, typeof(NotFoundResult))]
    [InlineData(ServiceError.Forbidden, typeof(ForbidResult))]
    [InlineData(ServiceError.Invalid, typeof(RedirectToActionResult))]
    [InlineData(ServiceError.None, typeof(RedirectToActionResult))]
    public async Task AddRandom_MapsTheOutcome(ServiceError error, Type expected)
    {
        _items.Setup(i => i.AddRandomSectionAsync(5, 7, 4, "t1", false)).ReturnsAsync(error == ServiceError.None
            ? ServiceResult<QuizItem>.Success(new QuizItem())
            : ServiceResult<QuizItem>.Failure(error, "Не може."));

        Assert.IsType(expected, await Controller().AddRandom(5, 7, 4, new BankQuery()));
    }

    [Fact]
    public void Query_LeavesEmptyChoicesOut()
    {
        Assert.Empty(new BankQuery("  ").ToRouteValues());
        Assert.False(new BankQuery(" ").HasFilters);
        Assert.True(Query.HasFilters);
    }

    [Fact]
    public void Labels_ShowARangeOfPointsOnlyWhenTheyDiffer()
    {
        Assert.Equal("20 т.", QuestionLabels.Points(new QuizComposition([], [], 5, 20, 20)));
        Assert.Equal("18–24 т.", QuestionLabels.Points(new QuizComposition([], [], 5, 18, 24)));
        Assert.Equal("1 въпрос", QuestionLabels.Count(1));
        Assert.All(Enum.GetValues<QuestionType>(), type => Assert.NotEqual(type.ToString(), QuestionLabels.Type(type)));
    }
}
