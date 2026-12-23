using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // Assignments of a course. Its teachers make and change them; one address shows the teacher the management page
    // and the student the assignment itself. The services decide who is who. "course" and "courseItem" keep the
    // course bar of the page through the forms.
    [Authorize]
    public class AssignmentsController : Controller
    {
        // A file a little over the limit still gets the service's message instead of a bare error page
        private const int MaxFileRequestBytes = AssignmentFile.MaxSizeBytes + 1024 * 1024;

        private readonly IAssignmentService _assignments;

        public AssignmentsController(IAssignmentService assignments)
        {
            _assignments = assignments;
        }

        private ResourceViewer Viewer => ResourceViewer.For(User);

        // GET: Assignments/Details/5
        public async Task<IActionResult> Details(int id, int? course, int? courseItem,
            [FromServices] ISubmissionService submissions, [FromServices] ICourseService courses)
        {
            var result = await _assignments.GetAsync(id, Viewer);
            if (result.Succeeded)
            {
                await SetCoursePathAsync(courses, id, course, courseItem);
                return View(result.Value);
            }

            // In the course but not a teacher: maybe its student
            var own = result.Error == ServiceError.Forbidden ? await submissions.GetAsync(id, Viewer) : null;
            if (own is not { Succeeded: true })
            {
                return NotFound();
            }

            await SetCoursePathAsync(courses, id, course, courseItem);
            return View("Work", own.Value);
        }

        // GET: Assignments/Create?topic=12
        [HttpGet]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Create(int topic, [FromServices] ICourseService courses, [FromServices] IGradeScaleService scales)
        {
            var vm = new AssignmentFormViewModel { CourseTopicId = topic };
            return await PlaceAsync(vm, courses, scales) ?? View("Form", vm);
        }

        // POST: Assignments/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Create(AssignmentFormViewModel vm, [FromServices] ICourseService courses,
            [FromServices] IGradeScaleService scales)
        {
            if (await PlaceAsync(vm, courses, scales) is { } refusal)
            {
                return refusal;
            }

            if (ModelState.IsValid)
            {
                var result = await _assignments.CreateAsync(vm.CourseTopicId!.Value, vm.ToInput(), Viewer);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = "Заданието е създадено. Ако има PDF към условието, прикачете го тук.";
                    return RedirectToAction(nameof(Details), new { id = result.Value });
                }

                if (Refusal(result) is { } denied)
                {
                    return denied;
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            return View("Form", vm);
        }

        // GET: Assignments/Edit/5
        [HttpGet]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Edit(int id, [FromServices] IGradeScaleService scales)
        {
            var current = await _assignments.GetAsync(id, Viewer);
            if (EditRefusal(current, id) is { } refusal)
            {
                return refusal;
            }

            var vm = AssignmentFormViewModel.From(current.Value!.Assignment);
            await FillAsync(vm, current.Value.Assignment, scales);
            return View("Form", vm);
        }

        // POST: Assignments/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Edit(int id, AssignmentFormViewModel vm, [FromServices] IGradeScaleService scales)
        {
            var current = await _assignments.GetAsync(id, Viewer);
            if (EditRefusal(current, id) is { } refusal)
            {
                return refusal;
            }

            if (ModelState.IsValid)
            {
                var result = await _assignments.UpdateAsync(id, vm.ToInput(), Viewer);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = "Заданието е запазено.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (Refusal(result) is { } denied)
                {
                    return denied;
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            await FillAsync(vm, current.Value!.Assignment, scales);
            return View("Form", vm);
        }

        // POST: Assignments/SetOpen/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> SetOpen(int id, bool open, int? course, int? courseItem) =>
            Back(await _assignments.SetOpenAsync(id, open, Viewer), id, course, courseItem,
                open ? "Заданието е отворено и приема решения." : "Заданието е затворено и не приема решения.");

        // POST: Assignments/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Delete(int id, int? course, int? courseItem)
        {
            var current = await _assignments.GetAsync(id, Viewer);
            var result = await _assignments.DeleteAsync(id, Viewer);
            if (!result.Succeeded)
            {
                return Back(result, id, course, courseItem, string.Empty);
            }

            TempData["SuccessMessage"] = "Заданието е изтрито.";
            return RedirectToAction("Details", "Courses", new { id = current.Value!.Assignment.CourseId });
        }

        // POST: Assignments/AddFile/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        [RequestSizeLimit(MaxFileRequestBytes)]
        public async Task<IActionResult> AddFile(int id, IFormFile? file, int? course, int? courseItem, CancellationToken cancellationToken)
        {
            await using var content = file?.OpenReadStream();
            var upload = file == null ? null : new UploadedFile(file.FileName, file.ContentType, file.Length, content!);
            return Back(await _assignments.AddFileAsync(id, upload, Viewer, cancellationToken), id, course, courseItem, "Файлът е прикачен.");
        }

        // POST: Assignments/RemoveFile/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> RemoveFile(int id, int fileId, int? course, int? courseItem) =>
            Back(await _assignments.RemoveFileAsync(fileId, Viewer), id, course, courseItem, "Файлът е премахнат.");

        // GET: Assignments/File/7 — a PDF of the condition, for whoever may read the assignment
        public async Task<IActionResult> File(int id, CancellationToken cancellationToken)
        {
            var result = await _assignments.OpenFileAsync(id, Viewer, cancellationToken);
            if (!result.Succeeded)
            {
                return NotFound();
            }

            var file = result.Value!;
            Response.Headers.CacheControl = "private, no-cache";
            Response.Headers.ContentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline")
            {
                FileNameStar = file.FileName
            }.ToString();
            return File(file.Content, file.ContentType, enableRangeProcessing: true);
        }

        // ---------- Helpers ----------

        private async Task SetCoursePathAsync(ICourseService courses, int id, int? course, int? courseItem) =>
            ViewData[CoursePathBarModel.ViewDataKey] =
                await CoursePathBarModel.LoadAsync(courses, course, courseItem, CourseItemKind.Assignment, id, Viewer);

        // Where the new assignment goes and the scales it may use; a refusal when the topic is not the teacher's to edit
        private async Task<IActionResult?> PlaceAsync(AssignmentFormViewModel vm, ICourseService courses, IGradeScaleService scales)
        {
            if (vm.CourseTopicId is not int topicId)
            {
                return NotFound();
            }

            var placement = await courses.GetPlacementAsync(topicId, Viewer);
            if (!placement.Succeeded)
            {
                if (Refusal(placement) is { } refusal)
                {
                    return refusal;
                }

                TempData["ErrorMessage"] = placement.Message;
                return RedirectToAction("Index", "Courses");
            }

            vm.Placement = placement.Value;
            vm.Scales = await ScalesAsync(placement.Value!.CourseOwnerId, scales);
            return null;
        }

        private static async Task FillAsync(AssignmentFormViewModel vm, Assignment assignment, IGradeScaleService scales)
        {
            vm.Existing = assignment;
            vm.Scales = await ScalesAsync(assignment.Course.OwnerId, scales);

            // The scale chosen before the course changed hands stays in the list
            if (assignment.GradeScale is { } used && vm.Scales.All(s => s.Scale.Id != used.Id))
            {
                vm.Scales = [.. vm.Scales, new GradeScaleListItem(used, 0)];
            }
        }

        // The course owner's scales. Never asked for without an owner: that would list everybody's
        private static async Task<IReadOnlyList<GradeScaleListItem>> ScalesAsync(string? ownerId, IGradeScaleService scales) =>
            ownerId == null ? [] : await scales.GetForOwnerAsync(ownerId);

        private IActionResult? Refusal(ServiceResult result) => result.Error switch
        {
            ServiceError.NotFound => NotFound(),
            ServiceError.Forbidden => Forbid(),
            _ => null
        };

        private IActionResult? EditRefusal(ServiceResult<AssignmentView> current, int id)
        {
            if (!current.Succeeded)
            {
                return Refusal(current) ?? NotFound();
            }

            if (current.Value!.CanEdit)
            {
                return null;
            }

            if (current.Value.Assignment.Course.ArchivedOn == null)
            {
                return Forbid();
            }

            TempData["ErrorMessage"] = "Курсът е архивиран и не може да се променя.";
            return RedirectToAction(nameof(Details), new { id });
        }

        private IActionResult Back(ServiceResult result, int id, int? course, int? courseItem, string success)
        {
            if (Refusal(result) is { } refusal)
            {
                return refusal;
            }

            TempData[result.Succeeded ? "SuccessMessage" : "ErrorMessage"] = result.Succeeded ? success : result.Message;
            return RedirectToAction(nameof(Details), new { id, course, courseItem });
        }
    }
}
