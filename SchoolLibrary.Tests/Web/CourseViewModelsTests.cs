using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Tests.Web;

/// <summary>The helpers behind the course pages: filters, labels, addresses and the texts of an empty list.</summary>
public class CourseViewModelsTests
{
    private static CourseIndexViewModel Index(CourseQuery query, bool canCreate = false, params SubjectFacet[] subjects) => new()
    {
        Courses = new PagedResult<CourseListItem>(new List<CourseListItem>(), 0, 1, 12),
        Query = query,
        CanCreate = canCreate,
        Subjects = subjects,
        Categories = new List<Category> { new() { Id = 3, Name = "Математика" } },
        GradeLevels = new List<GradeLevel> { new() { Id = 5, Number = 5 } }
    };

    [Fact]
    public void ActiveFilters_NameEveryChoice_AndTheirLinksDropOnlyThatOne()
    {
        var query = new CourseQuery(CourseScope.Mine, "  дроби ", 3, 5);

        var filters = Index(query).ActiveFilters;

        Assert.Equal(new[] { "„дроби“", "Математика", new GradeLevel { Number = 5 }.Name }, filters.Select(f => f.Label));
        Assert.Equal(query with { Search = null }, filters[0].Without);
        Assert.Equal(query with { CategoryId = null }, filters[1].Without);
        Assert.Equal(query with { GradeLevelId = null }, filters[2].Without);
    }

    [Fact]
    public void ActiveFilters_NameNoSubject_AndUnknownChoices()
    {
        Assert.Equal(CourseFilter.NoSubjectName, Index(new CourseQuery(CategoryId: CourseFilter.NoSubject)).ActiveFilters.Single().Label);
        Assert.Equal(new[] { "Предмет", "Клас" }, Index(new CourseQuery(CategoryId: 99, GradeLevelId: 99)).ActiveFilters.Select(f => f.Label));
        Assert.Empty(Index(new CourseQuery()).ActiveFilters);
    }

    [Fact]
    public void Tiles_ShowWhileNoSubjectIsChosen_AndThereIsOne()
    {
        var subject = new SubjectFacet(3, "Математика", "bi-calculator", "#2f6fed", 2);

        Assert.True(Index(new CourseQuery(), false, subject).ShowTiles);
        Assert.False(Index(new CourseQuery(CategoryId: 3), false, subject).ShowTiles);
        Assert.False(Index(new CourseQuery()).ShowTiles);
        Assert.Equal(CourseScope.Shared, Index(new CourseQuery()).Scope);
    }

    [Theory]
    [InlineData(CourseScope.Mine, true, "Създайте първия")]
    [InlineData(CourseScope.Mine, false, "код за записване")]
    [InlineData(CourseScope.Archive, true, "архивирани")]
    [InlineData(CourseScope.Shared, false, "отворени курсове")]
    public void EmptyText_DependsOnTheScope(CourseScope scope, bool canCreate, string expected)
    {
        Assert.Contains(expected, Index(new CourseQuery(scope), canCreate).EmptyText);
    }

    [Fact]
    public void EmptyText_WithFilters_SaysSo()
    {
        Assert.Equal("Няма курсове по избраните критерии.", Index(new CourseQuery(CourseScope.Mine, GradeLevelId: 5)).EmptyText);
    }

    [Fact]
    public void Labels_CoverEveryAccessLevel_Role_AndScope()
    {
        Assert.Equal(new[] { "Частен", "Отворен", "Публичен" },
            Enum.GetValues<CourseAccess>().Select(CourseLabels.Access));
        Assert.Equal(new[] { "bi-lock", "bi-door-open", "bi-globe2" },
            Enum.GetValues<CourseAccess>().Select(CourseLabels.AccessIcon));
        Assert.All(Enum.GetValues<CourseAccess>(), a => Assert.False(string.IsNullOrWhiteSpace(CourseLabels.AccessHint(a))));
        Assert.Equal("Ваш курс", CourseLabels.Role(CourseViewerRole.Owner));
        Assert.Equal("Учител", CourseLabels.Role(CourseViewerRole.Teacher));
        Assert.Equal("Записан", CourseLabels.Role(CourseViewerRole.Student));
        Assert.Equal("Чака одобрение", CourseLabels.Role(CourseViewerRole.Pending));
        Assert.Null(CourseLabels.Role(CourseViewerRole.Visitor));
        Assert.Equal(new[] { "Моите", "Отворени", "Всички", "Архив" },
            new[] { CourseScope.Mine, CourseScope.Shared, CourseScope.All, CourseScope.Archive }.Select(CourseLabels.Scope));
    }

