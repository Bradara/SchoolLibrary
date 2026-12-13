using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.ViewModels;

/// <summary>The new/edit quiz form: title, description, mode and (for an exam) the time limit.</summary>
public class QuizFormViewModel
{
    [Required(ErrorMessage = "Въведете заглавие")]
    [StringLength(200, ErrorMessage = "Заглавието е най-много 200 символа")]
    [Display(Name = "Заглавие")]
    public string Title { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Описанието е най-много 1000 символа")]
    [Display(Name = "Описание")]
    public string? Description { get; set; }

    [Display(Name = "Вид")]
    public QuizMode Mode { get; set; }

    [Range(1, 600, ErrorMessage = "Времето е между 1 и 600 минути")]
    [Display(Name = "Време за изпит (минути)")]
    public int? TimeLimitMinutes { get; set; }

    [Range(0, 100, ErrorMessage = "Напусканията са между 0 и 100")]
    [Display(Name = "Допустими напускания (изпит)")]
    public int? MaxLeaves { get; set; }

    [Display(Name = "Разбъркай въпросите")]
    public bool ShuffleQuestions { get; set; } = true;

    [Display(Name = "Разбъркай отговорите")]
    public bool ShuffleOptions { get; set; } = true;

    [Display(Name = "По един въпрос на екран")]
    public bool OneQuestionPerPage { get; set; } = true;
}

/// <summary>The add/edit question form: the type, the text, the answer options and which one is correct.</summary>
public class QuestionFormViewModel
{
    [Display(Name = "Вид")]
    public QuestionType Type { get; set; } = QuestionType.SingleChoice;

    [Required(ErrorMessage = "Въведете текст на въпроса")]
    [StringLength(Question.TextMaxLength, ErrorMessage = "Въпросът е най-много 4000 символа")]
    [Display(Name = "Въпрос")]
    public string Text { get; set; } = string.Empty;

    /// <summary>How the text (and a code question's statement) is written: plain text or Markdown.</summary>
    public TextFormat TextFormat { get; set; } = TextFormat.Plain;

    /// <summary>Option texts by position; empty ones are dropped before saving.</summary>
    public List<string> Options { get; set; } = new();

    /// <summary>The position of the correct option; -1 when none is chosen.</summary>
    public int CorrectIndex { get; set; } = -1;

    /// <summary>The positions of the correct options of a multiple-choice question.</summary>
    public List<int> CorrectIndexes { get; set; } = new();

    /// <summary>The correct value of a true/false question; null when neither is chosen.</summary>
    public bool? TrueFalseAnswer { get; set; }

    /// <summary>The answer on the right of each row of a matching question (the item is in <see cref="Options"/>).</summary>
    public List<string> Matches { get; set; } = new();

    /// <summary>The id of the option each row edits (empty for a new row), so editing keeps the options' identity.</summary>
    public List<int?> OptionIds { get; set; } = new();

    /// <summary>The tolerance typed next to each accepted value of a numerical question; blank means exact.</summary>
    public List<string> Tolerances { get; set; } = new();

    /// <summary>Whether a short answer must match the letter case of an accepted answer.</summary>
    [Display(Name = "Различавай малки и главни букви")]
    public bool CaseSensitive { get; set; }

    /// <summary>
    /// Set when a saved multiple-choice, short-answer or numerical question has shares other than the ones the form
    /// produces (e.g. imported from Moodle), so the editor can warn that saving replaces them.
    /// </summary>
    public bool HasCustomShares { get; set; }

    [Range(1, 100, ErrorMessage = "Точките са между 1 и 100")]
    [Display(Name = "Точки")]
    public int Points { get; set; } = 1;

    /// <summary>The full task of a code question (the text above is its short title).</summary>
    [StringLength(10000, ErrorMessage = "Условието е най-много 10000 символа")]
    [Display(Name = "Условие на задачата")]
    public string? Statement { get; set; }

    /// <summary>The language a code question opens with (a <c>CodeLanguages</c> id); the student may pick another.</summary>
    [Display(Name = "Език по подразбиране")]
    public string? CodeLanguage { get; set; }

