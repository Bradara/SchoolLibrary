using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.GradeLevels;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // Adds questions from the bank to a quiz: several ticked ones at once, or a random draw from a topic.
    // The teacher stays on the page, with the same filters, until the quiz is ready.
    [Authorize(Roles = Roles.TeacherOrAdministrator)]
    public class QuizBankController : Controller
    {
        private readonly IQuizService _quizzes;
        private readonly IQuizItemService _items;
        private readonly IQuizCompositionService _composition;
        private readonly ISectionService _sections;
        private readonly IGradeLevelService _gradeLevels;

        public QuizBankController(IQuizService quizzes, IQuizItemService items, IQuizCompositionService composition,
            ISectionService sections, IGradeLevelService gradeLevels)
        {
            _quizzes = quizzes;
            _items = items;
            _composition = composition;
            _sections = sections;
            _gradeLevels = gradeLevels;
        }

        private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        private bool IsAdministrator => User.IsInRole(Roles.Administrator);

        // GET: QuizBank/Pick/5?categoryId=2&gradeLevelId=1&sectionId=7&type=Matching&search=дроби&page=2
        [HttpGet]
        public async Task<IActionResult> Pick(int id, BankQuery query, int page = 1)
        {
            var quiz = await _quizzes.GetByIdAsync(id);
            if (quiz == null)
            {
                return NotFound();
            }

            if (!QuizPermissions.CanManage(quiz, CurrentUserId, IsAdministrator))
            {
                return Forbid();
            }

            var offer = await _composition.GetOfferAsync(quiz, query.ToFilter(), page);
            return View(new BankPickViewModel
            {
                Quiz = quiz,
                Composition = await _composition.GetCompositionAsync(id),
                Query = query with { SectionId = offer.SectionId },
                Offer = offer,
                Subjects = await _sections.GetSubjectFacetsAsync(quiz.OwnerId),
                GradeLevels = await _gradeLevels.GetAllAsync()
            });
        }

        // POST: QuizBank/Add/5 (questionIds = the ticked questions)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(int id, int[]? questionIds, BankQuery query, int page = 1)
        {
            var result = await _items.AddQuestionsAsync(id, questionIds ?? [], CurrentUserId, IsAdministrator);
            return Back(id, result, query, page, result.Value switch
            {
                0 => "Избраните въпроси вече са в теста.",
                1 => "Добавен е 1 въпрос.",
                var count => $"Добавени са {count} въпроса."
            });
        }

        // POST: QuizBank/AddRandom/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddRandom(int id, int drawSectionId, int pickCount, BankQuery query, int page = 1)
        {
            var result = await _items.AddRandomSectionAsync(id, drawSectionId, pickCount, CurrentUserId, IsAdministrator);
            return Back(id, result, query, page, pickCount == 1
                ? "Добавен е 1 случаен въпрос."
                : $"Добавени са {pickCount} случайни въпроса.");
        }

        private IActionResult Back(int id, ServiceResult result, BankQuery query, int page, string success)
        {
            switch (result.Error)
            {
                case ServiceError.NotFound:
                    return NotFound();
                case ServiceError.Forbidden:
                    return Forbid();
                case ServiceError.None:
                    TempData["SuccessMessage"] = success;
                    break;
                default:
                    TempData["ErrorMessage"] = result.Message;
                    break;
            }

            var values = new RouteValueDictionary(query.ToRouteValues(page)) { ["id"] = id };
            return RedirectToAction(nameof(Pick), values);
        }
    }
}
