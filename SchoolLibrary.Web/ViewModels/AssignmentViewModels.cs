using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.ViewModels;

/// <summary>The form of a new assignment (opened from a course topic) or of an existing one.</summary>
public class AssignmentFormViewModel : IGradingChoice, IValidatableObject
{
    [Required(ErrorMessage = "Въведете заглавие на заданието")]
    [StringLength(Assignment.MaxTitleLength, ErrorMessage = "Заглавието е най-много {1} символа")]
    [Display(Name = "Заглавие")]
    public string Title { get; set; } = string.Empty;

    /// <summary>What to do, in Markdown. Named like the field of the Markdown editor.</summary>
    [StringLength(Assignment.MaxInstructionsLength, ErrorMessage = "Условието е най-много {1} символа")]
    [Display(Name = "Условие")]
    public string? Content { get; set; }

    /// <summary>In the server's local time, as the teacher types it.</summary>
    [Display(Name = "Срок")]
    public DateTime? DueOn { get; set; }

    [Display(Name = "Приемай и след срока")]
    public bool AllowLate { get; set; } = true;

    [Display(Name = "Текст, написан на страницата")]
    public bool AcceptsText { get; set; } = true;

    [Display(Name = "PDF и снимки")]
    public bool AcceptsFiles { get; set; } = true;

    [Range(1, Assignment.MaxPointsLimit, ErrorMessage = "Точките са от {1} до {2}")]
    [Display(Name = "Максимум точки")]
    public int MaxPoints { get; set; } = 10;

    [Display(Name = "Показвай и оценка")]
    public bool HasGrade { get; set; }

    [Display(Name = "Оценяване")]
    public GradingMethod GradingMethod { get; set; } = GradingMethod.Thresholds;

    [Display(Name = "Скала")]
    public int? GradeScaleId { get; set; }

    /// <summary>The topic a new assignment is made in.</summary>
    public int? CourseTopicId { get; set; }

    [BindNever]
    public CourseTopicPlacement? Placement { get; set; }

    /// <summary>The assignment being changed, with its course; null for a new one.</summary>
    [BindNever]
    public Assignment? Existing { get; set; }

    [BindNever]
    public IReadOnlyList<GradeScaleListItem> Scales { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!AcceptsText && !AcceptsFiles)
        {
            yield return new ValidationResult("Изберете поне едно: текст или файлове", [nameof(AcceptsText)]);
        }
    }

    public AssignmentInput ToInput() =>
        new(Title, Content, DueOn, AllowLate, AcceptsText, AcceptsFiles, MaxPoints, HasGrade, GradingMethod, GradeScaleId);

    public static AssignmentFormViewModel From(Assignment assignment) => new()
    {
        Title = assignment.Title,
        Content = assignment.Instructions,
        DueOn = assignment.DueOn?.ToLocalTime(),
        AllowLate = assignment.AllowLate,
        AcceptsText = assignment.AcceptsText,
        AcceptsFiles = assignment.AcceptsFiles,
        MaxPoints = assignment.MaxPoints,
        HasGrade = assignment.HasGrade,
        GradingMethod = assignment.GradingMethod,
        GradeScaleId = assignment.GradeScaleId
    };
}

/// <summary>What an assignment asks for, in a few words.</summary>
public static class AssignmentLabels
{
    /// <summary>A stored (UTC) time as the reader's clock shows it: "05.01.2027 18:00".</summary>
    public static string Time(DateTime utc) =>
        utc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string Accepts(Assignment assignment) => (assignment.AcceptsText, assignment.AcceptsFiles) switch
    {
        (true, true) => "текст, PDF или снимки",
        (true, false) => "текст",
        _ => "PDF или снимки"
    };

    public static string Points(int points) => points == 1 ? "1 точка" : $"{points} точки";

    /// <summary>"само точки", "по скала „Моята“", "точки / максимум × 6".</summary>
    public static string Grading(Assignment assignment)
    {
        if (!assignment.HasGrade)
        {
            return "само точки, без оценка";
        }

        return assignment.GradingMethod != GradingMethod.Thresholds
            ? "оценка: " + ExamGrading.MethodName(assignment.GradingMethod)
            : assignment.GradeScale is { } scale ? $"оценка по скала „{scale.Name}“" : "оценка по системната скала";
    }

    /// <summary>"закъсняло с 5 мин.", "закъсняло с 3 ч.", "закъсняло с 2 дни" (rounded up).</summary>
    public static string Late(int seconds)
    {
        var late = TimeSpan.FromSeconds(seconds);
        if (late <= TimeSpan.FromHours(1))
        {
            return $"закъсняло с {(int)Math.Ceiling(late.TotalMinutes)} мин.";
        }

        return late <= TimeSpan.FromDays(1)
            ? $"закъсняло с {(int)Math.Ceiling(late.TotalHours)} ч."
            : $"закъсняло с {(int)Math.Ceiling(late.TotalDays)} дни";
    }

    /// <summary>"7,5 от 10 точки", with the grade when the assignment has one: "7,5 от 10 точки · Много добър 5".</summary>
    public static string Result(Assignment assignment, decimal points)
    {
        var text = $"{QuizPoints.Format(points)} от {Points(assignment.MaxPoints)}";
        return ExamGrading.ForAssignment(assignment) is { } grading
            ? $"{text} · {grading.Describe(grading.Mark(points, assignment.MaxPoints))}"
            : text;
    }

    /// <summary>"1 ученик", "5 ученици".</summary>
    public static string Students(int count) => count == 1 ? "1 ученик" : $"{count} ученици";
}

/// <summary>The students of an assignment for its teacher; the course bar goes on into each work.</summary>
public record StudentWorkModel(Assignment Assignment, IReadOnlyList<StudentWorkRow> Rows, CoursePathBarModel? CoursePath);

/// <summary>The page where a teacher reads and reviews a student's work.</summary>
/// <param name="Points">What the teacher typed, when it was refused; otherwise the saved points.</param>
/// <param name="Comment">The same for the comment.</param>
/// <param name="Error">Why the last save was refused.</param>
public record ReviewPageModel(ReviewView View, string? Points, string? Comment, string? Error = null)
{
    public static ReviewPageModel From(ReviewView view) =>
        new(view, view.Last.Points is { } points ? QuizPoints.Format(points) : null, view.Last.Comment);
}

/// <summary>One handed-in work with its assignment (the points are out of its maximum).</summary>
public record WorkDoneModel(Assignment Assignment, AssignmentSubmission Work);
