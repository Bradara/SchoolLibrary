using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Quizzes;

/// <summary>Runs the programs among a set of answers, for grading them while the student waits.</summary>
public static class CodeAnswers
{
    /// <summary>
    /// Runs the code answers among <paramref name="questions"/> on the sandbox server, one after another
    /// (the server's line limits how many run at once). Without a server they are stored as not checked.
    /// </summary>
    public static async Task<IReadOnlyDictionary<int, CodeOutcome>> RunAsync(CodeGrader? grader, IEnumerable<Question> questions,
        IReadOnlyDictionary<int, SubmittedAnswer> answers, IReadOnlyDictionary<int, int>? wrongChecks)
    {
        var outcomes = new Dictionary<int, CodeOutcome>();
        foreach (var question in questions.Where(q => q.Type == QuestionType.Code))
        {
            var program = answers.TryGetValue(question.Id, out var answer) ? answer?.Text : null;
            if (grader == null)
            {
                outcomes[question.Id] = new CodeOutcome(program ?? string.Empty, 0m, false,
                    string.IsNullOrWhiteSpace(program) ? null : StoredCodeResults.NotChecked("Проверката на код не е настроена."));
                continue;
            }

            var grade = await grader.GradeAsync(question, program, answer?.Language);
            outcomes[question.Id] = CodePenalty.Apply(grade, question, wrongChecks?.GetValueOrDefault(question.Id) ?? 0);
        }

        return outcomes;
    }
}
