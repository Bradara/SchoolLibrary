using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.ViewModels
{
    /// <summary>The gradebook page: the whole gradebook for the counts, and the part that is shown.</summary>
    public class GradebookPageViewModel
    {
        public GradebookPageViewModel(CourseGradebook all, GradebookColumnKind? show, int? group = null)
        {
            All = all;
            Show = show;
            Group = all.KnownGroup(group);
            OfGroup = all.ForGroup(Group);
            Shown = OfGroup.Only(show);
        }

        public CourseGradebook All { get; }

        /// <summary>The chosen group with both kinds of columns: for the counts.</summary>
        public CourseGradebook OfGroup { get; }

        public CourseGradebook Shown { get; }

        /// <summary>The id of the chosen group, <see cref="CourseGradebook.NoGroup"/>, or null for everybody.</summary>
        public int? Group { get; }

        public GradebookColumnKind? Show { get; }

        public int CountOf(GradebookColumnKind? kind) =>
            kind == null ? OfGroup.Columns.Count : OfGroup.Columns.Count(c => c.Kind == kind);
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
                var result = Cell.State != GradebookState.Graded ? GradebookText.State(Cell.State)
                    : (Cell.Mark is { } mark ? $"оценка {Column.Grading!.Format(mark)}, " : null) + GradebookLabels.Points(Cell) + " точки";
                return $"{Row.StudentName}, {Column.Title}: {result}{(Cell.IsLate ? ", закъсняло" : null)}";
            }
        }
    }

    /// <summary>Texts and looks of the gradebook that only the page needs.</summary>
    public static class GradebookLabels
    {
        /// <summary>The points of a graded cell: "7,5 / 10".</summary>
        public static string Points(GradebookCell cell) =>
            $"{QuizPoints.Format(cell.Points ?? 0)} / {QuizPoints.Format(cell.MaxPoints ?? 0)}";

        public static string StateClass(GradebookState state) => state switch
        {
            GradebookState.Waiting => "text-bg-warning",
            GradebookState.Missing => "text-bg-danger",
            _ => "text-bg-light border"
        };
    }
}
