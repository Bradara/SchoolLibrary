using Microsoft.AspNetCore.Mvc;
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

    /// <summary>The "lesson path" bar: the lesson's stops with the current one marked, and the previous and next.</summary>
    /// <param name="Current">Number of the stop being shown: 1 is the lesson itself.</param>
    /// <param name="CourseId">When the lesson is a step of a course, the course id — kept on every link so the course bar stays.</param>
    /// <param name="CourseItemId">The lesson's own course-item id (the step links carry this, not their own item id).</param>
    public sealed record LessonPathBarModel(LessonPath Path, int Current, int? CourseId = null, int? CourseItemId = null)
    {
        /// <summary>The step being shown, or null on the lesson itself.</summary>
        public LessonStep? CurrentStep => Path.Steps.FirstOrDefault(s => s.Number == Current);

        /// <summary>Whether the stop before the current one is the lesson itself.</summary>
        public bool PreviousIsLesson => Current > 1 && Previous == null;

        /// <summary>The nearest step before the current one that can be opened (null when it is the lesson or there is none).</summary>
        public LessonStep? Previous => Path.Steps.LastOrDefault(s => s.Number < Current && s.IsAvailable);

        /// <summary>The nearest step after the current one that can be opened.</summary>
        public LessonStep? Next => Path.Steps.FirstOrDefault(s => s.Number > Current && s.IsAvailable);

        /// <summary>
        /// The bar for a page opened from a lesson (<c>?lesson=</c>): only when that item really is a step of the
        /// lesson the viewer may see; otherwise null and the page is shown on its own.
        /// </summary>
        public static LessonPathBarModel? ForStep(LessonPath? path, LessonStepKind kind, int targetId,
            int? courseId = null, int? courseItemId = null) =>
            path?.Find(kind, targetId) is { } step ? new LessonPathBarModel(path, step.Number, courseId, courseItemId) : null;
    }

    /// <summary>Where the stops of a lesson lead. An exam never shows its code.</summary>
    public static class LessonLinks
    {
        public static string? Lesson(IUrlHelper url, LessonPathBarModel bar) =>
            url.Action("Details", "Resources", new { id = bar.Path.LessonId, course = bar.CourseId, courseItem = bar.CourseItemId });

        /// <summary>
        /// The page of a step, with the lesson in the address so the page shows the path. The student enters an
        /// exam on the exam page; the teacher goes to the exam's management page. Null for an unavailable step.
        /// When the lesson is opened from a course, every link carries the course too.
        /// </summary>
        public static string? Step(IUrlHelper url, LessonPathBarModel bar, LessonStep step) => !step.IsAvailable ? null : step.Kind switch
        {
            LessonStepKind.Quiz => url.Action("Solve", "Quizzes", new { id = step.TargetId, lesson = bar.Path.LessonId, course = bar.CourseId, courseItem = bar.CourseItemId }),
            LessonStepKind.Exam => bar.Path.CanEdit
                ? url.Action("Details", "Exams", new { id = step.TargetId, lesson = bar.Path.LessonId, course = bar.CourseId, courseItem = bar.CourseItemId })
                : step.IsCourseExam
                    ? url.Action("CourseExam", "Quizzes", new { id = step.TargetId, course = bar.CourseId, courseItem = bar.CourseItemId })
                    : url.Action("Exam", "Quizzes", new { lesson = bar.Path.LessonId, exam = step.TargetId, course = bar.CourseId, courseItem = bar.CourseItemId }),
            _ => url.Action("Details", "Resources", new { id = step.TargetId, lesson = bar.Path.LessonId, course = bar.CourseId, courseItem = bar.CourseItemId })
        };

        /// <summary>The key a browser keeps for a seen step ("r:12"); stays the same when the steps are reordered.</summary>
        public static string Key(LessonStep step) => LessonTargetValue.Format(step.Kind, step.TargetId);
    }
}
