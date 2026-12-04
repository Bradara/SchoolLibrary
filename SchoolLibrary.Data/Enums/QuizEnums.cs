namespace SchoolLibrary.Data.Enums;

/// <summary>How a quiz is taken. The numbers are stored in the database.</summary>
public enum QuizMode
{
    /// <summary>Open practice: immediate feedback, unlimited retries, no timer, no code.</summary>
    Practice = 0,

    /// <summary>A timed exam entered by code, one attempt, result shown at the end.</summary>
    Exam = 1
}

/// <summary>The kind of a quiz question. The numbers are stored in the database.</summary>
public enum QuestionType
{
    /// <summary>Exactly one correct option.</summary>
    SingleChoice = 0,

    /// <summary>A statement to mark true or false: two fixed options, "Вярно" first, never shuffled.</summary>
    TrueFalse = 1,

    /// <summary>
    /// Several options may be correct; the student ticks any number of them. Each option carries a share
    /// of the points (positive for correct, negative for wrong) and the ticked shares are added up.
    /// </summary>
    MultipleChoice = 2,

    /// <summary>
    /// The student types a short answer. The options are the accepted answers (with <c>*</c> matching any
    /// text), each with its share of the points; the best matching one counts.
    /// </summary>
    ShortAnswer = 3,

    /// <summary>
    /// The student types a number. The options are the accepted values (stored with a decimal point, or
    /// <c>*</c> for any number), each with a tolerance and a share of the points; the best match counts.
    /// </summary>
    Numerical = 4,

    /// <summary>
    /// The student matches each item on the left (an option's text) with an answer on the right (its
    /// <c>MatchText</c>), picked from a list. An option with empty text is an extra wrong answer on the right.
    /// The points are shared equally between the items.
    /// </summary>
    Matching = 5,

    /// <summary>
    /// Not a question: text shown between the questions (instructions, a passage to read). It has no options,
    /// is worth 0 points, takes no number and is never drawn at random from a section.
    /// </summary>
    Description = 6,

    /// <summary>
    /// The student writes a program in the question's <c>CodeLanguage</c>. It is run on a separate sandbox
    /// server with the input of every test case and its output is compared with the expected output.
    /// </summary>
    Code = 7
}

/// <summary>How a quiz item pulls questions from the bank. The numbers are stored in the database.</summary>
public enum QuizItemKind
{
    /// <summary>One specific question chosen from the bank.</summary>
    FixedQuestion = 0,

    /// <summary>A number of questions drawn at random from a section when the student starts.</summary>
    RandomFromSection = 1
}

/// <summary>How an exam's points become a 2–6 grade. The numbers are stored in the database.</summary>
public enum GradingMethod
{
    /// <summary>A lowest percentage of the points for each grade 3–6; the grade is a whole number.</summary>
    Thresholds = 0,

    /// <summary>points / maximum × 6, with two decimals; below 3,00 the grade is a 2.</summary>
    TimesSix = 1,

    /// <summary>2 + 4 × points / maximum, with two decimals; below 3,00 the grade is a 2.</summary>
    TwoPlusFour = 2
}

/// <summary>Who handed an exam attempt in. The numbers are stored in the database.</summary>
public enum AttemptSubmitter
{
    /// <summary>The student pressed "Предай" (or the page did it for them: timer, proctoring).</summary>
    Student = 0,

    /// <summary>The teacher submitted the attempt with the answers last saved as a draft.</summary>
    Teacher = 1,

    /// <summary>The server submitted it with the draft after the time limit ran out.</summary>
    TimeExpired = 2
}

/// <summary>How a question's text (and a code question's statement) is written. The numbers are stored in the database.</summary>
public enum TextFormat
{
    /// <summary>Plain text: shown as typed, line breaks kept. Every question written before Markdown is plain.</summary>
    Plain = 0,

    /// <summary>Markdown, shown like a document: formulas, tables, code, graphs and drawings.</summary>
    Markdown = 1
}
