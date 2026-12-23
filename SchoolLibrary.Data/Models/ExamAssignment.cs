using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// A practice quiz given as an exam to a class (entered by its code, with a name and class number) or to a
    /// course (started from the course by its signed-in students; the code is not used). Exactly one of
    /// <see cref="SchoolClassId"/> and <see cref="CourseId"/> is set. The assignment carries what makes it an
    /// exam: the time limit, proctoring, whether it accepts new attempts, and whether students may see their
    /// results (off until the teacher releases them).
    /// </summary>
    public class ExamAssignment
    {
        public int Id { get; set; }

        public int QuizId { get; set; }
        public Quiz Quiz { get; set; } = null!;

        /// <summary>The class the exam is for; null for a course exam.</summary>
        public int? SchoolClassId { get; set; }
        public SchoolClass? SchoolClass { get; set; }

        /// <summary>The course the exam is for; null for a class exam.</summary>
        public int? CourseId { get; set; }
        public Course? Course { get; set; }

        /// <summary>The code students type to enter a class exam; unique across exams (generated, unused for a course exam).</summary>
        [Required]
        [MaxLength(12)]
        public string Code { get; set; } = string.Empty;

        /// <summary>Minutes allowed for an attempt. Null means no time limit.</summary>
        public int? TimeLimitMinutes { get; set; }

        /// <summary>How many times a student may leave the page before the attempt is auto-submitted. Null means no proctoring.</summary>
        public int? MaxLeaves { get; set; }

        /// <summary>Whether code questions suggest keywords and common functions while the student types.</summary>
        public bool CodeHints { get; set; } = true;

        /// <summary>Whether the questions are shown one per screen with a question navigator (otherwise all at once).</summary>
        public bool OneQuestionPerPage { get; set; } = true;

        /// <summary>Whether students can start the exam now.</summary>
        public bool IsOpen { get; set; }

        /// <summary>Whether students may see their score, grade and answers.</summary>
        public bool ResultsReleased { get; set; }

        /// <summary>How the points become a grade: thresholds (of <see cref="GradeScale"/>) or a formula.</summary>
        public GradingMethod GradingMethod { get; set; } = GradingMethod.Thresholds;

        /// <summary>The thresholds used with <see cref="GradingMethod.Thresholds"/>; null means the system scale.</summary>
        public int? GradeScaleId { get; set; }
        public GradeScale? GradeScale { get; set; }

        public DateTime CreatedOn { get; set; }

        public ICollection<QuizAttempt> Attempts { get; set; } = new List<QuizAttempt>();

        /// <summary>Whether the exam is for a course (its students are signed in) rather than a class.</summary>
        [NotMapped]
        public bool IsCourseExam => CourseId != null;

        /// <summary>Who the exam is for: the class name or the course title.</summary>
        [NotMapped]
        public string TargetName => SchoolClass?.Name ?? Course?.Title ?? string.Empty;

        /// <summary>The teacher whose grade scales the exam uses: the class's teacher or the course's owner.</summary>
        [NotMapped]
        public string? ScaleOwnerId => SchoolClass?.OwnerId ?? Course?.OwnerId;
    }
}