    /// <summary>The code the student's answer box starts with.</summary>
    [StringLength(10000, ErrorMessage = "Началният код е най-много 10000 символа")]
    [Display(Name = "Начален код")]
    public string? AnswerPreload { get; set; }

    /// <summary>Full points only when every test passes; otherwise the passed tests' share.</summary>
    [Display(Name = "Точки само ако минат всички тестове")]
    public bool AllOrNothing { get; set; } = true;

    /// <summary>The share of the points taken off a code question for every wrong check (0–100%).</summary>
    [Range(0, 100, ErrorMessage = "Наказанието е между 0 и 100%")]
    [Display(Name = "Наказание за грешна проверка (%)")]
    public int CheckPenaltyPercent { get; set; } = 10;

    /// <summary>The test rows of a code question; rows with neither input nor output are dropped.</summary>
    public List<CodeTestFormRow> Tests { get; set; } = new();

    /// <summary>The form filled in with a saved question, for editing.</summary>
    public static QuestionFormViewModel FromQuestion(Question question)
    {
        var options = question.Options.OrderBy(o => o.Order).ToList();
        var form = new QuestionFormViewModel
        {
            Type = question.Type,
            Text = question.Text,
            TextFormat = question.TextFormat,
            Points = question.Points,
            OptionIds = options.Select(o => (int?)o.Id).ToList()
        };

        if (question.Type == QuestionType.Description)
        {
            // A description stores 0 points; the hidden points field keeps a valid value
            form.Points = 1;
        }
        else if (question.Type == QuestionType.Code)
        {
            form.CodeLanguage = question.CodeLanguage;
            form.Statement = question.Statement;
            form.AnswerPreload = question.AnswerPreload;
            form.AllOrNothing = question.AllOrNothing;
            form.CheckPenaltyPercent = question.CheckPenaltyPercent;
            form.Tests = question.TestCases
                .OrderBy(t => t.Order)
                .Select(t => new CodeTestFormRow
                {
                    Stdin = t.Stdin,
                    Expected = t.Expected,
                    IsExample = t.IsExample,
                    IsHidden = t.IsHidden,
                    Weight = NumericAnswer.Display(t.Weight)
                })
                .ToList();
        }
        else if (question.Type == QuestionType.TrueFalse)
        {
            // "Вярно" is the first option, so the answer is true when the first option is the correct one
            var correct = options.FindIndex(o => o.IsCorrect);
            form.TrueFalseAnswer = correct < 0 ? null : correct == 0;
        }
        else if (question.Type == QuestionType.MultipleChoice)
        {
            form.Options = options.Select(o => o.Text).ToList();
            form.CorrectIndexes = options
                .Select((o, i) => (o, i))
                .Where(x => x.o.Fraction > 0)
                .Select(x => x.i)
                .ToList();

            var equal = QuestionInput.MultipleChoice(question.Text, form.Options, form.CorrectIndexes).Fractions!;
            form.HasCustomShares = !options.Select(o => o.Fraction).SequenceEqual(equal);
        }
        else if (question.Type == QuestionType.Matching)
        {
            form.Options = options.Select(o => o.Text).ToList();
            form.Matches = options.Select(o => o.MatchText ?? string.Empty).ToList();
        }
        else if (question.Type == QuestionType.Numerical)
        {
            // Values and tolerances are shown with a decimal comma; every accepted value gets all the points
            form.Options = options.Select(o => o.Text == NumericAnswer.AnyNumber ? o.Text : NumericAnswer.Display(o.Text)).ToList();
            form.Tolerances = options.Select(o => NumericAnswer.Display(o.Tolerance ?? 0m)).ToList();
            form.HasCustomShares = options.Any(o => o.Fraction != AnswerOption.FullCredit);
        }
        else if (question.Type == QuestionType.ShortAnswer)
        {
            // The form gives every accepted answer all the points
            form.Options = options.Select(o => o.Text).ToList();
            form.CaseSensitive = question.CaseSensitive;
            form.HasCustomShares = options.Any(o => o.Fraction != AnswerOption.FullCredit);
        }
        else
        {
            form.Options = options.Select(o => o.Text).ToList();
            form.CorrectIndex = options.FindIndex(o => o.IsCorrect);
        }

        return form;
    }

