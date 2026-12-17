using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Data.Models
{
    /// <summary>A quiz question of one of the <see cref="QuestionType"/> kinds, with its answer options.</summary>
    public class Question
    {
        public int Id { get; set; }

        /// <summary>The longest question text; a Markdown text with formulas needs more room than a plain one.</summary>
        public const int TextMaxLength = 4000;

        [Required(ErrorMessage = "Въведете текст на въпроса")]
        [MaxLength(TextMaxLength, ErrorMessage = "Въпросът не може да бъде по-дълъг от 4000 символа")]
        [Display(Name = "Въпрос")]
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// How <see cref="Text"/> and <see cref="Statement"/> are written: plain text (every older question) or
        /// Markdown. A code question's text is a one-line title either way.
        /// </summary>
        public TextFormat TextFormat { get; set; } = TextFormat.Plain;

        public QuestionType Type { get; set; }

        /// <summary>How many points the question is worth. Defaults to 1.</summary>
        public int Points { get; set; } = 1;

        /// <summary>Whether a short answer must match the letter case of an accepted answer.</summary>
        public bool CaseSensitive { get; set; }

        /// <summary>
        /// For a code question: the full task (what the program reads and prints), several lines long.
        /// <see cref="Text"/> is then its short title.
        /// </summary>
        [MaxLength(10000, ErrorMessage = "Условието не може да бъде по-дълго от 10000 символа")]
        [Display(Name = "Условие на задачата")]
        public string? Statement { get; set; }

        /// <summary>For a code question: the language id the answer box opens with ("csharp", "java", "cpp", "python3") and the
        /// starting code is written in. The student may pick another one (<see cref="AttemptAnswer.CodeLanguage"/>).</summary>
        [MaxLength(20)]
        public string? CodeLanguage { get; set; }

        /// <summary>
        /// For a code question: full points only when every test passes (the CodeRunner default). When false,
        /// the points are shared by the weights of the passed tests.
        /// </summary>
        public bool AllOrNothing { get; set; } = true;

        /// <summary>
        /// For a code question: the share of its points (0–100%) taken off for every wrong check made before
        /// submitting. The points never go below 0.
        /// </summary>
        [Range(0, 100, ErrorMessage = "Наказанието трябва да е между 0 и 100%")]
        public int CheckPenaltyPercent { get; set; } = 10;

        /// <summary>For a code question: the code the answer box starts with (e.g. an empty Main method).</summary>
        [MaxLength(10000, ErrorMessage = "Началният код не може да бъде по-дълъг от 10000 символа")]
        [Display(Name = "Начален код")]
        public string? AnswerPreload { get; set; }

        /// <summary>Display order within the quiz.</summary>
        public int Order { get; set; }

        /// <summary>The quiz this question is attached to directly; null for a bank question in a section.</summary>
        public int? QuizId { get; set; }
        public Quiz? Quiz { get; set; }

        /// <summary>The section (bank topic) this question belongs to; null until it is filed in one.</summary>
        public int? SectionId { get; set; }
        public Section? Section { get; set; }

        public ICollection<AnswerOption> Options { get; set; } = new List<AnswerOption>();

        /// <summary>
        /// For a matching question whose answers were shuffled: the answer texts in the order the student sees
        /// them. Not stored; null means the default (alphabetical) order.
        /// </summary>
        [NotMapped]
        public IReadOnlyList<string>? ShuffledChoices { get; set; }

        /// <summary>For a code question: the tests the program is run with. Empty for the other types.</summary>
        public ICollection<CodeTestCase> TestCases { get; set; } = new List<CodeTestCase>();

        /// <summary>Pictures shown in the text, referred to by <c>[[img:N]]</c> markers.</summary>
        public ICollection<QuestionImage> Images { get; set; } = new List<QuestionImage>();
    }
}
