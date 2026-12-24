using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Services.Courses;

namespace SchoolLibrary.ViewModels
{
    /// <summary>Texts and addresses of the student's own page in a course.</summary>
    public static class CourseProgressLabels
    {
        /// <summary>The exam or assignment, with the course bar while it is in the course for the student.</summary>
        public static string? Link(IUrlHelper url, int courseId, CourseProgressWork work)
        {
            var course = work.ItemId == null ? (int?)null : courseId;
            return work.Column.Kind == GradebookColumnKind.Exam
                ? url.Action("CourseExam", "Quizzes", new { id = work.Column.Id, course, courseItem = work.ItemId })
                : url.Action("Details", "Assignments", new { id = work.Column.Id, course, courseItem = work.ItemId });
        }

        /// <summary>Where the student is, in their own words; null for work with points.</summary>
        public static string? State(CourseProgressWork work) => work.Cell.State switch
        {
            GradebookState.Graded => null,
            GradebookState.InProgress => "започнат",
            GradebookState.Waiting => work.AwaitsRelease ? "предаден, резултатът още не е обявен" : "предадено, чака проверка",
            GradebookState.Checking => "предаден, програмите се проверяват",
            GradebookState.Returned => "върнато за поправка",
            GradebookState.Missing => work.HasDraft ? "започнато, но непредадено" : IsExam(work) ? "пропуснат" : "непредадено",
            _ => work.HasDraft ? "започнато" : IsExam(work) ? "не е решаван" : "не е започнато"
        };

        public static string StateClass(CourseProgressWork work) => work.Cell.State switch
        {
            GradebookState.Missing => "text-bg-danger",
            GradebookState.Returned or GradebookState.InProgress => "text-bg-warning",
            _ => "text-bg-light border"
        };

        /// <summary>What there is to do and until when, for the list of things still to be done.</summary>
        public static string ToDo(CourseProgressWork work, DateTime now)
        {
            if (IsExam(work))
            {
                return work.Cell.State == GradebookState.InProgress ? "започнат, може да продължи" : "отворен за решаване";
            }

            if (work.Cell.State == GradebookState.Returned)
            {
                return "върнато за поправка";
            }

            var due = work.Column.DueOn is not { } deadline ? "без краен срок"
                : deadline < now ? $"срокът мина на {AssignmentLabels.Time(deadline)}, приема се със закъснение"
                : $"до {AssignmentLabels.Time(deadline)}";
            return work.HasDraft ? "започнато · " + due : due;
        }

        private static bool IsExam(CourseProgressWork work) => work.Column.Kind == GradebookColumnKind.Exam;
    }
}
