using System.ComponentModel.DataAnnotations;
using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// A task in a course: the students hand in a text (Markdown), files (one PDF, photos) or both, and the
    /// course's teachers give points and a comment or return the work. It lives only in its course.
    /// </summary>
    public class Assignment
    {
        public const int MaxTitleLength = 200;
        public const int MaxInstructionsLength = 20_000;
        public const int MaxPointsLimit = 100;

        public int Id { get; set; }

        public int CourseId { get; set; }
        public Course Course { get; set; } = null!;

        [Required(ErrorMessage = "Въведете заглавие")]
        [MaxLength(MaxTitleLength, ErrorMessage = "Заглавието не може да бъде по-дълго от {1} символа")]
        [Display(Name = "Заглавие")]
        public string Title { get; set; } = string.Empty;

        /// <summary>What to do, in Markdown; may be empty when an attached file says it.</summary>
        [MaxLength(MaxInstructionsLength, ErrorMessage = "Условието не може да бъде по-дълго от {1} символа")]
        [Display(Name = "Условие")]
        public string? Instructions { get; set; }

        /// <summary>The deadline (UTC); null means none.</summary>
        [Display(Name = "Краен срок")]
        public DateTime? DueOn { get; set; }

        /// <summary>Whether work is accepted after the deadline (marked as late).</summary>
        [Display(Name = "Приема се и след срока")]
        public bool AllowLate { get; set; } = true;

        /// <summary>Whether the students may write a text. A text, files or both: at least one is accepted.</summary>
        [Display(Name = "Текст")]
        public bool AcceptsText { get; set; } = true;

        /// <summary>Whether the students may upload a PDF and photos.</summary>
        [Display(Name = "PDF и снимки")]
        public bool AcceptsFiles { get; set; } = true;

        [Range(1, MaxPointsLimit, ErrorMessage = "Точките са от {1} до {2}")]
        [Display(Name = "Максимум точки")]
        public int MaxPoints { get; set; } = 10;

        /// <summary>Whether the points also become a grade (otherwise the students see only points).</summary>
        [Display(Name = "С оценка")]
        public bool HasGrade { get; set; }

        /// <summary>How the points become a grade: thresholds (of <see cref="GradeScale"/>) or a formula.</summary>
        public GradingMethod GradingMethod { get; set; } = GradingMethod.Thresholds;

        /// <summary>The thresholds used with <see cref="GradingMethod.Thresholds"/>; null means the system scale.</summary>
        public int? GradeScaleId { get; set; }
        public GradeScale? GradeScale { get; set; }

        /// <summary>Whether the students can hand in now; the teacher can close it at any time.</summary>
        public bool IsOpen { get; set; } = true;

        public DateTime CreatedOn { get; set; }

        public ICollection<AssignmentFile> Files { get; set; } = new List<AssignmentFile>();

        public ICollection<AssignmentSubmission> Submissions { get; set; } = new List<AssignmentSubmission>();
    }
}
