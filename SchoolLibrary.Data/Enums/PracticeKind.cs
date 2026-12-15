namespace SchoolLibrary.Data.Enums
{
    /// <summary>What a saved run of a practice quiz consists of.</summary>
    public enum PracticeKind
    {
        /// <summary>The whole practice, as the teacher composed it.</summary>
        Full = 0,

        /// <summary>Only the questions the student found hard ("Само трудните"); not comparable with a full run.</summary>
        HardOnly = 1
    }
}
