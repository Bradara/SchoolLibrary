using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.ViewModels
{
    /// <summary>The gradebook page: the whole gradebook for the counts, and the part that is shown.</summary>
    public class GradebookPageViewModel
    {
        public GradebookPageViewModel(CourseGradebook all, GradebookColumnKind? show)
        {
            All = all;
            Show = show;
            Shown = all.Only(show);
        }

        public CourseGradebook All { get; }

        public CourseGradebook Shown { get; }

        public GradebookColumnKind? Show { get; }

        public int CountOf(GradebookColumnKind? kind) =>
            kind == null ? All.Columns.Count : All.Columns.Count(c => c.Kind == kind);
    }

    /// <summary>A cell of the gradebook with the student and the column it belongs to.</summary>
    public record GradebookCellModel(GradebookColumn Column, GradebookCell Cell, GradebookRow Row)
    {
        /// <summary>The student's work: the assignment's review, the exam attempt, or its live view while it is being taken.</summary>
        public string? Link(IUrlHelper url) => Column.Kind == GradebookColumnKind.Assignment
            ? url.Action("Review", "Assignments", new { id = Column.Id, student = Row.UserId })
            : url.Action(Cell.State == GradebookState.InProgress ? "Live" : "Attempt", "Exams", new { id = Cell.WorkId });

        /// <summary>The whole cell in words, as the link shows only a mark or a state.</summary>
        public string AriaLabel
        {
            get
            {
                var result = Cell.State != GradebookState.Graded ? GradebookLabels.State(Cell.State)
                    : (Cell.Mark is { } mark ? $"оценка {Column.Grading!.Format(mark)}, " : null) + GradebookLabels.Points(Cell) + " точки";
                return $"{Row.StudentName}, {Column.Title}: {result}{(Cell.IsLate ? ", закъсняло" : null)}";
            }
        }
    }

    /// <summary>Texts of the gradebook.</summary>
    public static class GradebookLabels
    {
        /// <summary>An average mark, always with two decimals and a comma: "4,50".</summary>
        public static string Average(decimal average) =>
            average.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');

        /// <summary>The points of a graded cell: "7,5 / 10".</summary>
        public static string Points(GradebookCell cell) =>
            $"{QuizPoints.Format(cell.Points ?? 0)} / {QuizPoints.Format(cell.MaxPoints ?? 0)}";

        /// <summary>The state of a cell without points; null when there is nothing to say.</summary>
        public static string? State(GradebookState state) => state switch
        {
            GradebookState.InProgress => "решава",
            GradebookState.Waiting => "за проверка",
            GradebookState.Checking => "програмите се проверяват",
            GradebookState.Returned => "върнато",
            GradebookState.Missing => "липсва",
            _ => null
        };

        public static string StateClass(GradebookState state) => state switch
        {
            GradebookState.Waiting => "text-bg-warning",
            GradebookState.Missing => "text-bg-danger",
            _ => "text-bg-light border"
        };
    }
}