    /// <summary>
    /// Maps the form to a service input. A true/false question takes its fixed options; for the others,
    /// empty option rows are dropped and the correct index (or, for multiple choice, the correct indexes)
    /// is remapped. An unknown type is passed on as sent, so the service rejects it.
    /// </summary>
    public QuestionInput ToInput() => BuildInput() with { Format = TextFormat };

    private QuestionInput BuildInput()
    {
        if (Type == QuestionType.TrueFalse)
        {
            return QuestionInput.TrueFalse(Text ?? string.Empty, TrueFalseAnswer, Points);
        }

        if (Type == QuestionType.Description)
        {
            return QuestionInput.Description(Text ?? string.Empty);
        }

        if (Type == QuestionType.Code)
        {
            // Fully empty rows are dropped; a weight that is not a number becomes -1, which the service rejects
            var tests = (Tests ?? new List<CodeTestFormRow>())
                .Where(t => !string.IsNullOrWhiteSpace(t.Stdin) || !string.IsNullOrWhiteSpace(t.Expected))
                .Select(t => new CodeTestInput(t.Stdin ?? string.Empty, t.Expected ?? string.Empty, t.IsExample, t.IsHidden,
                    string.IsNullOrWhiteSpace(t.Weight) ? 1m : NumericAnswer.Parse(t.Weight) ?? -1m))
                .ToList();
            return QuestionInput.CodeQuestion(Text ?? string.Empty, CodeLanguage ?? string.Empty, tests, AnswerPreload,
                AllOrNothing, Points, Statement, CheckPenaltyPercent);
        }

        if (Type == QuestionType.Matching)
        {
            // A row with only an answer is an extra wrong answer; a row with only an item is kept so the service
            // reports the missing answer; fully empty rows are dropped
            var pairs = new List<(string Item, string Answer)>();
            var pairIds = new List<int?>();
            var items = Options ?? new List<string>();
            var answers = Matches ?? new List<string>();
            for (var i = 0; i < Math.Max(items.Count, answers.Count); i++)
            {
                var item = (i < items.Count ? items[i] : null)?.Trim() ?? string.Empty;
                var answer = (i < answers.Count ? answers[i] : null)?.Trim() ?? string.Empty;
                if (item.Length > 0 || answer.Length > 0)
                {
                    pairs.Add((item, answer));
                    pairIds.Add(RowId(i));
                }
            }

            return QuestionInput.Matching(Text ?? string.Empty, pairs, Points) with { OptionIds = pairIds };
        }

        var options = new List<string>();
        var ids = new List<int?>();
        var tolerances = new List<decimal?>();
        var correctIndex = -1;
        var correctIndexes = new List<int>();
        var ticked = (CorrectIndexes ?? new List<int>()).ToHashSet();
        var raw = Options ?? new List<string>();
        for (var i = 0; i < raw.Count; i++)
        {
            var text = (raw[i] ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (i == CorrectIndex)
            {
                correctIndex = options.Count;
            }

            if (ticked.Contains(i))
            {
                correctIndexes.Add(options.Count);
            }

            // Blank tolerance means exact; text that is not a number becomes null, which the service rejects
            var toleranceText = Tolerances != null && i < Tolerances.Count ? Tolerances[i] : null;
            tolerances.Add(string.IsNullOrWhiteSpace(toleranceText) ? 0m : NumericAnswer.Parse(toleranceText));

            options.Add(text);
            ids.Add(RowId(i));
        }

        var input = Type switch
        {
            QuestionType.MultipleChoice => QuestionInput.MultipleChoice(Text ?? string.Empty, options, correctIndexes, Points),
            QuestionType.ShortAnswer => QuestionInput.ShortAnswer(Text ?? string.Empty, options, CaseSensitive, Points),
            QuestionType.Numerical => QuestionInput.Numerical(Text ?? string.Empty, options, tolerances, Points),
            _ => new QuestionInput(Text ?? string.Empty, options, correctIndex, Points, Type)
        };
        return input with { OptionIds = ids };
    }

    // The option id posted for a row, if any (the service ignores ids that are not the question's)
    private int? RowId(int row) => OptionIds != null && row < OptionIds.Count ? OptionIds[row] : null;
}

/// <summary>One test row of a code question in the editor.</summary>
public class CodeTestFormRow
{
    public string? Stdin { get; set; }

