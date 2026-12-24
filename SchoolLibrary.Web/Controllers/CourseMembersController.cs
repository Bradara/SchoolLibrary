using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // The members of a course: its teachers manage them, an administrator reads the list and gives the course to
    // another teacher. Classmates never see it. Every right is checked by the service.
    [Authorize]
    public class CourseMembersController : Controller
    {
        private readonly ICourseMembershipService _members;

        public CourseMembersController(ICourseMembershipService members)
        {
            _members = members;
        }

        private ResourceViewer Viewer => ResourceViewer.For(User);

        // GET: CourseMembers/Index/5?search=иван&role=Student&page=2
        public async Task<IActionResult> Index(int id, string? search = null, CourseRole role = CourseRole.Student, int page = 1)
        {
            var members = await _members.GetMembersAsync(id, Viewer);
            if (!members.Succeeded)
            {
                return members.Error == ServiceError.NotFound ? NotFound() : Forbid();
            }

            var model = new CourseMembersPageViewModel
            {
                Members = members.Value!,
                Search = search?.Trim(),
                SearchRole = Enum.IsDefined(role) ? role : CourseRole.Student
            };
            if (model.Members.EnrollCode is { } code)
            {
                model.EnrollLink = Url.Action("Enroll", "Courses", new { code }, Request.Scheme);
            }

            if (!string.IsNullOrWhiteSpace(model.Search) && model.CanSearch(model.SearchRole))
            {
                var found = await _members.FindCandidatesAsync(id, model.Search, model.SearchRole, page, Viewer);
                if (found.Succeeded)
                {
                    model.Candidates = found.Value;
                }
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(int id, List<string>? userIds, CourseRole role = CourseRole.Student)
        {
            var result = await _members.AddMembersAsync(id, userIds ?? new(), role, Viewer);
            return Back(result, id, result.Value switch
            {
                0 => "Избраните вече са в курса.",
                1 => "Добавен е 1 участник.",
                var n => $"Добавени са {n} участници."
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Remove(int id, string userId) =>
            Back(await _members.RemoveMemberAsync(id, userId, Viewer), id, "Участникът е премахнат от курса.");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Approve(int id, List<string>? userIds)
        {
            var result = await _members.ApproveAsync(id, userIds ?? new(), Viewer);
            return Back(result, id, result.Value == 1 ? "Одобрен е 1 ученик." : $"Одобрени са {result.Value} ученици.");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetCode(int id, bool enabled)
        {
            var result = await _members.SetCodeAsync(id, enabled, Viewer);
            return Back(result, id, enabled ? "Курсът има нов код. Старият вече не работи." : "Записването с код е изключено.");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetRequireApproval(int id, bool requireApproval) =>
            Back(await _members.SetRequireApprovalAsync(id, requireApproval, Viewer), id,
                requireApproval ? "Записаните с код ще чакат одобрение." : "Записаните с код влизат веднага.");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Transfer(int id, string userId)
        {
            var result = await _members.TransferAsync(id, userId, Viewer);
            return Back(result, id, "Курсът е прехвърлен. Предишният собственик остава учител в курса.");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddGroup(int id, string? name, [FromServices] ICourseGroupService groups) =>
            Back(await groups.AddAsync(id, name, Viewer), id, "Групата е създадена. Изберете учениците ѝ от списъка.", "groups");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RenameGroup(int id, int groupId, string? name, [FromServices] ICourseGroupService groups) =>
            Back(await groups.RenameAsync(groupId, name, Viewer), id, "Името на групата е сменено.", "groups");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteGroup(int id, int groupId, [FromServices] ICourseGroupService groups) =>
            Back(await groups.DeleteAsync(groupId, Viewer), id, "Групата е изтрита. Учениците ѝ остават в курса.", "groups");

        // groups[user id] = group id, or empty for none
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetGroups(int id, [Bind(Prefix = "groups")] Dictionary<string, int?>? chosen, [FromServices] ICourseGroupService groups)
        {
            var result = ModelState.IsValid
                ? await groups.SetStudentsAsync(id, chosen ?? new(), Viewer)
                : ServiceResult<int>.Failure(ServiceError.Invalid, "Изберете група от курса.");
            return Back(result, id, result.Value switch
            {
                0 => "Няма промени в групите.",
                1 => "Групата на 1 ученик е сменена.",
                var n => $"Групите на {n} ученици са сменени."
            }, "students");
        }

        private IActionResult Back(ServiceResult result, int id, string success, string? fragment = null)
        {
            if (result.Error == ServiceError.NotFound && result.Message == CourseService.CourseNotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return Forbid();
            }

            TempData[result.Succeeded ? "SuccessMessage" : "ErrorMessage"] = result.Succeeded ? success : result.Message;
            return RedirectToAction(nameof(Index), null, new { id }, fragment);
        }
    }
}
