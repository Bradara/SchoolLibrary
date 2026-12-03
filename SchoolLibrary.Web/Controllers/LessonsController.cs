using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // The steps of a lesson: the teacher who may edit the lesson adds free resources, uploaded materials,
    // their practice quizzes and class exams, orders them and writes a short instruction for each.
    // The rights are checked in the service.
    [Authorize(Roles = Roles.TeacherOrAdministrator)]
    public class LessonsController : Controller
    {
        public const int MaxSearchLength = 100;

        private readonly ILessonService _lessons;

        public LessonsController(ILessonService lessons)
        {
            _lessons = lessons;
        }

        // GET: Lessons/Steps/5?source=Quizzes&search=дроби&same=true&page=2
        [HttpGet]
        public async Task<IActionResult> Steps(int id, LessonCandidateSource source = LessonCandidateSource.Free,
            string? search = null, bool same = true, int page = 1)
        {
            if (!Enum.IsDefined(source))
            {
                source = LessonCandidateSource.Free;
            }

            if (search?.Length > MaxSearchLength)
            {
                search = search[..MaxSearchLength];
            }

            var viewer = ResourceViewer.For(User);
            var path = await _lessons.GetPathAsync(id, viewer);
            if (path == null)
            {
                return NotFound();
            }

            if (!path.CanEdit)
            {
                return Forbid();
            }

            var candidates = await _lessons.GetCandidatesAsync(id, viewer, source, search, same, page);
            if (!candidates.Succeeded)
            {
                return ToError(candidates);
            }

            return View(new LessonStepsViewModel
            {
                Path = path,
                Source = source,
                Search = search,
                SameSubject = same,
                Candidates = candidates.Value!
            });
        }

        // POST: Lessons/Add/5 (items = "r:12", "q:5", "e:3")
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(int id, string[]? items, LessonCandidateSource source = LessonCandidateSource.Free,
            string? search = null, bool same = true, int page = 1)
        {
            var targets = LessonTargetValue.Parse(items);
            var result = await _lessons.AddAsync(id, ResourceViewer.For(User), targets);
            // A missing lesson shows as 404 on the steps page; a missing item as a message there
            if (result.Error is ServiceError.Forbidden)
            {
                return Forbid();
            }

            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = result.Value switch
                {
                    0 => "Избраното вече е в урока.",
                    1 => "Добавена е 1 стъпка.",
                    var n => $"Добавени са {n} стъпки."
                };
            }
            else
            {
                TempData["ErrorMessage"] = result.Message;
            }

            return RedirectToAction(nameof(Steps), new { id, source, search, same, page });
        }

        // POST: Lessons/Move/12?lessonId=5&direction=-1
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Move(int itemId, int lessonId, int direction)
            => AfterChange(await _lessons.MoveAsync(itemId, ResourceViewer.For(User), direction), lessonId, itemId);

        // POST: Lessons/Remove/12?lessonId=5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Remove(int itemId, int lessonId)
            => AfterChange(await _lessons.RemoveAsync(itemId, ResourceViewer.For(User)), lessonId, null, "Стъпката е премахната.");

        // POST: Lessons/SetNote/12?lessonId=5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetNote(int itemId, int lessonId, string? note)
            => AfterChange(await _lessons.SetNoteAsync(itemId, ResourceViewer.For(User), note), lessonId, itemId, "Указанието е запазено.");

        // Back to the lesson's steps (to the changed one); the lesson id only picks the page to show
        private IActionResult AfterChange(ServiceResult result, int lessonId, int? itemId, string? success = null)
        {
            switch (result.Error)
            {
                case ServiceError.NotFound:
                    return NotFound();
                case ServiceError.Forbidden:
                    return Forbid();
                case ServiceError.None:
                    if (success != null)
                    {
                        TempData["SuccessMessage"] = success;
                    }
                    break;
                default:
                    TempData["ErrorMessage"] = result.Message;
                    break;
            }

            return RedirectToAction(nameof(Steps), null, new { id = lessonId }, itemId == null ? "steps" : "step-" + itemId);
        }

        private IActionResult ToError(ServiceResult result) =>
            result.Error == ServiceError.Forbidden ? Forbid() : NotFound();
    }
}