    public string? Expected { get; set; }

    /// <summary>Shown to the student in the question as an example.</summary>
    public bool IsExample { get; set; }

    /// <summary>The student sees only whether it passed.</summary>
    public bool IsHidden { get; set; }

    /// <summary>The test's weight as typed (a comma or a point); blank means 1.</summary>
    public string? Weight { get; set; } = "1";
}

/// <summary>The manage page: a quiz with its questions, bank composition and an add-question form.</summary>
public class QuizManageViewModel
{
    public Quiz Quiz { get; set; } = null!;

    public QuestionFormViewModel NewQuestion { get; set; } = new();

    /// <summary>The quiz's composition items (pinned questions and random-from-section draws), ordered.</summary>
    public IReadOnlyList<QuizItem> Items { get; set; } = new List<QuizItem>();

    /// <summary>The teacher's sections with their full paths, in tree order, for the pickers.</summary>
    public IReadOnlyList<SectionOption> Sections { get; set; } = new List<SectionOption>();

    /// <summary>The teacher's bank questions (with section), for the "pin a question" picker.</summary>
    public IReadOnlyList<Question> BankQuestions { get; set; } = new List<Question>();

    /// <summary>Whether the teacher has any section at all (the pickers may be empty only because of the filter).</summary>
    public bool HasSections { get; set; }

    /// <summary>The subjects of the teacher's sections, for the bank filter.</summary>
    public IReadOnlyList<SchoolLibrary.Services.Resources.SubjectFacet> BankSubjects { get; set; } = new List<SchoolLibrary.Services.Resources.SubjectFacet>();

    public IReadOnlyList<GradeLevel> BankGrades { get; set; } = new List<GradeLevel>();

    /// <summary>The chosen bank filter (null = all).</summary>
    public int? BankSubject { get; set; }

    public int? BankGrade { get; set; }

    public bool BankFiltered => BankSubject != null || BankGrade != null;
}

/// <summary>The new/edit section form. <see cref="ParentId"/> is set when creating a subsection.</summary>
public class SectionFormViewModel
{
    [Required(ErrorMessage = "Въведете име на раздела")]
    [StringLength(200, ErrorMessage = "Името е най-много 200 символа")]
    [Display(Name = "Име")]
    public string Name { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Описанието е най-много 1000 символа")]
    [Display(Name = "Описание")]
    public string? Description { get; set; }

    /// <summary>The parent section when creating a subsection; null for a top-level section.</summary>
    public int? ParentId { get; set; }

    /// <summary>The parent's name, shown on the create form (not posted back).</summary>
    public string? ParentName { get; set; }

    /// <summary>The subjects of a top-level section (a subsection takes those of its root).</summary>
    [Display(Name = "Предмети")]
    public List<int> SelectedCategoryIds { get; set; } = new();

    /// <summary>The grades of a top-level section.</summary>
    [Display(Name = "Класове")]
    public List<int> SelectedGradeLevelIds { get; set; } = new();

    /// <summary>The choices for the checkboxes (not posted back).</summary>
    [BindNever]
    public IReadOnlyList<Category> AllCategories { get; set; } = new List<Category>();

    [BindNever]
    public IReadOnlyList<GradeLevel> AllGradeLevels { get; set; } = new List<GradeLevel>();
}

/// <summary>The section page: the section, its subsections and bank questions, plus an add-question form.</summary>
public class SectionManageViewModel
{
    public Section Section { get; set; } = null!;

    public IReadOnlyList<SectionListItem> Subsections { get; set; } = new List<SectionListItem>();

    public IReadOnlyList<Section> Ancestors { get; set; } = new List<Section>();

