using System.ComponentModel.DataAnnotations;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Exams;

namespace SchoolLibrary.ViewModels;

/// <summary>The exams panel: the teacher's classes and their exams (optionally one class only).</summary>
public class ExamsIndexViewModel
{
    public IReadOnlyList<SchoolClassListItem> Classes { get; set; } = new List<SchoolClassListItem>();

    public IReadOnlyList<ExamAssignmentListItem> Exams { get; set; } = new List<ExamAssignmentListItem>();

    /// <summary>The class the exam list is narrowed to; null shows every class.</summary>
    public int? SelectedClassId { get; set; }
}

/// <summary>The new/rename class form.</summary>
public class SchoolClassFormViewModel
{
    [Required(ErrorMessage = "Въведете име на класа")]
    [StringLength(50, ErrorMessage = "Името е най-много 50 символа")]
    [Display(Name = "Клас")]
    public string Name { get; set; } = string.Empty;
}

/// <summary>The fields of <c>_GradingMethodFields</c>: how points become a grade.</summary>
public interface IGradingChoice
{
    GradingMethod GradingMethod { get; }

    int? GradeScaleId { get; }

    IReadOnlyList<GradeScaleListItem> Scales { get; }
}

/// <summary>The time limit and proctoring of a class exam (used when assigning and when editing).</summary>
public class ExamSettingsViewModel : IGradingChoice
{
    [Range(1, 600, ErrorMessage = "Времето е между 1 и 600 минути")]
    [Display(Name = "Време за изпит (минути)")]
    public int? TimeLimitMinutes { get; set; }

    [Range(0, 100, ErrorMessage = "Напусканията са между 0 и 100")]
    [Display(Name = "Допустими напускания")]
    public int? MaxLeaves { get; set; }

    [Display(Name = "Подсказки при писане на код")]
    public bool CodeHints { get; set; } = true;

    [Display(Name = "По един въпрос на екран")]
    public bool OneQuestionPerPage { get; set; } = true;

    [Display(Name = "Оценяване")]
    public GradingMethod GradingMethod { get; set; } = GradingMethod.Thresholds;

    /// <summary>The teacher's scale for <see cref="GradingMethod.Thresholds"/>; null is the system scale.</summary>
    [Display(Name = "Скала")]
    public int? GradeScaleId { get; set; }

    /// <summary>The scales to pick from (the class teacher's own).</summary>
    public IReadOnlyList<GradeScaleListItem> Scales { get; set; } = new List<GradeScaleListItem>();
}

/// <summary>
/// The "give a practice quiz as an exam" form, with the pickers' choices: to a class, or (opened from a course topic) to
/// the course, where the class is not asked for.
/// </summary>
public class ExamAssignFormViewModel : ExamSettingsViewModel, IValidatableObject
{
    [Range(1, int.MaxValue, ErrorMessage = "Изберете тест")]
    [Display(Name = "Тест")]
    public int QuizId { get; set; }

    [Display(Name = "Клас")]
    public int SchoolClassId { get; set; }

    /// <summary>The course topic the exam is made in; null for a class exam.</summary>
    public int? CourseTopicId { get; set; }

    /// <summary>Where a course exam goes (loaded by the controller, never bound).</summary>
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
    public SchoolLibrary.Services.Courses.CourseTopicPlacement? Placement { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (CourseTopicId == null && SchoolClassId < 1)
        {
            yield return new ValidationResult("Изберете клас", new[] { nameof(SchoolClassId) });
        }
    }

    public IReadOnlyList<SchoolClassListItem> Classes { get; set; } = new List<SchoolClassListItem>();

    public IReadOnlyList<Quiz> Quizzes { get; set; } = new List<Quiz>();
}

/// <summary>One class exam's page: its results and the settings form.</summary>
public class ExamDetailsViewModel
{
    public ExamResults Results { get; set; } = null!;

    public ExamSettingsViewModel Settings { get; set; } = new();

    /// <summary>The path of the lesson the teacher came from, when the exam is one of its steps.</summary>
    public LessonPathBarModel? LessonPath { get; set; }
}

/// <summary>The unfinished attempts of a class exam as the teacher watches them, and when the page was made.</summary>
public class ExamMonitorViewModel
{
    public ExamMonitor Monitor { get; set; } = null!;

    public DateTime Now { get; set; }
}

/// <summary>One unfinished attempt with its saved answers, and when the page was made.</summary>
public class ExamLiveViewModel
{
    public LiveAttemptView Live { get; set; } = null!;

    public DateTime Now { get; set; }
}

/// <summary>Short Bulgarian labels for watching an exam while it is solved.</summary>
public static class ExamLiveLabels
{
    /// <summary>
    /// How long a page may stay silent and still count as open: the page saves every 30 seconds, with room
    /// for one missed save.
    /// </summary>
    public static readonly TimeSpan ActiveWindow = TimeSpan.FromSeconds(75);

    /// <summary>Whether the student's page has been heard from recently.</summary>
    public static bool IsActive(DateTime? lastSeenOn, DateTime now)
        => lastSeenOn is DateTime seen && now - seen <= ActiveWindow;

    /// <summary>"преди 20 сек.", "преди 3 мин.", "преди 2 ч."; "няма връзка" before the first save.</summary>
    public static string LastSeen(DateTime? lastSeenOn, DateTime now)
    {
        if (lastSeenOn is not DateTime seen)
        {
            return "няма връзка";
        }

        var ago = now - seen;
        if (ago < TimeSpan.FromSeconds(5))
        {
            return "сега";
        }

        if (ago < TimeSpan.FromMinutes(1))
        {
            return $"преди {(int)ago.TotalSeconds} сек.";
        }

        return ago < TimeSpan.FromHours(1)
            ? $"преди {(int)ago.TotalMinutes} мин."
            : $"преди {(int)ago.TotalHours} ч.";
    }

    /// <summary>"остават 12 мин.", "остават 40 сек.", "времето изтече"; null without a time limit.</summary>
    public static string? Remaining(DateTime? deadline, DateTime now)
    {
        if (deadline is not DateTime end)
        {
            return null;
        }

        var left = end - now;
        if (left <= TimeSpan.Zero)
        {
            return "времето изтече";
        }

        return left < TimeSpan.FromMinutes(1)
            ? $"остават {(int)Math.Ceiling(left.TotalSeconds)} сек."
            : $"остават {(int)Math.Ceiling(left.TotalMinutes)} мин.";
    }
}
