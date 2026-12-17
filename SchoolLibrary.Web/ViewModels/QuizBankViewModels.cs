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

/// <summary>The page that adds bank questions to a quiz: filters, topics with random draws, questions to tick.</summary>
public class BankPickViewModel
{
    public Quiz Quiz { get; set; } = null!;

    public QuizComposition Composition { get; set; } = null!;

    public BankQuery Query { get; set; } = new();

    public BankOffer Offer { get; set; } = null!;

    public IReadOnlyList<SubjectFacet> Subjects { get; set; } = [];

    public IReadOnlyList<GradeLevel> GradeLevels { get; set; } = [];

    /// <summary>The address of this page with the given filters.</summary>
    public Dictionary<string, string> Link(BankQuery query, int page = 1)
    {
        var values = query.ToRouteValues(page);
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
