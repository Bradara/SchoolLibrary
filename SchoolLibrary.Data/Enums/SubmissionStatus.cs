namespace SchoolLibrary.Data.Enums
{
    /// <summary>Where a student's work on an assignment is.</summary>
    public enum SubmissionStatus
    {
        /// <summary>Being written; the teachers do not see its content.</summary>
        Draft = 0,

        /// <summary>Handed in and waiting for the teacher; the student may still replace it before the deadline.</summary>
        Submitted = 1,

        /// <summary>Sent back with a comment; the student hands in a new one.</summary>
        Returned = 2,

        /// <summary>Has points; the student sees them right away.</summary>
        Graded = 3
    }
}
