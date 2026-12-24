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

        // GET: CourseGradebook/Index/5?show=Exam
        public async Task<IActionResult> Index(int id, GradebookColumnKind? show = null)
        {
            var result = await _gradebook.GetAsync(id, ResourceViewer.For(User));
            if (!result.Succeeded)
            {
                return result.Error == ServiceError.NotFound ? NotFound() : Forbid();
            }

            return View(new GradebookPageViewModel(result.Value!, show is { } kind && Enum.IsDefined(kind) ? kind : null));
        }
    }
}
