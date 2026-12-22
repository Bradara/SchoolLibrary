using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>A topic of a course; the teachers set the order and can hide it with everything in it.</summary>
    public class CourseTopic
    {
        public const int MaxTitleLength = 200;
        public const int MaxSummaryLength = 1000;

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

        public ICollection<CourseItem> Items { get; set; } = new List<CourseItem>();
    }
}
