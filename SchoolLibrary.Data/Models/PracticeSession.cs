using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// One run of a practice quiz by a signed-in student, seen only by that student. It is kept apart from the
    /// exam attempts: a practice never stops the teacher from editing the quiz and has no grade. Starting over
    /// archives the run, so a student has at most one current run of a quiz.
    /// </summary>
    public class PracticeSession
    {
        public int Id { get; set; }

        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;

        public int QuizId { get; set; }
        public Quiz Quiz { get; set; } = null!;

        public PracticeKind Kind { get; set; }

        /// <summary>Fixes the order of the answer options, so coming back shows them in the same places.</summary>
        public int Seed { get; set; }

        /// <summary>When the run was started (UTC).</summary>
        public DateTime StartedOn { get; set; }

        /// <summary>When the answers were last saved (UTC).</summary>
        public DateTime UpdatedOn { get; set; }

        /// <summary>When the run was graded (UTC); null while it is being solved.</summary>
        public DateTime? SubmittedOn { get; set; }

        /// <summary>When the student started over (UTC); null for the current run.</summary>
        public DateTime? ArchivedOn { get; set; }

        /// <summary>
        /// The student's answers as JSON (question id → answer, the same shape as an exam draft), both while
        /// solving and after submitting; null when nothing is answered.
        /// </summary>
        public string? Answers { get; set; }

        /// <summary>The points scored when the run was submitted; later edits of the questions do not change them.</summary>
        public decimal Score { get; set; }

        /// <summary>The most points the run could bring when it was submitted.</summary>
        public decimal MaxScore { get; set; }

        /// <summary>The questions of the run, in order.</summary>
        public ICollection<PracticeAnswer> Questions { get; set; } = new List<PracticeAnswer>();
    }
}
