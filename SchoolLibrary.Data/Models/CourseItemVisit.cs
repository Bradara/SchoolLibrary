namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// A student opened an item of a course. Only that student ever sees it: it marks the materials they have been
    /// through and tells where to go on. Goes with the item and with the student's account.
    /// </summary>
    public class CourseItemVisit
    {
        public int ItemId { get; set; }
        public CourseItem Item { get; set; } = null!;

        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;

        /// <summary>The last time the student opened it (UTC).</summary>
        public DateTime LastOpenedOn { get; set; }

        /// <summary>
        /// The mark "разгледано" of a material: set the first time it is opened, then the student's to take off and put
        /// back. What is handed in (a practice, an exam, an assignment) has its own proof and does not use it.
        /// </summary>
        public bool IsDone { get; set; }
    }
}