    public IReadOnlyList<Question> Questions { get; set; } = new List<Question>();

    /// <summary>
    /// The owner's other sections with their full paths, for the "move selected questions to…" picker
    /// (excludes this one).
    /// </summary>
    public IReadOnlyList<SectionOption> TargetSections { get; set; } = new List<SectionOption>();

    public QuestionFormViewModel NewQuestion { get; set; } = new();
}

/// <summary>The first exam entry step: the student types the code the teacher gave.</summary>
public class ExamCodeViewModel
{
    [Required(ErrorMessage = "Въведете код на изпита")]
    [StringLength(12, ErrorMessage = "Кодът е най-много 12 символа")]
    [Display(Name = "Код на изпита")]
    public string Code { get; set; } = string.Empty;

    /// <summary>The lesson the student came from (its path is shown above the form), or null.</summary>
    public int? Lesson { get; set; }

    /// <summary>The class exam of that lesson's step; the path stays only while the code typed is this exam's.</summary>
    public int? LessonExam { get; set; }
}

/// <summary>
/// The second exam entry step: the code (carried in a hidden field) plus the student's name and class
/// number. The exam's title, class and state are shown above the form and are not posted back.
/// </summary>
public class ExamEntryViewModel
{
    [Required(ErrorMessage = "Въведете код на изпита")]
    [StringLength(12, ErrorMessage = "Кодът е най-много 12 символа")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Въведете име")]
    [StringLength(100, ErrorMessage = "Името е най-много 100 символа")]
    [Display(Name = "Име и фамилия")]
    public string StudentName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Въведете номер в класа")]
    [StringLength(20, ErrorMessage = "Номерът е най-много 20 символа")]
    [Display(Name = "Номер в класа")]
    public string? StudentNumber { get; set; }

    /// <summary>The exam behind the code (for display); null until it is looked up.</summary>
    [BindNever]
    public ExamEntry? Exam { get; set; }

    /// <summary>As on the code step: the lesson the student came from and the exam of its step.</summary>
    public int? Lesson { get; set; }

    public int? LessonExam { get; set; }
}

/// <summary>
/// An exam handed in by force because the student left it more often than allowed. Carries the graded
/// result only when the student may see it; the answers are never shown.
/// </summary>
public class ExamForcedViewModel : ExamPendingViewModel
{
    public QuizResult? Result { get; set; }
}

/// <summary>A submitted class exam whose result the teacher has not released yet.</summary>
public class ExamPendingViewModel
{
    public string Title { get; set; } = string.Empty;

    public string? ClassName { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public DateTime? SubmittedOn { get; set; }
}

/// <summary>An exam attempt in progress, with the seconds left (null when the exam has no time limit).</summary>
public class ExamTakeViewModel
{
    public QuizAttempt Attempt { get; set; } = null!;

    public int? RemainingSeconds { get; set; }
}

/// <summary>A finished exam attempt: the graded result plus who took it and when.</summary>
public class ExamResultViewModel
{
    public QuizResult Result { get; set; } = null!;

    public string StudentName { get; set; } = string.Empty;

    public DateTime? SubmittedOn { get; set; }
}

/// <summary>
/// The questions of a practice or an exam attempt as the student solves them (partial _QuizQuestionList):
/// all on one page, or one per screen with a question navigator.
/// </summary>
public class QuizQuestionListViewModel
{
    public IReadOnlyList<Question> Questions { get; set; } = new List<Question>();

    public bool OneQuestionPerPage { get; set; }

    /// <summary>The text of the submit buttons, e.g. "Предай изпита".</summary>
    public string SubmitLabel { get; set; } = "Предай";

