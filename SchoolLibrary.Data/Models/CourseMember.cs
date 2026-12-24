using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Data.Models
{
    /// <summary>A user in a course: a teacher who helps run it or a student. A user is in a course at most once.</summary>
    public class CourseMember
    {
        public int Id { get; set; }

        public int CourseId { get; set; }
        public Course Course { get; set; } = null!;

        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;

        public CourseRole Role { get; set; } = CourseRole.Student;

        /// <summary>Only a student can be pending; a teacher is always added by the course's teachers.</summary>
        public CourseMemberStatus Status { get; set; } = CourseMemberStatus.Active;

        /// <summary>The student's group in the same course; null when in none. A teacher has no group.</summary>
        public int? GroupId { get; set; }
        public CourseGroup? Group { get; set; }

        /// <summary>When the user joined or was added (UTC).</summary>
        public DateTime JoinedOn { get; set; }
    }
}
