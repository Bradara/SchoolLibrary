using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>A topic of a course; the teachers set the order and can hide it with everything in it.</summary>
    public class CourseTopic
    {
        public const int MaxTitleLength = 200;
        public const int MaxSummaryLength = 1000;

        /// <summary>The name the announcements topic starts with (the teachers can change it).</summary>
        public const string AnnouncementsTitle = "Обявления";

        public int Id { get; set; }

        public int CourseId { get; set; }
        public Course Course { get; set; } = null!;

        /// <summary>The position in the course, from 1.</summary>
        public int Order { get; set; }

        [Required(ErrorMessage = "Въведете име на темата")]
        [MaxLength(MaxTitleLength, ErrorMessage = "Името не може да бъде по-дълго от {1} символа")]
        [Display(Name = "Тема")]
        public string Title { get; set; } = string.Empty;

        [MaxLength(MaxSummaryLength, ErrorMessage = "Описанието не може да бъде по-дълго от {1} символа")]
        [Display(Name = "Описание")]
        public string? Summary { get; set; }

        /// <summary>A hidden topic and its items are seen only by the course's teachers.</summary>
        public bool IsHidden { get; set; }

        /// <summary>
        /// When the students start to see it (UTC); null means at once. Until then only the course's teachers do.
        /// </summary>
        public DateTime? VisibleFrom { get; set; }

        /// <summary>
        /// While it waits for its time the students see its name and the date, but nothing in it. Otherwise they do not
        /// know of it.
        /// </summary>
        public bool ShowLocked { get; set; }

        /// <summary>The groups it is for; empty means everybody. Always loaded, so it is never shown to all by mistake.</summary>
        public ICollection<CourseGroup> Groups { get; set; } = new List<CourseGroup>();

        /// <summary>
        /// The course's announcements topic: made with the course, always first, cannot be moved or deleted.
        /// One per course.
        /// </summary>
        public bool IsAnnouncements { get; set; }

        public ICollection<CourseItem> Items { get; set; } = new List<CourseItem>();
    }
}
