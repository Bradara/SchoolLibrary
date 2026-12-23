using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>A message of a course's teacher, shown in the announcements topic, newest first.</summary>
    public class CourseAnnouncement
    {
        public const int MaxTextLength = 4000;
        public const int MaxPerCourse = 200;

        public int Id { get; set; }

        public int CourseId { get; set; }
        public Course Course { get; set; } = null!;

        /// <summary>The text, in Markdown.</summary>
        [Required(ErrorMessage = "Напишете обявлението")]
        [MaxLength(MaxTextLength, ErrorMessage = "Обявлението не може да бъде по-дълго от {1} символа")]
        [Display(Name = "Обявление")]
        public string Text { get; set; } = string.Empty;

        /// <summary>Who wrote it; null if the account was deleted.</summary>
        public string? AuthorId { get; set; }
        public ApplicationUser? Author { get; set; }

        public DateTime CreatedOn { get; set; }

        /// <summary>When the text was last changed (UTC), or null.</summary>
        public DateTime? EditedOn { get; set; }
    }
}
