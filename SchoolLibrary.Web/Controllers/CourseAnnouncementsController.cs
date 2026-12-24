using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Controllers
{
    // The course's teachers write its announcements. The service checks the rights for the announcement itself;
    // the posted course id only says which course page to go back to.
    [Authorize(Roles = Roles.Teacher)]
    public class CourseAnnouncementsController : Controller
    {
        private readonly ICourseAnnouncementService _announcements;

        public CourseAnnouncementsController(ICourseAnnouncementService announcements)
        {
            _announcements = announcements;
        }

        private ResourceViewer Viewer => ResourceViewer.For(User);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(int courseId, string? text) =>
            Back(await _announcements.AddAsync(courseId, text, Viewer), courseId, "Обявлението е публикувано.");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Update(int id, int courseId, string? text) =>
            Back(await _announcements.UpdateAsync(id, text, Viewer), courseId, "Обявлението е запазено.");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id, int courseId) =>
            Back(await _announcements.DeleteAsync(id, Viewer), courseId, "Обявлението е изтрито.");

        private IActionResult Back(ServiceResult result, int courseId, string success)
        {
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return Forbid();
            }

            TempData[result.Succeeded ? "SuccessMessage" : "ErrorMessage"] = result.Succeeded ? success : result.Message;
            return RedirectToAction("Content", "Courses", new { id = courseId }, "announcements");
        }
    }
}
