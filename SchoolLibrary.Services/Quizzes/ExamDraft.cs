using System.Text.Json;
using System.Text.Json.Serialization;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>
/// The answers of an unfinished exam attempt, kept on the server as JSON (<c>QuizAttempt.DraftAnswers</c>):
/// question id → the answer in the same shape as a submitted one. Unanswered questions are left out.
/// </summary>
public static class ExamDraft
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // The stored shape: short names, only the parts a question type uses
    private sealed record StoredAnswer(
        [property: JsonPropertyName("o")] int? OptionId,
        [property: JsonPropertyName("m")] List<int>? OptionIds,
        [property: JsonPropertyName("t")] string? Text,
        [property: JsonPropertyName("p")] Dictionary<int, string>? Pairs,
        [property: JsonPropertyName("l")] string? Language = null);

    /// <summary>
    /// The answers given for <paramref name="questionIds"/> (all of them when null), without the unanswered
    /// ones, as JSON; null when nothing is answered.
    /// </summary>
    public static string? Serialize(IReadOnlyDictionary<int, SubmittedAnswer> answers, IReadOnlyCollection<int>? questionIds = null)
    {
        var stored = new SortedDictionary<int, StoredAnswer>();
        foreach (var (questionId, answer) in answers)
        {
            if (answer == null || IsEmpty(answer) || (questionIds != null && !questionIds.Contains(questionId)))
            {
                continue;
            }

            stored[questionId] = new StoredAnswer(
                answer.OptionId,
                answer.OptionIds is { Count: > 0 } ids ? ids.Distinct().ToList() : null,
                string.IsNullOrEmpty(answer.Text) ? null : answer.Text,
                answer.Pairs is { Count: > 0 } pairs ? pairs.ToDictionary(p => p.Key, p => p.Value) : null,
                answer.Language);
        }

        return stored.Count == 0 ? null : JsonSerializer.Serialize(stored, Options);
    }

    /// <summary>The answers in a stored draft; empty when there is none or it cannot be read.</summary>
    public static IReadOnlyDictionary<int, SubmittedAnswer> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<int, SubmittedAnswer>();
        }

        Dictionary<int, StoredAnswer?>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Dictionary<int, StoredAnswer?>>(json, Options);
        }
        catch (JsonException)
        {
            return new Dictionary<int, SubmittedAnswer>();
        }

        var answers = new Dictionary<int, SubmittedAnswer>();
        foreach (var (questionId, answer) in stored ?? new Dictionary<int, StoredAnswer?>())
        {
            if (answer == null)
            {
                continue;
            }

            // The limits of a submitted answer apply again (the column could have been written by hand)
            var text = answer.Text is { Length: > CodeGrader.MaxCodeLength } tooLong ? tooLong[..CodeGrader.MaxCodeLength] : answer.Text;
            var parsed = new SubmittedAnswer(
                answer.OptionId,
                answer.OptionIds is { Count: > 0 } ids ? ids.Distinct().ToList() : null,
                string.IsNullOrEmpty(text) ? null : text,
                answer.Pairs is { Count: > 0 } pairs ? pairs : null,
                CodeRunning.CodeLanguages.IsSupported(answer.Language) ? answer.Language : null);
            if (!IsEmpty(parsed))
            {
                answers[questionId] = parsed;
            }
        }

        return answers;
    }

    private static bool IsEmpty(SubmittedAnswer answer)
        => answer.OptionId == null
            && answer.TickedOptionIds.Count == 0
            && string.IsNullOrEmpty(answer.Text)
            && answer.MatchedPairs.Count == 0;
}
