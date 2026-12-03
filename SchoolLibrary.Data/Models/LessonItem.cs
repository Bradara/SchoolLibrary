using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// One step of a lesson after the lesson itself: a free or uploaded resource, a practice quiz or a
    /// class exam. Exactly one of <see cref="ResourceId"/>, <see cref="QuizId"/> and
    /// <see cref="ExamAssignmentId"/> is set (check constraint). Deleting the lesson or the linked item
    /// removes the step.
    /// </summary>
    public class LessonItem
    {
        public const int MaxNoteLength = 200;
        public const int MaxPerLesson = 30;

        public int Id { get; set; }

        /// <summary>The lesson (a resource of kind Lesson) the step belongs to.</summary>
        public int LessonId { get; set; }
        public Resource Lesson { get; set; } = null!;

        /// <summary>Position of the step within the lesson, starting at 1 (the lesson itself is step 0).</summary>
        public int Order { get; set; }

        public int? ResourceId { get; set; }
        public Resource? Resource { get; set; }

        public int? QuizId { get; set; }
        public Quiz? Quiz { get; set; }

        public int? ExamAssignmentId { get; set; }
        public ExamAssignment? ExamAssignment { get; set; }

        /// <summary>A short instruction from the teacher, e.g. what to watch or solve.</summary>
        [MaxLength(MaxNoteLength, ErrorMessage = "Указанието може да е до {1} знака.")]
        public string? Note { get; set; }
    }
}
