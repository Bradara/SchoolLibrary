using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Services.Quizzes;
using System.Security.Claims;

namespace SchoolLibrary.Controllers
{
    // "Моите упражнения": what a signed-in user has practised. Everyone sees only their own runs;
    // solving and starting over stay in QuizzesController.
    [Authorize]
    public class PracticesController : Controller
    {
        private readonly IPracticeService _practice;

        public PracticesController(IPracticeService practice)
        {
            _practice = practice;
        }

        private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

        // GET: Practices
        public async Task<IActionResult> Index(int page = 1)
            => View(await _practice.GetOwnAsync(CurrentUserId, page));

        // GET: Practices/Details/7 — an archived run; the current one opens where it is solved
        public async Task<IActionResult> Details(int id)
        {
            var result = await _practice.GetRunAsync(id, CurrentUserId);
            if (!result.Succeeded)
            {
                return NotFound();
            }

            var run = result.Value!;
            return run.ArchivedOn == null
                ? RedirectToAction(nameof(QuizzesController.Solve), "Quizzes", new { id = run.Quiz.Id })
                : View(run);
        }
    }
}
