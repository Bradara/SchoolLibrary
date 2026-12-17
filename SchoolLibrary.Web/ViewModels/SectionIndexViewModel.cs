using SchoolLibrary.Data.Models;
using SchoolLibrary.Data.Common;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.ViewModels;

/// <summary>
/// The choices on the bank list (search, subject, grade) and the addresses with or without each of them, so that
/// the links in the view keep the other choices.
/// </summary>
public record SectionQuery(string? Search = null, int? CategoryId = null, int? GradeLevelId = null)
{
    public bool HasFilters => !string.IsNullOrWhiteSpace(Search) || CategoryId != null || GradeLevelId != null;

    public SectionFilter ToFilter() => new(Search, CategoryId, GradeLevelId);

    /// <summary>The route values of the list page; empty choices and page 1 are left out.</summary>
    public Dictionary<string, string> ToRouteValues(int page = 1)
    {
        var values = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(Search))
        {
            values["search"] = Search.Trim();
        }

        if (CategoryId is { } categoryId)
        {
            values["categoryId"] = categoryId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (GradeLevelId is { } gradeLevelId)
        {
            values["gradeLevelId"] = gradeLevelId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (page > 1)
        {
            values["page"] = page.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return values;
    }
}

/// <summary>A chosen filter shown as a pill, with the query without it (the × link).</summary>
public record SectionActiveFilter(string Label, SectionQuery Without);

/// <summary>The question bank as cards: the sections of one page, the subject tiles and the filters.</summary>
public class SectionIndexViewModel
{
    public PagedResult<SectionListItem> Sections { get; set; } = null!;

    public SectionQuery Query { get; set; } = new();

    /// <summary>The subjects of the sections, with the number of sections (the filter without its subject).</summary>
    public IReadOnlyList<SubjectFacet> Subjects { get; set; } = [];

    public IReadOnlyList<GradeLevel> GradeLevels { get; set; } = [];

    /// <summary>All subjects, for the name of a chosen subject (also one without sections).</summary>
    public IReadOnlyList<Category> Categories { get; set; } = [];

    /// <summary>The administrator sees every teacher's sections, so the cards say whose they are.</summary>
    public bool ShowOwner { get; set; }

    /// <summary>The tiles show while no subject is chosen and there is a subject to choose.</summary>
    public bool ShowTiles => Query.CategoryId == null && Subjects.Count > 0;

    public IReadOnlyList<SectionActiveFilter> ActiveFilters
    {
        get
        {
            var filters = new List<SectionActiveFilter>();
            if (!string.IsNullOrWhiteSpace(Query.Search))
            {
                filters.Add(new SectionActiveFilter($"„{Query.Search.Trim()}“", Query with { Search = null }));
            }

            if (Query.CategoryId is { } categoryId)
            {
                var name = categoryId == SectionFilter.NoSubject
                    ? SectionFilter.NoSubjectName
                    : Categories.FirstOrDefault(c => c.Id == categoryId)?.Name ?? "Предмет";
                filters.Add(new SectionActiveFilter(name, Query with { CategoryId = null }));
            }

            if (Query.GradeLevelId is { } gradeLevelId)
            {
                var name = GradeLevels.FirstOrDefault(g => g.Id == gradeLevelId)?.Name ?? "Клас";
                filters.Add(new SectionActiveFilter(name, Query with { GradeLevelId = null }));
            }

            return filters;
        }
    }
}

/// <summary>A bank section as a card: the band takes the color and the icon of its first subject (by name).</summary>
public record SectionCardModel(SectionListItem Item, bool ShowOwner)
{
    private static readonly StringComparer Bulgarian =
        StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("bg-BG"), ignoreCase: true);

    public Section Section => Item.Section;

    public IReadOnlyList<Category> Subjects { get; } = Item.Section.Categories.OrderBy(c => c.Name, Bulgarian).ToList();

    public IReadOnlyList<GradeLevel> Grades { get; } = Item.Section.GradeLevels.OrderBy(g => g.Number).ToList();

    public string Color => Subjects.Count > 0 ? SubjectLook.Of(Subjects[0]).Color : SubjectAppearance.DefaultColor;

    public string HeaderIcon => Subjects.Count > 0 ? SubjectLook.Of(Subjects[0]).Icon : "bi-collection";

    /// <summary>"1 въпрос", "5 въпроса", "без въпроси".</summary>
    public string QuestionCountText => Item.QuestionCount switch
    {
        0 => "без въпроси",
        1 => "1 въпрос",
        var n => $"{n} въпроса"
    };

    /// <summary>"1 подраздел", "3 подраздела"; null without subsections.</summary>
    public string? ChildCountText => Item.ChildCount switch
    {
        0 => null,
        1 => "1 подраздел",
        var n => $"{n} подраздела"
    };
}