    /// <summary>
    /// The questions grouped into screens: a description goes with the question after it (descriptions at
    /// the end go with the last question); each screen has its question's number.
    /// </summary>
    public IReadOnlyList<QuizScreen> Screens
    {
        get
        {
            var screens = new List<QuizScreen>();
            var descriptions = new List<Question>();
            foreach (var question in Questions)
            {
                if (question.Type == QuestionType.Description)
                {
                    descriptions.Add(question);
                    continue;
                }

                screens.Add(new QuizScreen(screens.Count + 1, descriptions, question));
                descriptions = new List<Question>();
            }

            if (descriptions.Count > 0)
            {
                if (screens.Count > 0)
                {
                    screens[^1] = screens[^1] with { TrailingDescriptions = descriptions };
                }
                else
                {
                    screens.Add(new QuizScreen(0, descriptions, null));
                }
            }

            return screens;
        }
    }
}

/// <summary>One screen of a quiz: the descriptions before the question, the question and the descriptions after it.</summary>
public record QuizScreen(int Number, IReadOnlyList<Question> Descriptions, Question? Question)
{
    public IReadOnlyList<Question> TrailingDescriptions { get; init; } = Array.Empty<Question>();
}

/// <summary>
/// A question text with its pictures, for <c>Html.QuestionText</c>: the text cut at its <c>[[img:N]]</c>
/// markers and the pictures no marker places, shown after it. A code question keeps its title
/// (<see cref="Question.Text"/>) apart from its task (<see cref="Question.Statement"/>); the unplaced
/// pictures then go after the task. A question written in Markdown also carries its source
/// (<see cref="Markdown"/>) and its pictures by number, for the markers in the rendered HTML.
/// </summary>
public sealed record QuestionTextModel(IReadOnlyList<QuestionTextPart> Parts, IReadOnlyList<QuestionImage> After, bool Compact = false)
{
    /// <summary>The Markdown source when the text is written in Markdown; null for plain text.</summary>
    public string? Markdown { get; init; }

    /// <summary>Every picture of the question (the markers of a Markdown text are replaced in the HTML).</summary>
    public IReadOnlyList<QuestionImage> Images { get; init; } = Array.Empty<QuestionImage>();

    /// <summary>The question text (the title of a code question with a task).</summary>
    public static QuestionTextModel ForText(Question question, bool compact = false)
    {
        var after = TakesUnplaced(question, statement: false)
            ? QuestionImageMarkers.Unplaced(question.Images, question.Text, question.Statement)
            : Array.Empty<QuestionImage>();
        // The title of a code question with a task is one short line: only the task is Markdown
        var markdown = question.TextFormat == TextFormat.Markdown && string.IsNullOrEmpty(question.Statement);
        return Create(question, question.Text, after, compact, markdown);
    }

    /// <summary>The task of a code question.</summary>
    public static QuestionTextModel ForStatement(Question question, bool compact = false)
    {
        var after = TakesUnplaced(question, statement: true)
            ? QuestionImageMarkers.Unplaced(question.Images, question.Text, question.Statement)
            : Array.Empty<QuestionImage>();
        return Create(question, question.Statement, after, compact, question.TextFormat == TextFormat.Markdown);
    }

    private static QuestionTextModel Create(Question question, string? text, IReadOnlyList<QuestionImage> after, bool compact, bool markdown)
        => new(QuestionImageMarkers.Split(text, question.Images), after, compact)
        {
            Markdown = markdown && !string.IsNullOrWhiteSpace(text) ? text : null,
            Images = question.Images.ToList()
        };

    // The unplaced pictures are shown once: after the task when there is one, else after the text
    private static bool TakesUnplaced(Question question, bool statement)
        => statement == !string.IsNullOrEmpty(question.Statement);

    /// <summary>Whether the text is written in Markdown (rendered to HTML, not shown as typed).</summary>
    public bool IsMarkdown => Markdown != null;

    /// <summary>Whether anything is shown.</summary>
    public bool IsEmpty => Parts.Count == 0 && After.Count == 0;
}

/// <summary>The pictures panel on a question's edit page: the question and its pictures by number.</summary>
public sealed record QuestionImagesPanelModel(int QuestionId, IReadOnlyList<QuestionImage> Images)
{
    public static QuestionImagesPanelModel For(Question question)
        => new(question.Id, question.Images.OrderBy(i => i.Number).ToList());

    public bool CanAddMore => Images.Count < QuestionImage.MaxPerQuestion;
}
