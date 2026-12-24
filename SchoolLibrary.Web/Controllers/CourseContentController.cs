using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // The course's teachers edit its topics and items. The rights are checked by the service for the topic or the
    // item itself; the posted course id only says which course page to go back to.
    // Only teacher accounts can be teachers of a course; an administrator sees courses but does not edit them.
    [Authorize(Roles = Roles.Teacher)]
    public class CourseContentController : Controller
    {
        private readonly ICourseService _courses;

        public CourseContentController(ICourseService courses)
        {
            _courses = courses;
        }

        private ResourceViewer Viewer => ResourceViewer.For(User);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddTopic(int courseId, string? title, string? summary)
        {
            var result = await _courses.AddTopicAsync(courseId, new CourseTopicInput(title ?? string.Empty, summary), Viewer);
            return Back(result, courseId, result.Succeeded ? $"topic-{result.Value}" : "new-topic", "Темата е добавена.");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateTopic(int id, int courseId, string? title, string? summary) =>
            Back(await _courses.UpdateTopicAsync(id, new CourseTopicInput(title ?? string.Empty, summary), Viewer), courseId, null, "Темата е запазена.", id);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MoveTopic(int id, int courseId, int direction) =>
            Back(await _courses.MoveTopicAsync(id, direction, Viewer), courseId, $"topic-{id}");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetTopicHidden(int id, int courseId, bool hidden, int? topicPage = null) =>
            Back(await _courses.SetTopicHiddenAsync(id, hidden, Viewer), courseId, topicPage == null ? $"topic-{id}" : null,
                hidden ? "Темата е скрита от учениците." : "Темата се вижда от учениците.", topicPage);

        // The time is as the teacher typed it, in the server's local time
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetTopicVisibleFrom(int id, int courseId, DateTime? visibleFrom, bool showLocked = false) =>
            visibleFrom is { } from
                ? Back(await _courses.SetTopicVisibleFromAsync(id, from, Viewer, showLocked), courseId, null, ShownFromMessage("Темата", from), id)
                : Back(NoTime, courseId, null, null, id);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteTopic(int id, int courseId) =>
            Back(await _courses.DeleteTopicAsync(id, Viewer), courseId, null, "Темата е изтрита.");

        // GET: CourseContent/Pick/12?courseId=5&source=Quizzes — the picker for one topic, by tabs
        public async Task<IActionResult> Pick(int id, int courseId, CourseItemSource source = CourseItemSource.Lessons,
            string? search = null, bool sameSubject = false, int page = 1)
        {
            var course = await _courses.GetAsync(courseId, Viewer);
            var topic = course?.Topics.FirstOrDefault(t => t.Id == id);
            if (course == null || topic == null)
            {
                return NotFound();
            }

            if (!Enum.IsDefined(source))
            {
                source = CourseItemSource.Lessons;
            }

            search = search?.Trim();
            var candidates = await _courses.GetCandidatesAsync(id, source, search, sameSubject, page, Viewer);
            if (!candidates.Succeeded)
            {
                return candidates.Error == ServiceError.NotFound ? NotFound() : Back(candidates, courseId, null, null, id);
            }

            return View(new CoursePickViewModel
            {
                Course = course,
                Topic = topic,
                Source = source,
                Search = search,
                SameSubject = sameSubject,
                Candidates = candidates.Value!
            });
        }

        // POST: CourseContent/Add — the ticked items ("r:12", "q:5", "e:3") at the end of the topic
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(int topicId, int courseId, List<string>? targets)
        {
            var parsed = (targets ?? new()).Select(CourseTargetValue.Parse).ToList();
            if (parsed.Count == 0 || parsed.Any(t => t == null))
            {
                TempData["ErrorMessage"] = "Изберете какво да добавите.";
                return RedirectToAction(nameof(Pick), new { id = topicId, courseId });
            }

            var result = await _courses.AddItemsAsync(topicId, parsed!, Viewer);
            if (!result.Succeeded)
            {
                return Back(result, courseId, null, null, topicId);
            }

            TempData["SuccessMessage"] = result.Value switch
            {
                0 => "Избраното вече е в темата.",
                1 => "Добавен е 1 елемент.",
                var n => $"Добавени са {n} елемента."
            };
            return RedirectToAction("EditTopic", "Courses", new { id = topicId, courseId }, "items");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MoveItem(int id, int courseId, int direction, int? topicPage = null) =>
            Back(await _courses.MoveItemAsync(id, direction, Viewer), courseId, $"item-{id}", null, topicPage);

        // Stays on the topic the item leaves, so the next one can be moved as well
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MoveItemToTopic(int id, int courseId, int topicId, int? topicPage = null) =>
            Back(await _courses.MoveItemToTopicAsync(id, topicId, Viewer), courseId, "items", "Елементът е преместен.", topicPage);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetItemHidden(int id, int courseId, bool hidden, int? topicPage = null) =>
            Back(await _courses.SetItemHiddenAsync(id, hidden, Viewer), courseId, $"item-{id}", null, topicPage);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetItemVisibleFrom(int id, int courseId, DateTime? visibleFrom, int? topicPage = null) =>
            visibleFrom is { } from
                ? Back(await _courses.SetItemVisibleFromAsync(id, from, Viewer), courseId, $"item-{id}", ShownFromMessage("Елементът", from), topicPage)
                : Back(NoTime, courseId, $"item-{id}", null, topicPage);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetItemNote(int id, int courseId, string? note, int? topicPage = null) =>
            Back(await _courses.SetItemNoteAsync(id, note, Viewer), courseId, $"item-{id}", "Указанието е запазено.", topicPage);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveItem(int id, int courseId, int? topicPage = null) =>
            Back(await _courses.RemoveItemAsync(id, Viewer), courseId, "items", "Елементът е премахнат от темата.", topicPage);

        // No ticked group: for everybody. A value that is not a number is refused, not taken as "for everybody"
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetTopicGroups(int id, int courseId, List<int>? groupIds, [FromServices] ICourseGroupService groups) =>
            Back(ModelState.IsValid ? await groups.SetTopicGroupsAsync(id, groupIds ?? new(), Viewer) : WrongGroup, courseId, null,
                groupIds is { Count: > 0 } ? "Темата е само за избраните групи." : "Темата е за всички.", id);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetItemGroups(int id, int courseId, List<int>? groupIds, [FromServices] ICourseGroupService groups, int? topicPage = null) =>
            Back(ModelState.IsValid ? await groups.SetItemGroupsAsync(id, groupIds ?? new(), Viewer) : WrongGroup, courseId, $"item-{id}",
                groupIds is { Count: > 0 } ? "Елементът е само за избраните групи." : "Елементът е за всички, които виждат темата.", topicPage);

        private static ServiceResult WrongGroup => ServiceResult.Failure(ServiceError.Invalid, "Изберете група от курса.");

        private static ServiceResult NoTime => ServiceResult.Failure(ServiceError.Invalid, "Изберете дата и час.");

        private static string ShownFromMessage(string what, DateTime from) =>
            CourseVisibility.Upcoming(from.ToUniversalTime()) is { } upcoming
                ? $"{what} ще се покаже на учениците на {AssignmentLabels.Time(upcoming)}."
                : $"Избраният час вече е минал, затова {what.ToLowerInvariant()} се показва веднага.";

        // Back to the page the form was on, at the changed place, with the outcome as a message: the editing page of the
        // topic topicPage, or without one the list of topics. Not found stays not found
        private IActionResult Back(ServiceResult result, int courseId, string? fragment, string? success = null, int? topicPage = null)
        {
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return Forbid();
            }

            if (!result.Succeeded)
            {
                TempData["ErrorMessage"] = result.Message;
            }
            else if (success != null)
            {
                TempData["SuccessMessage"] = success;
            }

            return topicPage is { } topic
                ? RedirectToAction("EditTopic", "Courses", new { id = topic, courseId }, fragment)
                : RedirectToAction("Content", "Courses", new { id = courseId }, fragment);
        }
    }
}
