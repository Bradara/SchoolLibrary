using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// One thing in a course topic: a resource (lesson, uploaded material or free resource), a practice quiz,
    /// an exam or an assignment. Exactly one target is set. Deleting the target removes the item.
    /// </summary>
    public class CourseItem
    {
        public const int MaxNoteLength = 200;
        public const int MaxPerTopic = 50;

        public int Id { get; set; }

        public int TopicId { get; set; }
        public CourseTopic Topic { get; set; } = null!;

        /// <summary>The position in the topic, from 1.</summary>
        public int Order { get; set; }

        public int? ResourceId { get; set; }
        public Resource? Resource { get; set; }

        public int? QuizId { get; set; }
        public Quiz? Quiz { get; set; }

        public int? ExamAssignmentId { get; set; }
        public ExamAssignment? ExamAssignment { get; set; }

        public int? AssignmentId { get; set; }
        public Assignment? Assignment { get; set; }

        /// <summary>A short instruction from the teacher, shown with the item.</summary>
        [MaxLength(MaxNoteLength, ErrorMessage = "Указанието може да е до {1} знака.")]
        public string? Note { get; set; }

        /// <summary>A hidden item is seen only by the course's teachers.</summary>
        public bool IsHidden { get; set; }

        /// <summary>
        /// When the students start to see it (UTC); null means at once. Until then only the course's teachers do.
        /// </summary>
        public DateTime? VisibleFrom { get; set; }

        /// <summary>The groups it is for; empty means everybody. Always loaded, so it is never shown to all by mistake.</summary>
        public ICollection<CourseGroup> Groups { get; set; } = new List<CourseGroup>();
    }
}
