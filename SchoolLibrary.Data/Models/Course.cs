using System.ComponentModel.DataAnnotations;
using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// A course: topics in order, each with lessons, materials, practice quizzes and exams. Who sees it is set
    /// by <see cref="Access"/>; a private course is hidden even from teachers who are not members.
    /// </summary>
    public class Course
    {
        public const int MaxTitleLength = 200;
        public const int MaxDescriptionLength = 4000;
        public const int MaxEnrollCodeLength = 12;

        public int Id { get; set; }

        [Required(ErrorMessage = "Въведете име на курса")]
        [MaxLength(MaxTitleLength, ErrorMessage = "Името не може да бъде по-дълго от {1} символа")]
        [Display(Name = "Име")]
        public string Title { get; set; } = string.Empty;

        /// <summary>What the course is about, in Markdown.</summary>
        [MaxLength(MaxDescriptionLength, ErrorMessage = "Описанието не може да бъде по-дълго от {1} символа")]
        [Display(Name = "Описание")]
        public string? Description { get; set; }

        [Display(Name = "Достъп")]
        public CourseAccess Access { get; set; } = CourseAccess.Private;

        /// <summary>The code students type to join; null when joining with a code is turned off. Unique across courses.</summary>
        [MaxLength(MaxEnrollCodeLength)]
        public string? EnrollCode { get; set; }

        /// <summary>Whether a student who joins with the code waits for the teacher's approval.</summary>
        [Display(Name = "Записването с код изисква одобрение")]
        public bool RequireApproval { get; set; }

        /// <summary>The license of the course's own content; required once the course is open or public.</summary>
        [Display(Name = "Лиценз")]
        public int? LicenseId { get; set; }
        public License? License { get; set; }

        public DateTime CreatedOn { get; set; }

        /// <summary>When the course was archived (UTC); an archived course is read-only. Null while it is in use.</summary>
        public DateTime? ArchivedOn { get; set; }

        /// <summary>Set by an administrator (e.g. after a report): only the course's teachers and administrators see it.</summary>
        public bool IsHiddenByAdmin { get; set; }

        /// <summary>The teacher who created the course; null if the account was deleted (an administrator can hand it over).</summary>
        public string? OwnerId { get; set; }
        public ApplicationUser? Owner { get; set; }

        /// <summary>
        /// The course of another teacher this one was copied from, shown as "По курса на …". The title stays when that
        /// course is deleted, and the author while their profile exists.
        /// </summary>
        public int? BasedOnCourseId { get; set; }
        public Course? BasedOnCourse { get; set; }

        [MaxLength(MaxTitleLength)]
        public string? BasedOnTitle { get; set; }

        public string? BasedOnOwnerId { get; set; }
        public ApplicationUser? BasedOnOwner { get; set; }

        public ICollection<CourseMember> Members { get; set; } = new List<CourseMember>();

        public ICollection<CourseGroup> Groups { get; set; } = new List<CourseGroup>();

        public ICollection<CourseTopic> Topics { get; set; } = new List<CourseTopic>();

        public ICollection<CourseAnnouncement> Announcements { get; set; } = new List<CourseAnnouncement>();

        public ICollection<Category> Categories { get; set; } = new List<Category>();

        public ICollection<GradeLevel> GradeLevels { get; set; } = new List<GradeLevel>();
    }
}
