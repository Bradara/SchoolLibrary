using System.ComponentModel.DataAnnotations;
using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// One try of a student at an assignment. Returned work stays with the teacher's comment and the next try
    /// gets the next number; the last one counts.
    /// </summary>
    public class AssignmentSubmission
    {
        public const int MaxTextLength = 20_000;
        public const int MaxCommentLength = 2000;

        public int Id { get; set; }

        public int AssignmentId { get; set; }
        public Assignment Assignment { get; set; } = null!;

        /// <summary>The student; the work is deleted with the account.</summary>
        [Required]
        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;

        /// <summary>Which try this is, from 1.</summary>
        public int Number { get; set; } = 1;

        public SubmissionStatus Status { get; set; } = SubmissionStatus.Draft;

        /// <summary>The student's text, in Markdown.</summary>
        [MaxLength(MaxTextLength, ErrorMessage = "Текстът не може да бъде по-дълъг от {1} символа")]
        public string? Text { get; set; }

        /// <summary>When the draft was last saved (UTC).</summary>
        public DateTime SavedOn { get; set; }

        /// <summary>When it was handed in (UTC); null for a draft.</summary>
        public DateTime? SubmittedOn { get; set; }

        /// <summary>How long after the deadline it was handed in; null when on time or without a deadline.</summary>
        public int? LateBySeconds { get; set; }

        /// <summary>The teacher's points; set only for graded work.</summary>
        public decimal? Points { get; set; }

        [MaxLength(MaxCommentLength, ErrorMessage = "Коментарът не може да бъде по-дълъг от {1} символа")]
        public string? Comment { get; set; }

        /// <summary>When it was graded or returned (UTC).</summary>
        public DateTime? ReviewedOn { get; set; }

        /// <summary>Who graded or returned it; null also after that account is deleted.</summary>
        public string? ReviewedById { get; set; }
        public ApplicationUser? ReviewedBy { get; set; }

        public ICollection<SubmissionFile> Files { get; set; } = new List<SubmissionFile>();
    }
}
