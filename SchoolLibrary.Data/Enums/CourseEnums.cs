namespace SchoolLibrary.Data.Enums
{
    /// <summary>Who can find a course and see what is in it.</summary>
    public enum CourseAccess
    {
        /// <summary>Only the members see the course and its content.</summary>
        Private = 0,

        /// <summary>Every signed-in user sees the course in the list and can join it; the content is for the members.</summary>
        Open = 1,

        /// <summary>Everyone, guests included, sees the course and reads its content; joining keeps the progress.</summary>
        Public = 2
    }

    /// <summary>What a member does in a course. The creator is the course's owner and is not a member row.</summary>
    public enum CourseRole
    {
        /// <summary>Edits the content, adds members and grades, like the owner, but cannot delete the course.</summary>
        Teacher = 0,

        /// <summary>Sees the visible content, solves and submits.</summary>
        Student = 1
    }

    /// <summary>Whether a member is already in the course.</summary>
    public enum CourseMemberStatus
    {
        Active = 0,

        /// <summary>Joined with the code of a course that needs the teacher's approval; sees nothing yet.</summary>
        Pending = 1
    }
}
