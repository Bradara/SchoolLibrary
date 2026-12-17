using System.Globalization;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.ViewModels;

/// <summary>The filters of the page that adds bank questions to a quiz, kept in its address.</summary>
public record BankQuery(string? Search = null, int? CategoryId = null, int? GradeLevelId = null, int? SectionId = null, QuestionType? Type = null)
{
    public bool HasFilters => !string.IsNullOrWhiteSpace(Search) || CategoryId != null || GradeLevelId != null || SectionId != null || Type != null;

    public BankFilter ToFilter() => new(Search, CategoryId, GradeLevelId, SectionId, Type);

    /// <summary>The chosen filters by name, for links and hidden fields; empty ones and page 1 are left out.</summary>
    public Dictionary<string, string> ToRouteValues(int page = 1)
    {
        var values = new Dictionary<string, string>();

        void Add(string name, int? value)
        {
            if (value is { } number)
            {
                values[name] = number.ToString(CultureInfo.InvariantCulture);
            }
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            values["search"] = Search.Trim();
        }

        Add("categoryId", CategoryId);
        Add("gradeLevelId", GradeLevelId);
        Add("sectionId", SectionId);
        if (Type is { } type)
        {
            values["type"] = type.ToString();
        }

        Add("page", page > 1 ? page : null);
        return values;
    }
}

/// <summary>A page that browses the questions of the bank: the filters, the topics and one page of questions.</summary>
public class BankBrowseViewModel
{
    public BankQuery Query { get; set; } = new();

    public BankOffer Offer { get; set; } = null!;

    public IReadOnlyList<SubjectFacet> Subjects { get; set; } = [];

    public IReadOnlyList<GradeLevel> GradeLevels { get; set; } = [];

    /// <summary>The page the filters and the page links lead to.</summary>
    public virtual string Controller => "Sections";

    public virtual string Action => "Questions";

    /// <summary>Whether the topic is chosen from a list beside the search (the quiz page has its own topic tree).</summary>
    public virtual bool ShowTopicList => true;

    /// <summary>The route values of this page with the given filters.</summary>
    public virtual Dictionary<string, string> Link(BankQuery query, int page = 1) => query.ToRouteValues(page);
}

/// <summary>A teacher's sections to move questions to.</summary>
public record BankTargetGroup(string Owner, IReadOnlyList<SectionOption> Sections);

/// <summary>The questions of all sections, to be found, edited, moved and deleted.</summary>
public class BankQuestionsViewModel : BankBrowseViewModel
{
    public IReadOnlyList<BankTargetGroup> Targets { get; set; } = [];

    /// <summary>The administrator sees every teacher's sections, so the picker says whose they are.</summary>
    public bool ShowOwners { get; set; }
}

/// <summary>The switch between the sections and the questions of the bank, with the filters both have.</summary>
public record BankTabsModel(bool Questions, int? CategoryId, int? GradeLevelId);

/// <summary>The page that adds bank questions to a quiz: also the composition so far and random draws from a topic.</summary>
public class BankPickViewModel : BankBrowseViewModel
{
    public Quiz Quiz { get; set; } = null!;

    public QuizComposition Composition { get; set; } = null!;

    public override string Controller => "QuizBank";

    public override string Action => "Pick";

    public override bool ShowTopicList => false;

    public override Dictionary<string, string> Link(BankQuery query, int page = 1)
    {
        var values = base.Link(query, page);
        values["id"] = Quiz.Id.ToString(CultureInfo.InvariantCulture);
        return values;
    }
}

/// <summary>The composition of a quiz on its manage page.</summary>
public record QuizCompositionModel(int QuizId, QuizComposition Composition);

/// <summary>Short Bulgarian names of the question types and counts for the quiz pages.</summary>
public static class QuestionLabels
{
    public static string Type(QuestionType type) => type switch
    {
        QuestionType.SingleChoice => "Един верен",
        QuestionType.TrueFalse => "Вярно/Невярно",
        QuestionType.MultipleChoice => "Няколко верни",
        QuestionType.ShortAnswer => "Кратък отговор",
        QuestionType.Numerical => "Число",
        QuestionType.Matching => "Съпоставяне",
        QuestionType.Description => "Описание",
        QuestionType.Code => "Код",
        _ => type.ToString()
    };

    public static string Count(int count) => count == 1 ? "1 въпрос" : $"{count} въпроса";

    /// <summary>"20 т.", or "18–24 т." when the random draws decide.</summary>
    public static string Points(QuizComposition composition) => composition.MinPoints == composition.MaxPoints
        ? $"{composition.MinPoints} т."
        : $"{composition.MinPoints}–{composition.MaxPoints} т.";
}
