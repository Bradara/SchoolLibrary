using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Categories;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.GradeLevels;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // Teachers manage their own question bank (sections and the questions in them); an administrator sees everyone's.
    [Authorize(Roles = Roles.TeacherOrAdministrator)]
    public class SectionsController : Controller
    {
        /// <summary>
        /// The largest import request: Moodle XML carries its pictures as base64 (a third larger than the
        /// files), so a few pictures already pass the old 2 MB.
        /// </summary>
        public const int MaxImportMegabytes = 20;

        private const long MaxImportBytes = MaxImportMegabytes * 1024L * 1024L;

        /// <summary>Cards on one page: 12 fill rows of 4, 3, 2 and 1 columns, like the catalog.</summary>
        public const int PageSize = 12;

        private readonly ISectionService _sections;
        private readonly IQuestionBankService _questions;
        private readonly ICategoryService _categories;
        private readonly IGradeLevelService _gradeLevels;

        public SectionsController(ISectionService sections, IQuestionBankService questions,
            ICategoryService categories, IGradeLevelService gradeLevels)
        {
            _sections = sections;
            _questions = questions;
            _categories = categories;
            _gradeLevels = gradeLevels;
        }

        private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        private bool IsAdministrator => User.IsInRole(Roles.Administrator);

        // GET: Sections — the sections the teacher owns (an administrator sees all), as cards with the subject
        // tiles, the grade chips and a search
        public async Task<IActionResult> Index(string? search = null, int? categoryId = null, int? gradeLevelId = null, int page = 1)
        {
            var ownerId = IsAdministrator ? null : CurrentUserId;
            var query = new SectionQuery(SectionService.NormalizeSearch(search) == null ? null : search!.Trim(), categoryId, gradeLevelId);
            var filter = query.ToFilter();

            return View(new SectionIndexViewModel
            {
                Sections = await _sections.GetManagedAsync(ownerId, page, PageSize, filter),
                Query = query,
                Subjects = await _sections.GetSubjectFacetsAsync(ownerId, filter),
                GradeLevels = await _gradeLevels.GetAllAsync(),
                Categories = await _categories.GetOptionsAsync(),
                ShowOwner = IsAdministrator
            });
        }

        // GET: Sections/Questions?search=дроби&categoryId=2&type=Matching — the questions of all sections
        public async Task<IActionResult> Questions([FromServices] IQuizCompositionService bank, BankQuery query, int page = 1)
        {
            var ownerId = IsAdministrator ? null : CurrentUserId;
            var offer = await bank.SearchBankAsync(ownerId, query.ToFilter(), page);

            // The picker offers every section, whatever the filters are; the administrator's is grouped by teacher
            var sections = await _sections.GetAllForOwnerAsync(ownerId);
            var paths = SectionPaths.Build(sections).ToDictionary(s => s.Id);
            var targets = sections
                .GroupBy(s => s.OwnerId)
                .Select(g => new BankTargetGroup(g.First().Owner?.FullName ?? "Изтрит профил",
                    paths.Values.Where(p => g.Any(s => s.Id == p.Id)).ToList()))
                .OrderBy(g => g.Owner)
                .ToList();

            return View(new BankQuestionsViewModel
            {
                Targets = targets,
                ShowOwners = IsAdministrator,
                Query = query with { SectionId = offer.SectionId },
                Offer = offer,
                Subjects = await _sections.GetSubjectFacetsAsync(ownerId),
                GradeLevels = await _gradeLevels.GetAllAsync()
            });
        }

        // GET: Sections/Details/5 — a section with its questions
        public async Task<IActionResult> Details(int id)
        {
            var section = await _sections.GetByIdAsync(id);
            if (section == null)
            {
                return NotFound();
            }

            if (!SectionPermissions.CanManage(section, CurrentUserId, IsAdministrator))
            {
                return Forbid();
            }

            return View(await BuildManageAsync(section));
        }

        // GET: Sections/Create (optionally a subsection, with ?parentId=5)
        public async Task<IActionResult> Create(int? parentId)
        {
            var vm = new SectionFormViewModel { ParentId = parentId };
            await FillChoicesAsync(vm);
            if (parentId != null)
            {
                var parent = await _sections.GetByIdAsync(parentId.Value);
                if (parent == null)
                {
                    return NotFound();
                }

                if (!SectionPermissions.CanManage(parent, CurrentUserId, IsAdministrator))
                {
                    return Forbid();
                }

                vm.ParentName = parent.Name;
            }

            return View(vm);
        }

        // POST: Sections/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(SectionFormViewModel vm)
        {
            // When creating a subsection, the current user must be able to manage the parent
            if (vm.ParentId != null)
            {
                var parent = await _sections.GetByIdAsync(vm.ParentId.Value);
                if (parent == null)
                {
                    return NotFound();
                }

                if (!SectionPermissions.CanManage(parent, CurrentUserId, IsAdministrator))
                {
                    return Forbid();
                }

                vm.ParentName = parent.Name;
            }

            if (!ModelState.IsValid)
            {
                await FillChoicesAsync(vm);
                return View(vm);
            }

            var result = await _sections.CreateAsync(ToInput(vm), CurrentUserId, vm.ParentId);
            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message!);
                await FillChoicesAsync(vm);
                return View(vm);
            }

            TempData["SuccessMessage"] = $"Разделът „{result.Value!.Name}“ е създаден.";
            return RedirectToAction(nameof(Details), new { id = result.Value.Id });
        }

        // GET: Sections/Edit/5
        public async Task<IActionResult> Edit(int id)
        {
            var section = await _sections.GetByIdAsync(id);
            if (section == null)
            {
                return NotFound();
            }

            if (!SectionPermissions.CanManage(section, CurrentUserId, IsAdministrator))
            {
                return Forbid();
            }

            ViewBag.ParentChoices = SectionPaths.Build(await _sections.GetParentCandidatesAsync(id, section.OwnerId));
            var vm = new SectionFormViewModel
            {
                Name = section.Name,
                Description = section.Description,
                ParentId = section.ParentId,
                SelectedCategoryIds = section.Categories.Select(c => c.Id).ToList(),
                SelectedGradeLevelIds = section.GradeLevels.Select(g => g.Id).ToList()
            };
            await FillChoicesAsync(vm);
            return View(vm);
        }

        // POST: Sections/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, SectionFormViewModel vm)
        {
            if (!ModelState.IsValid)
            {
                await PopulateParentChoicesAsync(id);
                await FillChoicesAsync(vm);
                return View(vm);
            }

            var result = await _sections.UpdateAsync(id, ToInput(vm), CurrentUserId, IsAdministrator, vm.ParentId);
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
                ModelState.AddModelError(string.Empty, result.Message!);
                await PopulateParentChoicesAsync(id);
                await FillChoicesAsync(vm);
                return View(vm);
            }

            TempData["SuccessMessage"] = "Промените са записани.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // The subjects and grades count only for a top-level section; a subsection posts none and takes its root's
        private static SectionInput ToInput(SectionFormViewModel vm)
            => new(vm.Name, vm.Description, vm.SelectedCategoryIds, vm.SelectedGradeLevelIds);

        private async Task FillChoicesAsync(SectionFormViewModel vm)
        {
            vm.AllCategories = await _categories.GetOptionsAsync();
            vm.AllGradeLevels = await _gradeLevels.GetAllAsync();
        }

        private async Task PopulateParentChoicesAsync(int sectionId)
        {
            var section = await _sections.GetByIdAsync(sectionId);
            ViewBag.ParentChoices = section == null
                ? new List<SectionOption>()
                : SectionPaths.Build(await _sections.GetParentCandidatesAsync(sectionId, section.OwnerId));
        }

        // POST: Sections/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _sections.DeleteAsync(id, CurrentUserId, IsAdministrator);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return Forbid();
            }

            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = $"Разделът „{result.Value!.Name}“ е изтрит.";
                return RedirectToAction(nameof(Index));
            }

            TempData["ErrorMessage"] = result.Message;
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Sections/AddQuestion/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddQuestion(int id, QuestionFormViewModel vm)
        {
            var result = await _questions.CreateAsync(id, vm.ToInput(), CurrentUserId, IsAdministrator);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return Forbid();
            }

            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = "Въпросът е добавен.";
                return RedirectToAction(nameof(Details), new { id });
            }

            // Invalid: re-render the section page with the typed-in question kept
            var section = await _sections.GetByIdAsync(id);
            if (section == null)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, result.Message!);
            return View(nameof(Details), await BuildManageAsync(section, vm));
        }

        // GET: Sections/EditQuestion/5?questionId=9
        public async Task<IActionResult> EditQuestion(int id, int questionId, string? returnUrl = null)
        {
            var question = await _questions.GetQuestionAsync(questionId);
            if (question?.Section == null)
            {
                return NotFound();
            }

            if (!SectionPermissions.CanManage(question.Section, CurrentUserId, IsAdministrator))
            {
                return Forbid();
            }

            ViewBag.SectionId = question.SectionId;
            ViewBag.QuestionId = questionId;
            ViewBag.AnsweredAttempts = await _questions.CountAnsweredAttemptsAsync(questionId);
            ViewBag.ImagesPanel = QuestionImagesPanelModel.For(question);
            ViewBag.ReturnUrl = LocalOrNull(returnUrl);
            return View(QuestionFormViewModel.FromQuestion(question));
        }

        // POST: Sections/EditQuestion/5?questionId=9
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditQuestion(int id, int questionId, QuestionFormViewModel vm, string? returnUrl = null)
        {
            var result = await _questions.UpdateAsync(questionId, vm.ToInput(), CurrentUserId, IsAdministrator);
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
                ModelState.AddModelError(string.Empty, result.Message!);
                ViewBag.SectionId = id;
                ViewBag.QuestionId = questionId;
                ViewBag.ReturnUrl = LocalOrNull(returnUrl);
                ViewBag.AnsweredAttempts = await _questions.CountAnsweredAttemptsAsync(questionId);
                if (await _questions.GetQuestionAsync(questionId) is { } current)
                {
                    ViewBag.ImagesPanel = QuestionImagesPanelModel.For(current);
                }

                return View(vm);
            }

            TempData["SuccessMessage"] = "Въпросът е променен.";
            return BackTo(returnUrl, id);
        }

        // To the page the form was on, or to the section
        private IActionResult BackTo(string? returnUrl, int id)
            => LocalOrNull(returnUrl) is { } back ? LocalRedirect(back) : RedirectToAction(nameof(Details), new { id });

        // Only an address on this site, never one given by a crafted link (open redirect)
        private string? LocalOrNull(string? url)
            => !string.IsNullOrEmpty(url) && Url.IsLocalUrl(url) ? url : null;

        // GET: Sections/Export/5 — the section and its subsections as a Moodle XML file
        public async Task<IActionResult> Export(int id, [FromServices] IQuestionExportService export)
        {
            var result = await export.ExportSectionAsync(id, CurrentUserId, IsAdministrator);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return Forbid();
            }

            var file = result.Value!;
            return File(System.Text.Encoding.UTF8.GetBytes(file.Content), "application/xml", file.FileName);
        }

        // POST: Sections/Import/5 — bulk-load questions from pasted text or an uploaded file (Aiken .txt or Moodle .xml)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxImportBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxImportBytes, ValueLengthLimit = (int)MaxImportBytes)]
        public async Task<IActionResult> Import(int id, string? importText, IFormFile? importFile = null)
        {
            // An uploaded file wins over the textarea when present
            var text = importText ?? string.Empty;
            if (importFile is { Length: > 0 })
            {
                using var reader = new StreamReader(importFile.OpenReadStream());
                text = await reader.ReadToEndAsync();
            }

            var result = await _questions.ImportAsync(id, text, CurrentUserId, IsAdministrator);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return Forbid();
            }

            var summary = result.Value!;
            TempData["SuccessMessage"] = $"Импортирани въпроси: {summary.Added}.";
            if (summary.Errors.Count > 0)
            {
                TempData["ErrorMessage"] = "Пропуснати: " + string.Join(" · ", summary.Errors.Take(10))
                    + (summary.Errors.Count > 10 ? " …" : string.Empty);
            }

            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Sections/DeleteQuestion
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteQuestion(int id, int questionId)
        {
            var result = await _questions.DeleteAsync(questionId, CurrentUserId, IsAdministrator);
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
                return RedirectToAction(nameof(Details), new { id });
            }

            TempData["SuccessMessage"] = "Въпросът е изтрит.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Sections/DeleteQuestions/5 — bulk-delete the checked questions
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteQuestions(int id, int[] questionIds, string? returnUrl = null)
        {
            if (questionIds is not { Length: > 0 })
            {
                TempData["ErrorMessage"] = "Изберете поне един въпрос.";
                return BackTo(returnUrl, id);
            }

            var summary = (await _questions.DeleteQuestionsAsync(questionIds, CurrentUserId, IsAdministrator)).Value!;
            TempData["SuccessMessage"] = $"Изтрити въпроси: {summary.Deleted}.";
            if (summary.KeptSolved > 0)
            {
                TempData["ErrorMessage"] = $"Не са изтрити {summary.KeptSolved}, защото вече са решавани в тест (резултатите на учениците се запазват).";
            }

            return BackTo(returnUrl, id);
        }

        // POST: Sections/MoveQuestions/5 — bulk-move the checked questions into another section
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MoveQuestions(int id, int[] questionIds, int targetSectionId, string? returnUrl = null)
        {
            if (questionIds is not { Length: > 0 })
            {
                TempData["ErrorMessage"] = "Изберете поне един въпрос.";
                return BackTo(returnUrl, id);
            }

            var result = await _questions.MoveQuestionsAsync(questionIds, targetSectionId, CurrentUserId, IsAdministrator);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return Forbid();
            }

            TempData["SuccessMessage"] = $"Преместени въпроси: {result.Value}.";
            var left = questionIds.Distinct().Count() - result.Value;
            if (left > 0)
            {
                TempData["ErrorMessage"] = $"Не са преместени {left}: вече са в избрания раздел или не са във вашата банка.";
            }

            return BackTo(returnUrl, id);
        }

        // Loads a section's subsections, ancestors (for the breadcrumb) and questions for the manage page
        private async Task<SectionManageViewModel> BuildManageAsync(Data.Models.Section section, QuestionFormViewModel? newQuestion = null)
        {
            var siblings = await _sections.GetAllForOwnerAsync(section.OwnerId);
            return new()
            {
                Section = section,
                Subsections = await _sections.GetChildrenAsync(section.Id),
                Ancestors = await _sections.GetAncestorsAsync(section.Id),
                Questions = await _questions.GetBySectionAsync(section.Id),
                TargetSections = SectionPaths.Build(siblings).Where(s => s.Id != section.Id).ToList(),
                NewQuestion = newQuestion ?? new QuestionFormViewModel()
            };
        }
    }
}
