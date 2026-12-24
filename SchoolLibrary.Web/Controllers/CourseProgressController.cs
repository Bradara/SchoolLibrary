using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Controllers
{
    // A student's own work in a course. There is no student in the address: the page is always of the signed-in user.
    [Authorize]
    public class CourseProgressController : Controller
    {
        private readonly ICourseProgressService _progress;

        public CourseProgressController(ICourseProgressService progress)
        {
            _progress = progress;
        }

        // GET: CourseProgress/Index/5
        public async Task<IActionResult> Index(int id)
        {
            var result = await _progress.GetAsync(id, ResourceViewer.For(User));
            if (!result.Succeeded)
            {
                return result.Error == ServiceError.NotFound ? NotFound() : Forbid();
            }

            return View(result.Value);
        }

        // POST: CourseProgress/SetDone/5 — the student takes off or puts back the mark of a material of the course
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetDone(int id, int item, bool done, [FromServices] ICourseCompletionService completion,
            [FromServices] ICourseService courses)
        {
            var result = await completion.SetDoneAsync(id, item, done, ResourceViewer.For(User));
            if (!result.Succeeded)
            {
                return result.Error == ServiceError.NotFound ? NotFound() : Forbid();
            }

            var course = await courses.GetAsync(id, ResourceViewer.For(User));
            var target = course?.Topics.SelectMany(t => t.Items).FirstOrDefault(i => i.Id == item);
            return target == null
                ? RedirectToAction("Details", "Courses", new { id })
                : RedirectToAction("Details", "Resources", new { id = target.TargetId, course = id, courseItem = item });
        }
    }
}
