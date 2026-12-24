using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // The gradebook of a course, for its teachers and administrators. The right is checked by the service.
    [Authorize]
    public class CourseGradebookController : Controller
    {
        private readonly ICourseGradebookService _gradebook;

        public CourseGradebookController(ICourseGradebookService gradebook)
        {
            _gradebook = gradebook;
        }

        // GET: CourseGradebook/Index/5?show=Exam&group=3
        public async Task<IActionResult> Index(int id, GradebookColumnKind? show = null, int? group = null)
        {
            var result = await _gradebook.GetAsync(id, ResourceViewer.For(User));
            return result.Succeeded ? View(new GradebookPageViewModel(result.Value!, Known(show), group)) : Refusal(result.Error);
        }

        // GET: CourseGradebook/Export/5?show=Exam — what the page shows, as a CSV file for Excel
        public async Task<IActionResult> Export(int id, GradebookColumnKind? show = null, int? group = null)
        {
            var result = await _gradebook.GetAsync(id, ResourceViewer.For(User));
            if (!result.Succeeded)
            {
                return Refusal(result.Error);
            }

            var kind = Known(show);
            var book = result.Value!.ForGroup(group).Only(kind);
            return File(GradebookCsv.Build(book), GradebookCsv.ContentType, GradebookCsv.FileNameFor(book, kind, DateTime.Now));
        }

        private static GradebookColumnKind? Known(GradebookColumnKind? show) =>
            show is { } kind && Enum.IsDefined(kind) ? kind : null;

        private IActionResult Refusal(ServiceError? error) => error == ServiceError.NotFound ? NotFound() : Forbid();
    }
}
