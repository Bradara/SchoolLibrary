using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// A part of a course's students, for example a half of the class. A student is in at most one group. A topic or an
    /// item given to groups is shown only to their students; one without groups is for everybody.
    /// </summary>
    public class CourseGroup
    {
        public const int MaxNameLength = 100;

        public int Id { get; set; }

        public int CourseId { get; set; }
        public Course Course { get; set; } = null!;

        [Required(ErrorMessage = "Въведете име на групата")]
        [MaxLength(MaxNameLength, ErrorMessage = "Името не може да бъде по-дълго от {1} символа")]
        [Display(Name = "Група")]
        public string Name { get; set; } = string.Empty;

        public ICollection<CourseMember> Members { get; set; } = new List<CourseMember>();
    }
}
