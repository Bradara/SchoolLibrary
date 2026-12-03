using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Lessons;

namespace SchoolLibrary.ViewModels
{
    /// <summary>The page where a teacher adds and orders the steps of a lesson.</summary>
    public class LessonStepsViewModel
    {
        public required LessonPath Path { get; init; }
        public required LessonCandidateSource Source { get; init; }
        public string? Search { get; init; }
        public bool SameSubject { get; init; }
        public required PagedResult<LessonCandidate> Candidates { get; init; }

        /// <summary>The picker tabs with their Bulgarian names and icons.</summary>
        public static IReadOnlyList<(LessonCandidateSource Source, string Name, string Icon)> Tabs { get; } = new[]
        {
            (LessonCandidateSource.Free, "Свободни ресурси", "bi-globe2"),
            (LessonCandidateSource.Uploads, "Качени материали", "bi-file-earmark-arrow-up"),
            (LessonCandidateSource.Quizzes, "Упражнения", LessonStepLooks.QuizIcon),
            (LessonCandidateSource.Exams, "Изпити", LessonStepLooks.ExamIcon)
        };

        /// <summary>Whether the "same subject" filter applies to this tab (quizzes and exams have no subject).</summary>
        public bool HasSubjectFilter => Source is LessonCandidateSource.Free or LessonCandidateSource.Uploads;
    }

    /// <summary>Picker values: "r:12" (resource), "q:5" (quiz), "e:3" (exam). Anything else is dropped.</summary>
    public static class LessonTargetValue
    {
        public static string Format(LessonStepKind kind, int id) => kind switch
        {
            LessonStepKind.Quiz => "q:" + id,
            LessonStepKind.Exam => "e:" + id,
            _ => "r:" + id
        };

        public static List<LessonTarget> Parse(IEnumerable<string>? values)
        {
            var result = new List<LessonTarget>();
            foreach (var value in values ?? Enumerable.Empty<string>())
            {
                if (value is not { Length: > 2 } || value[1] != ':'
                    || !int.TryParse(value.AsSpan(2), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
                    || id <= 0)
                {
                    continue;
                }

                LessonStepKind? kind = value[0] switch
                {
                    'r' => LessonStepKind.Resource,
                    'q' => LessonStepKind.Quiz,
                    'e' => LessonStepKind.Exam,
                    _ => null
                };
                if (kind != null)
                {
                    result.Add(new LessonTarget(kind.Value, id));
                }
            }

            return result;
        }
    }
}
