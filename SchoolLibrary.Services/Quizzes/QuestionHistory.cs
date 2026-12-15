using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>
/// What a student's submitted practice runs say about the questions of a quiz: which are hard for them and which
/// they have answered at all. Used to choose the questions of the next run.
/// </summary>
public sealed class QuestionHistory
{
    /// <summary>How many full-credit answers in a row make a hard question stop being hard.</summary>
    public const int RightToLearn = 2;

    /// <summary>Questions last answered without full credit and not yet answered right enough times since.</summary>
    public IReadOnlySet<int> Hard { get; }

    /// <summary>Questions answered at least once; a skipped question still counts as new.</summary>
    public IReadOnlySet<int> Answered { get; }

    private QuestionHistory(IReadOnlySet<int> hard, IReadOnlySet<int> answered)
    {
        Hard = hard;
        Answered = answered;
    }

    /// <param name="answers">Each answer given (question id, whether it earned full credit), the oldest first.</param>
    public static QuestionHistory From(IEnumerable<(int QuestionId, bool IsCorrect)> answers)
    {
        // For a hard question: the right answers in a row since it was last answered wrong
        var rightSince = new Dictionary<int, int>();
        var answered = new HashSet<int>();
        foreach (var (questionId, isCorrect) in answers)
        {
            answered.Add(questionId);
            if (!isCorrect)
            {
                rightSince[questionId] = 0;
            }
            else if (rightSince.TryGetValue(questionId, out var right))
            {
                if (right + 1 >= RightToLearn)
                {
                    rightSince.Remove(questionId);
                }
                else
                {
                    rightSince[questionId] = right + 1;
                }
            }
        }

        return new QuestionHistory(rightSince.Keys.ToHashSet(), answered);
    }

    /// <summary>
    /// Draws <paramref name="count"/> questions at random: about half of them hard ones, then questions never
    /// answered, then the hard ones left, and only then questions the student already knows.
    /// </summary>
    public IReadOnlyList<Question> Draw(IEnumerable<Question> pool, int count, Random rng)
    {
        var shuffled = QuizShuffle.Shuffle(pool, rng);
        var hard = shuffled.Where(q => Hard.Contains(q.Id)).ToList();
        var fresh = shuffled.Where(q => !Answered.Contains(q.Id));
        var known = shuffled.Where(q => Answered.Contains(q.Id) && !Hard.Contains(q.Id));
        var half = (count + 1) / 2;

        return hard.Take(half).Concat(fresh).Concat(hard.Skip(half)).Concat(known).Take(count).ToList();
    }
}