    private static CourseListItem Item(int topics, params Category[] subjects) =>
        new(1, "Курс", null, CourseAccess.Private, "Учител", subjects, new List<GradeLevel>(), topics,
            CourseViewerRole.Student, false, false, DateTime.UtcNow);

    [Fact]
    public void Card_TakesTheLookOfTheFirstSubject_OrTheDefault()
    {
        var math = new Category { Id = 3, Name = "Математика", Icon = "bi-calculator", Color = "#2f6fed" };

        Assert.Equal(("#2f6fed", "bi-calculator"), (new CourseCardModel(Item(1, math)).Color, new CourseCardModel(Item(1, math)).HeaderIcon));
        Assert.Equal("bi-easel2", new CourseCardModel(Item(1)).HeaderIcon);
        Assert.Equal(SchoolLibrary.Data.Common.SubjectAppearance.DefaultColor, new CourseCardModel(Item(1)).Color);
    }

    [Theory]
    [InlineData(0, "без теми")]
    [InlineData(1, "1 тема")]
    [InlineData(5, "5 теми")]
    public void Card_CountsTheTopics(int topics, string expected)
    {
        Assert.Equal(expected, new CourseCardModel(Item(topics)).TopicCountText);
    }

    [Fact]
    public void TargetValues_RoundTrip_AndRejectAnythingElse()
    {
        foreach (var kind in Enum.GetValues<CourseItemKind>())
        {
            Assert.Equal(new CourseTarget(kind, 12), CourseTargetValue.Parse(CourseTargetValue.Format(kind, 12)));
        }

        Assert.Equal(new[] { "r:1", "q:2", "e:3" },
            new[] { (CourseItemKind.Resource, 1), (CourseItemKind.Quiz, 2), (CourseItemKind.Exam, 3) }.Select(t => CourseTargetValue.Format(t.Item1, t.Item2)));
        Assert.All(new[] { null, "", "r:", "x:5", "r:0", "r:-1", "r5", "q:1a" }, v => Assert.Null(CourseTargetValue.Parse(v)));
    }

    [Fact]
    public void Picker_HasALabelAndAnIconForEveryTab_AndKeepsItsChoicesInTheLinks()
    {
        Assert.All(Enum.GetValues<CourseItemSource>(), s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(CoursePickViewModel.TabLabel(s)));
            Assert.StartsWith("bi-", CoursePickViewModel.TabIcon(s));
        });
        Assert.Equal(5, Enum.GetValues<CourseItemSource>().Select(CoursePickViewModel.TabLabel).Distinct().Count());

        var topic = new CourseTopicView(4, 1, "Тема", null, false, new List<CourseItemView>());
        var picker = new CoursePickViewModel
        {
            Course = new CourseView(7, "Курс", null, CourseAccess.Private, CourseViewerRole.Owner, null, null, new List<string>(),
                new List<string>(), false, false, true, true, true, true, false, new[] { topic }),
            Topic = topic,
            Source = CourseItemSource.Free,
            Search = "дроби",
            SameSubject = true
        };

        Assert.Equal(new Dictionary<string, string>
        {
            ["id"] = "4", ["courseId"] = "7", ["source"] = "Free", ["search"] = "дроби", ["sameSubject"] = "true", ["page"] = "3"
        }, picker.RouteValues(page: 3));
        // Another tab starts without the search
        Assert.False(picker.RouteValues(CourseItemSource.Quizzes).ContainsKey("search"));
    }

    [Fact]
    public void Topic_KnowsItsPlace_AndWhetherItCanBeEdited()
    {
        var first = new CourseTopicView(1, 1, "А", null, false, new List<CourseItemView>());
        var second = new CourseTopicView(2, 2, "Б", null, false, new List<CourseItemView>());
        var course = new CourseView(7, "Курс", null, CourseAccess.Private, CourseViewerRole.Owner, null, null, new List<string>(),
            new List<string>(), false, false, true, true, true, true, false, new[] { first, second });

        var top = new CourseTopicModel(course, first, 0);
        var bottom = new CourseTopicModel(course, second, 1);

        Assert.True(top.IsFirst && !top.IsLast && top.Edits);
        Assert.True(bottom.IsLast && !bottom.IsFirst);
        Assert.False(new CourseTopicModel(course with { IsPreview = true }, first, 0).Edits);
    }
}
