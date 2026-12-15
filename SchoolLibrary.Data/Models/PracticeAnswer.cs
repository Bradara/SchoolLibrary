namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// One question of a practice run and how it went. The row exists from the start of the run (it fixes the
    /// questions and their order) and gets its points when the run is submitted. It is a row rather than a part
    /// of the answers' JSON so that hard questions and weak topics can be found with a query.
    /// </summary>
    public class PracticeAnswer
    {
        public int Id { get; set; }

        public int SessionId { get; set; }
        public PracticeSession Session { get; set; } = null!;

        public int QuestionId { get; set; }
        public Question Question { get; set; } = null!;

        /// <summary>Position of the question within the run.</summary>
        public int Order { get; set; }

        /// <summary>Whether the student answered; a skipped question is told apart from a wrong one.</summary>
        public bool IsAnswered { get; set; }

        /// <summary>Whether the answer earned full credit.</summary>
        public bool IsCorrect { get; set; }

        /// <summary>The points the answer earned; fractional with partial credit.</summary>
        public decimal AwardedPoints { get; set; }

        /// <summary>What the question was worth when it was graded; 0 before that and for a description.</summary>
        public decimal MaxPoints { get; set; }

        /// <summary>For a code question: the wrong presses of "Провери", which take points off.</summary>
        public int WrongChecks { get; set; }

        /// <summary>For a code question: the stored result of running the program, as JSON; otherwise null.</summary>
        public string? CodeResults { get; set; }
    }
}
