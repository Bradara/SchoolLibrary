using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>Where a question comes from: the section's full path, with the subjects and grades of its root.</summary>
public record SectionLabel(int Id, string Path, IReadOnlyList<Category> Subjects, IReadOnlyList<GradeLevel> Grades);

/// <summary>
/// One line of a quiz with its origin. <see cref="Pool"/> is how many questions a random draw can choose from
/// (0 for a pinned question): descriptions and the questions pinned to the quiz are never drawn.
/// </summary>
public record CompositionRow(QuizItem Item, SectionLabel? Section, int Pool)
{
    /// <summary>The draw asks for more questions than there are to draw.</summary>
    public bool IsShort => Item.Kind == QuizItemKind.RandomFromSection && Item.PickCount > Pool;
}

/// <summary>How many questions a student gets from one section; null for questions outside the bank.</summary>
public record CompositionTopic(SectionLabel? Section, int Count);

/// <summary>
/// What a quiz is made of. The points are a range, because a random draw may pick questions worth
/// different points; both ends are equal when it does not matter which ones are drawn.
/// </summary>
public record QuizComposition(
    IReadOnlyList<CompositionRow> Rows,
    IReadOnlyList<CompositionTopic> Topics,
    int QuestionCount,
    int MinPoints,
    int MaxPoints);

/// <summary>What the questions offered for a quiz are narrowed to. A section includes its subsections.</summary>
public record BankFilter(
    string? Search = null,
    int? CategoryId = null,
    int? GradeLevelId = null,
    int? SectionId = null,
    QuestionType? Type = null);

/// <summary>
/// A section in the topic tree of the picker. <see cref="QuestionCount"/> counts its own questions (without
/// descriptions); <see cref="Available"/> leaves out those already pinned, so it is what a draw can choose from.
/// </summary>
public record BankTopic(int Id, string Name, string Path, int Depth, int QuestionCount, int Available);

/// <summary>A bank question offered for a quiz.</summary>
public record BankQuestion(Question Question, string Path, bool AlreadyAdded);

/// <summary>The bank as offered for a quiz: the topic tree and one page of questions.</summary>
public record BankOffer(
    IReadOnlyList<BankTopic> Topics,
    PagedResult<BankQuestion> Questions,
    int? SectionId);
