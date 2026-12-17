using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>What a teacher types in the section form.</summary>
/// <remarks>
/// The subjects and grades count only for a top-level section (a subsection takes those of its root). Null keeps
/// what the section has when it is edited and means none when it is created.
/// </remarks>
public record SectionInput(
    string Name,
    string? Description,
    IReadOnlyCollection<int>? CategoryIds = null,
    IReadOnlyCollection<int>? GradeLevelIds = null);

/// <summary>
/// What the bank list is narrowed to: a text in the name or the description (of the section or of a direct
/// subsection), a subject and a grade of the top-level section. Empty values do not narrow.
/// </summary>
public record SectionFilter(string? Search = null, int? CategoryId = null, int? GradeLevelId = null)
{
    public static readonly SectionFilter None = new();

    /// <summary>A <see cref="CategoryId"/> that stands for the sections without any subject (real ids start at 1).</summary>
    public const int NoSubject = 0;

    public const string NoSubjectName = "Без предмет";
}

/// <summary>A section with the number of questions it holds and of subsections it has, for the lists.</summary>
public record SectionListItem(Section Section, int QuestionCount, int ChildCount = 0);

/// <summary>The questions a parser produced from an import file, plus per-block error messages.</summary>
public record ImportParseResult(IReadOnlyList<QuestionInput> Questions, IReadOnlyList<string> Errors);

/// <summary>The outcome of importing questions into a section: how many were added and what failed.</summary>
public record ImportSummary(int Added, IReadOnlyList<string> Errors);

/// <summary>
/// The outcome of deleting several bank questions: how many were deleted and how many were kept because
/// students have already answered them (their results must stay intact).
/// </summary>
public record QuestionDeleteSummary(int Deleted, int KeptSolved);
