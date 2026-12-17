using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>Random ordering of quiz questions and answer options.</summary>
public static class QuizShuffle
{
    /// <summary>Returns the items in random order (Fisher–Yates), leaving the source untouched.</summary>
    public static List<T> Shuffle<T>(IEnumerable<T> items, Random rng)
    {
        var list = items.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }

    /// <summary>
    /// Replaces the question's options with the same options in random order. True/false options keep
    /// their fixed order ("Вярно" first), which students expect. The items of a matching question keep their order too (they may be numbered gaps
    /// in a text); only the answers to choose from are shuffled.
    /// </summary>
    public static void ShuffleOptions(Question question, Random rng)
    {
        if (question.Type == QuestionType.TrueFalse)
        {
            return;
        }

        if (question.Type == QuestionType.Matching)
        {
            question.ShuffledChoices = null; // always start from the same order, so a seed gives the same result
            question.ShuffledChoices = Shuffle(MatchingAnswers.Choices(question), rng);
            return;
        }

        question.Options = Shuffle(question.Options, rng);
    }

    /// <summary>
    /// Shuffles the options of an exam attempt's question with a seed taken from the attempt token and
    /// the question id, so the student sees the same order every time the exam page is reloaded.
    /// </summary>
    public static void ShuffleOptionsForAttempt(Question question, Guid attemptToken)
        => ShuffleOptions(question, new Random(SeedFor(attemptToken, question.Id)));

    /// <summary>Shuffles the options of a saved practice run's question, the same way every time for the run's seed.</summary>
    public static void ShuffleOptionsForRun(Question question, int runSeed)
        => ShuffleOptions(question, new Random(unchecked(runSeed * 31 + question.Id)));

    /// <summary>A stable seed for one question within one attempt.</summary>
    public static int SeedFor(Guid attemptToken, int questionId)
    {
        var bytes = attemptToken.ToByteArray();
        var seed = 17;
        for (var i = 0; i < bytes.Length; i += 4)
        {
            seed = unchecked(seed * 31 + BitConverter.ToInt32(bytes, i));
        }

        return unchecked(seed * 31 + questionId);
    }
}
