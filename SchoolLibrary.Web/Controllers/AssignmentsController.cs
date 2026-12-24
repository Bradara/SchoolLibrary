using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Extensions;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Quizzes;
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

        // Everything a student may choose at once; a browser with JavaScript sends the files one by one
        private const int MaxWorkRequestBytes = SubmissionFile.MaxPerSubmission * SubmissionFile.MaxSizeBytes + 1024 * 1024;

        private readonly IAssignmentService _assignments;

        public AssignmentsController(IAssignmentService assignments)
        {
            _assignments = assignments;
        }

        private ResourceViewer Viewer => ResourceViewer.For(User);

        // GET: Assignments/Details/5
        public async Task<IActionResult> Details(int id, int? course, int? courseItem,
            [FromServices] ISubmissionService submissions, [FromServices] ICourseService courses, [FromServices] IReviewService? reviews = null,
            [FromServices] ICourseCompletionService? completion = null)
        {
            var result = await _assignments.GetAsync(id, Viewer);
            if (result.Succeeded)
            {
                ViewData[StudentsKey] = reviews == null ? null : (await reviews.GetStudentsAsync(id, Viewer)).Value;
                await SetCoursePathAsync(courses, result.Value!.Assignment, course, courseItem);
                return View(result.Value);
            }

            // In the course but not a teacher: maybe its student
            var own = result.Error == ServiceError.Forbidden ? await submissions.GetAsync(id, Viewer) : null;
            if (own is not { Succeeded: true })
            {
                return NotFound();
            }

            await SetCoursePathAsync(courses, own.Value!.Assignment, course, courseItem, completion);
            return View("Work", own.Value);
        }

        /// <summary>Where the teacher's page finds the students with their work.</summary>
        public const string StudentsKey = "Students";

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

            return Send(result.Value!);
        }

        // ---------- Reviewing ----------

        // GET: Assignments/Review/5?student=… — a student's handed-in work, for the course's teachers and administrators
        [HttpGet]
        public async Task<IActionResult> Review(int id, string? student, int? course, int? courseItem,
            [FromServices] IReviewService reviews, [FromServices] ICourseService courses)
        {
            var view = await reviews.GetAsync(id, student ?? string.Empty, Viewer);
            if (!view.Succeeded)
            {
                return NotFound();
            }

            await SetCoursePathAsync(courses, view.Value!.Assignment, course, courseItem);
            return View(ReviewPageModel.From(view.Value!));
        }

        // POST: Assignments/Review/5 — points or a return. "work" is the work the teacher read; "next" goes on with the
        // next one that waits. When it is refused the page keeps what was typed
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Review(int id, string? student, int work, string? points, string? comment, bool giveBack,
            bool next, int? course, int? courseItem, [FromServices] IReviewService reviews, [FromServices] ICourseService courses)
        {
            student ??= string.Empty;
            var given = NumericAnswer.Parse(points);
            var result = giveBack ? await reviews.ReturnAsync(id, student, work, comment, Viewer)
                : given == null && !string.IsNullOrWhiteSpace(points)
                    ? ServiceResult.Failure(ServiceError.Invalid, "Точките трябва да са число, например 7,5.")
                    : await reviews.GradeAsync(id, student, work, given, comment, Viewer);
            if (Refusal(result) is { } refusal)
            {
                return refusal;
            }

            var view = await reviews.GetAsync(id, student, Viewer);
            if (!view.Succeeded)
            {
                return NotFound();
            }

            if (!result.Succeeded)
            {
                await SetCoursePathAsync(courses, view.Value!.Assignment, course, courseItem);
                return View(new ReviewPageModel(view.Value!, points, comment, result.Message));
            }

            TempData["SuccessMessage"] = giveBack
                ? $"{view.Value!.StudentName}: решението е върнато за поправка."
                : $"{view.Value!.StudentName}: {AssignmentLabels.Result(view.Value.Assignment, view.Value.Last.Points ?? 0)}.";
            return RedirectToAction(nameof(Review),
                new { id, student = next ? view.Value.NextWaitingUserId ?? student : student, course, courseItem });
        }

        // ---------- The student's work ----------
        // The form has one text field ("Content"), the files and several buttons; every button sends the text too, so
        // nothing typed is lost. "seen" is the id of the last handed-in work the page showed (0 for none): a page left
        // open does not quietly start replacing work handed in from another one. The script of the page sends
        // X-Requested-With: fetch and gets JSON or the list of files; without it the page reloads.

        // POST: Assignments/StartWork/5 — change the handed-in work, or correct the returned one
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.WorkFiles)]
        public async Task<IActionResult> StartWork(int id, int? course, int? courseItem, [FromServices] ISubmissionService submissions) =>
            Back(await submissions.StartAsync(id, Viewer), id, course, courseItem, null, WorkFragment);

        // POST: Assignments/DiscardWork/5 — back to what was handed in
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DiscardWork(int id, int? course, int? courseItem, [FromServices] ISubmissionService submissions) =>
            Back(await submissions.DiscardDraftAsync(id, Viewer), id, course, courseItem, "Черновата е изтрита.");

        // POST: Assignments/SaveWork/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.WorkWriting)]
        public async Task<IActionResult> SaveWork(int id, string? content, int? seen, int? course, int? courseItem,
            [FromServices] ISubmissionService submissions)
        {
            ServiceResult result = await StaleAsync(submissions, id, seen);
            if (result.Succeeded)
            {
                result = await submissions.SaveTextAsync(id, content, Viewer);
            }

            if (!IsFetch)
            {
                return Back(result, id, course, courseItem, "Черновата е запазена.", WorkFragment);
            }

            return Refusal(result) ?? (result.Succeeded ? Json(new { saved = true }) : Conflict(new { error = result.Message }));
        }

        // POST: Assignments/AddWorkFiles/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.WorkFiles)]
        [RequestSizeLimit(MaxWorkRequestBytes)]
        public async Task<IActionResult> AddWorkFiles(int id, string? content, List<IFormFile>? files, int? seen, int? course,
            int? courseItem, [FromServices] ISubmissionService submissions, CancellationToken cancellationToken)
        {
            ServiceResult result = await StaleAsync(submissions, id, seen);
            if (result.Succeeded && content != null)
            {
                result = await submissions.SaveTextAsync(id, content, Viewer);
            }

            if (result.Succeeded)
            {
                result = files is { Count: > 0 }
                    ? await UploadAsync(submissions, id, files, cancellationToken)
                    : ServiceResult.Failure(ServiceError.Invalid, "Изберете файл.");
            }

            return await FilesAsync(submissions, result, id, course, courseItem, "Файлът е добавен.");
        }

        // POST: Assignments/RemoveWorkFile/5?fileId=7
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxWorkRequestBytes)]
        public async Task<IActionResult> RemoveWorkFile(int id, int fileId, string? content, int? seen, int? course, int? courseItem,
            [FromServices] ISubmissionService submissions)
        {
            ServiceResult result = await StaleAsync(submissions, id, seen);
            if (result.Succeeded && content != null)
            {
                result = await submissions.SaveTextAsync(id, content, Viewer);
            }

            if (result.Succeeded)
            {
                result = await submissions.RemoveFileAsync(fileId, Viewer);
            }

            return await FilesAsync(submissions, result, id, course, courseItem, "Файлът е премахнат.");
        }

        // POST: Assignments/SubmitWork/5 — files chosen but not uploaded yet are part of the work too
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.WorkFiles)]
        [RequestSizeLimit(MaxWorkRequestBytes)]
        public async Task<IActionResult> SubmitWork(int id, string? content, List<IFormFile>? files, int? seen, int? course,
            int? courseItem, [FromServices] ISubmissionService submissions, CancellationToken cancellationToken)
        {
            ServiceResult result = await StaleAsync(submissions, id, seen);
            if (result.Succeeded && files is { Count: > 0 })
            {
                if (content != null)
                {
                    result = await submissions.SaveTextAsync(id, content, Viewer);
                }

                if (result.Succeeded)
                {
                    result = await UploadAsync(submissions, id, files, cancellationToken);
                }
            }

            if (result.Succeeded)
            {
                result = await submissions.SubmitAsync(id, content, Viewer);
            }

            return Back(result, id, course, courseItem, "Решението е предадено.", result.Succeeded ? null : WorkFragment);
        }

        // POST: Assignments/PreviewWork — the live preview of the text, as the teacher will see it
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.WorkWriting)]
        public IActionResult PreviewWork(string? markdown, [FromServices] IMarkdownRenderer renderer)
        {
            var text = MarkdownDocument.Normalize(markdown);
            return text.Length > AssignmentSubmission.MaxTextLength
                ? BadRequest()
                : Content(renderer.RenderToHtml(text), "text/html; charset=utf-8");
        }

        // GET: Assignments/WorkFile/7 — a file of the student's work, for the student and the course's teachers
        public async Task<IActionResult> WorkFile(int id, [FromServices] ISubmissionService submissions, CancellationToken cancellationToken)
        {
            var result = await submissions.OpenFileAsync(id, Viewer, cancellationToken);
            return result.Succeeded ? Send(result.Value!) : NotFound();
        }

        // ---------- Helpers ----------

        private const string WorkFragment = "work";

        private bool IsFetch => Request.Headers.XRequestedWith == "fetch";

        private async Task<ServiceResult> StaleAsync(ISubmissionService submissions, int id, int? seen)
        {
            if (seen == null)
            {
                return ServiceResult.Success();
            }

            var view = await submissions.GetAsync(id, Viewer);
            if (!view.Succeeded)
            {
                return view;
            }

            return (view.Value!.Last?.Id ?? 0) == seen
                ? ServiceResult.Success()
                : ServiceResult.Failure(ServiceError.Conflict, "Решението вече е предадено от друга страница. Презаредете, за да го видите.");
        }

        private async Task<ServiceResult> UploadAsync(ISubmissionService submissions, int id, List<IFormFile> files, CancellationToken cancellationToken)
        {
            foreach (var file in files)
            {
                await using var stream = file.OpenReadStream();
                var added = await submissions.AddFileAsync(id, new UploadedFile(file.FileName, file.ContentType, file.Length, stream), Viewer, cancellationToken);
                if (!added.Succeeded)
                {
                    return added.Error == ServiceError.Invalid
                        ? ServiceResult.Failure(added.Error, $"{Path.GetFileName(file.FileName)}: {added.Message}")
                        : added;
                }
            }

            return ServiceResult.Success();
        }

        // The page's script gets the list of files as it is now, with the reason when something was refused
        private async Task<IActionResult> FilesAsync(ISubmissionService submissions, ServiceResult result, int id, int? course,
            int? courseItem, string success)
        {
            if (!IsFetch)
            {
                return Back(result, id, course, courseItem, success, WorkFragment);
            }

            if (Refusal(result) is { } refusal)
            {
                return refusal;
            }

            var view = await submissions.GetAsync(id, Viewer);
            if (!view.Succeeded)
            {
                return NotFound();
            }

            ViewData["FilesError"] = result.Message;
            return PartialView("_WorkFiles", view.Value);
        }

        // A file shown in the browser, kept by nobody but the reader
        private FileStreamResult Send(AssignmentDownload file)
        {
            Response.Headers.CacheControl = "private, no-cache";
            Response.Headers.ContentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline")
            {
                FileNameStar = file.FileName
            }.ToString();
            return File(file.Content, file.ContentType, enableRangeProcessing: true);
        }

        // An assignment has one place in one course, so its page has the course bar also when the address does not say
        // it (after creating or editing it, or from a link someone sent)
        private async Task SetCoursePathAsync(ICourseService courses, Assignment assignment, int? course, int? courseItem,
            ICourseCompletionService? completion = null) =>
            ViewData[CoursePathBarModel.ViewDataKey] = await CoursePathBarModel.OpenedAsync(
                await CoursePathBarModel.LoadAsync(courses, course, courseItem, CourseItemKind.Assignment, assignment.Id, Viewer)
                ?? CoursePathBarModel.ForTarget(await courses.GetAsync(assignment.CourseId, Viewer), CourseItemKind.Assignment, assignment.Id),
                completion, Viewer);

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

        private IActionResult Back(ServiceResult result, int id, int? course, int? courseItem, string? success, string? fragment = null)
        {
            if (Refusal(result) is { } refusal)
            {
                return refusal;
            }

            if ((result.Succeeded ? success : result.Message) is { } message)
            {
                TempData[result.Succeeded ? "SuccessMessage" : "ErrorMessage"] = message;
            }

            return RedirectToAction(nameof(Details), null, new { id, course, courseItem }, fragment);
        }
    }
}
