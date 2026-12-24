using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolLibrary.Extensions;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Services.Assignments;
using SchoolLibrary.Services.Categories;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.GradeLevels;
using SchoolLibrary.Services.Licenses;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // The course list is open to everyone: a guest sees the public courses, a signed-in user also their own and the
    // open ones. What each one sees is decided in the services (CourseRights), never here.
    [Authorize]
    public class CoursesController : Controller
    {
        private readonly ICourseCatalogService _catalog;
        private readonly ICourseService _courses;
        private readonly ICategoryService _categories;
        private readonly IGradeLevelService _gradeLevels;

        public CoursesController(ICourseCatalogService catalog, ICourseService courses,
            ICategoryService categories, IGradeLevelService gradeLevels)
        {
            _catalog = catalog;
            _courses = courses;
            _categories = categories;
            _gradeLevels = gradeLevels;
        }

        private ResourceViewer Viewer => ResourceViewer.For(User);

        [AllowAnonymous]
        // GET: Courses?scope=Mine&search=…&categoryId=2&gradeLevelId=5&sort=Title&page=2
        public async Task<IActionResult> Index(CourseScope? scope = null, string? search = null, int? categoryId = null,
            int? gradeLevelId = null, CourseSort sort = CourseSort.Newest, int page = 1)
        {
            var viewer = Viewer;
            var signedIn = viewer.UserId != null;
            var query = new CourseQuery(null,
                CourseCatalogService.NormalizeSearch(search) == null ? null : search!.Trim(),
                categoryId, gradeLevelId, Enum.IsDefined(sort) ? sort : CourseSort.Newest);
            var counts = await _catalog.GetScopeCountsAsync(query.ToFilter(CourseScope.Shared), viewer);

            var shown = ResolveScope(scope, viewer, counts);
            query = query with { Scope = shown };
            var filter = query.ToFilter(shown, page);

            var tabs = new List<CourseScopeTab>();
            if (signedIn)
            {
                tabs.Add(new CourseScopeTab(CourseScope.Mine, CourseLabels.Scope(CourseScope.Mine), counts.Mine));
            }

            tabs.Add(new CourseScopeTab(CourseScope.Shared, CourseLabels.Scope(CourseScope.Shared), counts.Shared));
            if (viewer.IsAdministrator)
            {
                tabs.Add(new CourseScopeTab(CourseScope.All, CourseLabels.Scope(CourseScope.All), counts.All));
            }

            if (signedIn && (counts.Archive > 0 || shown == CourseScope.Archive))
            {
                tabs.Add(new CourseScopeTab(CourseScope.Archive, CourseLabels.Scope(CourseScope.Archive), counts.Archive));
            }

            return View(new CourseIndexViewModel
            {
                Courses = await _catalog.SearchAsync(filter, viewer),
                Query = query,
                Tabs = tabs,
                Subjects = await _catalog.GetSubjectFacetsAsync(filter, viewer),
                GradeLevels = await _gradeLevels.GetAllAsync(),
                Categories = await _categories.GetOptionsAsync(),
                CanCreate = User.IsInRole(Roles.Teacher),
                IsSignedIn = signedIn
            });
        }

        /// <summary>
        /// The scope to show: the asked one if the viewer may have it; otherwise their own courses when they have
        /// any, else the open ones. A guest has only the open (public) ones, and only an administrator "All".
        /// </summary>
        public static CourseScope ResolveScope(CourseScope? requested, ResourceViewer viewer, CourseScopeCounts counts)
        {
            var signedIn = viewer.UserId != null;
            var allowed = requested switch
            {
                CourseScope.Mine or CourseScope.Archive => signedIn,
                CourseScope.All => viewer.IsAdministrator,
                CourseScope.Shared => true,
                _ => false
            };
            if (allowed)
            {
                return requested!.Value;
            }

            return signedIn && counts.Mine > 0 ? CourseScope.Mine : CourseScope.Shared;
        }

        // GET: Courses/Details/5 — the course as the viewer sees it; a course they may not see is "not found".
        // ?preview=true shows its teachers the course as a student sees it.
        [AllowAnonymous]
        public async Task<IActionResult> Details(int id, bool preview = false, int? group = null, [FromServices] IPracticeService? practice = null,
            [FromServices] ICourseAnnouncementService? announcements = null, [FromServices] ISubmissionService? submissions = null, [FromServices] IReviewService? reviews = null,
            [FromServices] ICourseCompletionService? completion = null)
        {
            var course = await _courses.GetAsync(id, Viewer, preview ? new CoursePreview(group) : null);
            if (course == null)
            {
                return NotFound();
            }

            await LoadStatesAsync(course, course.Topics.SelectMany(t => t.Items).ToList(), practice, submissions, reviews);
            ViewData[CompletionKey] = completion == null ? null : await completion.GetAsync(course, Viewer.UserId);
            if (announcements != null)
            {
                ViewData[AnnouncementsKey] = await announcements.GetForAsync(course);
            }

            return View(course);
        }

        // GET: Courses/Content/5 — where the course's teachers arrange the topics. Whoever only reads the course (also its
        // teachers while it is archived) goes to the course page
        public async Task<IActionResult> Content(int id, [FromServices] IReviewService? reviews = null)
        {
            var course = await _courses.GetAsync(id, Viewer);
            if (course == null)
            {
                return NotFound();
            }

            if (!course.CanEditContent)
            {
                return RedirectToAction(nameof(Details), new { id });
            }

            await LoadStatesAsync(course, course.Topics.SelectMany(t => t.Items).ToList(), null, null, reviews);
            return View(course);
        }

        // GET: Courses/EditTopic/12?courseId=5 — where the course's teachers edit one topic and its items
        public async Task<IActionResult> EditTopic(int id, int courseId, [FromServices] ICourseAnnouncementService? announcements = null,
            [FromServices] IReviewService? reviews = null)
        {
            var course = await _courses.GetAsync(courseId, Viewer);
            var index = course?.Topics.ToList().FindIndex(t => t.Id == id) ?? -1;
            if (course == null || index < 0)
            {
                return NotFound();
            }

            if (!course.CanEditContent)
            {
                return RedirectToAction(nameof(Topic), new { id, courseId });
            }

            var topic = course.Topics[index];
            await LoadStatesAsync(course, topic.Items, null, null, reviews);
            return View(new CourseTopicModel(course, topic, index,
                Announcements: topic.IsAnnouncements && announcements != null ? await announcements.GetForAsync(course) : null,
                WaitingWork: ViewData[WaitingWorkKey] as IReadOnlyDictionary<int, int>));
        }

        // GET: Courses/Topic/12?courseId=5 — one topic with its items as cards. The same rights and the same preview as
        // the course page; a topic the viewer does not see is "not found".
        [AllowAnonymous]
        public async Task<IActionResult> Topic(int id, int courseId, bool preview = false, int? group = null, [FromServices] IPracticeService? practice = null,
            [FromServices] ICourseAnnouncementService? announcements = null, [FromServices] ISubmissionService? submissions = null, [FromServices] IReviewService? reviews = null,
            [FromServices] ICourseCompletionService? completion = null)
        {
            var course = await _courses.GetAsync(courseId, Viewer, preview ? new CoursePreview(group) : null);
            if (course == null)
            {
                return NotFound();
            }

            // The course page says why the content is closed and how to join
            if (!course.ContentVisible)
            {
                return RedirectToAction(nameof(Details), new { id = courseId });
            }

            var index = course.Topics.ToList().FindIndex(t => t.Id == id);
            if (index < 0)
            {
                return NotFound();
            }

            var topic = course.Topics[index];
            await LoadStatesAsync(course, topic.Items, practice, submissions, reviews);
            return View(new CourseTopicModel(course, topic, index,
                ViewData[PracticeProgressKey] as IReadOnlyDictionary<int, PracticeProgress>,
                topic.IsAnnouncements && announcements != null ? await announcements.GetForAsync(course) : null,
                ViewData[SubmissionStatesKey] as IReadOnlyDictionary<int, SubmissionState>,
                ViewData[WaitingWorkKey] as IReadOnlyDictionary<int, int>,
                ReadOnly: true,
                Completion: completion == null ? null : await completion.GetAsync(course, Viewer.UserId)));
        }

        // What the badges of the items say: the student's progress and works, or the works waiting for the teacher
        private async Task LoadStatesAsync(CourseView course, IReadOnlyList<CourseItemView> items,
            IPracticeService? practice, ISubmissionService? submissions, IReviewService? reviews)
        {
            // A signed-in student sees how far they got with each practice (their runs are kept in the profile); the
            // course's teachers do not need theirs. A visitor's progress is in their browser (sl-course-progress.js)
            if (practice != null && Viewer.UserId is { } userId && !course.SeesHidden)
            {
                var quizIds = items
                    .Where(i => i.Kind == CourseItemKind.Quiz && i.IsAvailable)
                    .Select(i => i.TargetId)
                    .ToList();
                ViewData[PracticeProgressKey] = await practice.GetProgressAsync(userId, quizIds);
            }

            var assignmentIds = items
                .Where(i => i.Kind == CourseItemKind.Assignment)
                .Select(i => i.TargetId)
                .ToList();
            if (submissions != null && course.Role == CourseViewerRole.Student && Viewer.UserId is { } studentId)
            {
                ViewData[SubmissionStatesKey] = await submissions.GetStatesAsync(studentId, assignmentIds);
            }

            if (reviews != null && CourseRights.SeesHidden(course.Role))
            {
                ViewData[WaitingWorkKey] = await reviews.GetWaitingAsync(assignmentIds);
            }
        }

        /// <summary>Where the course page finds the announcements for its first topic.</summary>
        public const string AnnouncementsKey = "CourseAnnouncements";

        /// <summary>Where the course page finds what the student has done in the course.</summary>
        public const string CompletionKey = "CourseCompletion";

        /// <summary>Where the course page finds the student's practice progress (quiz id → progress).</summary>
        public const string PracticeProgressKey = "PracticeProgress";

        /// <summary>Where the course page finds the student's state in its assignments (assignment id → state).</summary>
        public const string SubmissionStatesKey = "SubmissionStates";

        /// <summary>Where the course page finds how many works wait for the teacher (assignment id → count).</summary>
        public const string WaitingWorkKey = "WaitingWork";

        // GET: Courses/Create — only teachers create courses (an administrator sees them all but does not create)
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Create([FromServices] ILicenseService licenses)
        {
            var model = new CourseFormViewModel();
            await FillChoicesAsync(model, licenses);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Create([FromServices] ILicenseService licenses, CourseFormViewModel model)
        {
            if (ModelState.IsValid)
            {
                var result = await _courses.CreateAsync(model.ToInput(), Viewer);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = "Курсът е създаден. Добавете теми и съдържание.";
                    return RedirectToAction(nameof(Content), new { id = result.Value });
                }

                if (result.Error == ServiceError.Forbidden)
                {
                    return Forbid();
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            await FillChoicesAsync(model, licenses);
            return View(model);
        }

        // GET: Courses/Edit/5 — the settings: only the owner, while the course is not archived
        public async Task<IActionResult> Edit(int id, [FromServices] ILicenseService licenses)
        {
            var settings = await _courses.GetSettingsAsync(id, Viewer);
            if (!settings.Succeeded)
            {
                return Refused(settings, id);
            }

            var input = settings.Value!;
            var model = new CourseFormViewModel
            {
                Title = input.Title,
                Description = input.Description,
                Access = input.Access,
                LicenseId = input.LicenseId,
                SelectedCategoryIds = input.CategoryIds?.ToList() ?? new(),
                SelectedGradeLevelIds = input.GradeLevelIds?.ToList() ?? new()
            };
            await FillChoicesAsync(model, licenses);
            ViewData["CourseId"] = id;
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [FromServices] ILicenseService licenses, CourseFormViewModel model)
        {
            if (ModelState.IsValid)
            {
                var result = await _courses.UpdateAsync(id, model.ToInput(), Viewer);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = "Настройките са запазени.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (result.Error is ServiceError.NotFound or ServiceError.Forbidden or ServiceError.Conflict)
                {
                    return Refused(result, id);
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            await FillChoicesAsync(model, licenses);
            ViewData["CourseId"] = id;
            return View(model);
        }

        // POST: Courses/Archive/5 — archive (read-only) or restore: the owner or an administrator
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Archive(int id, bool archived)
        {
            var result = await _courses.SetArchivedAsync(id, archived, Viewer);
            return Done(result, id, archived ? "Курсът е архивиран." : "Курсът е възстановен от архива.");
        }

        // POST: Courses/Hide/5 — an administrator hides the course from everyone but its teachers
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Administrator)]
        public async Task<IActionResult> Hide(int id, bool hidden)
        {
            var result = await _courses.SetHiddenByAdminAsync(id, hidden, Viewer);
            return Done(result, id, hidden ? "Курсът е скрит." : "Курсът отново се вижда.");
        }

        // GET: Courses/Delete/5 — the confirmation
        public async Task<IActionResult> Delete(int id)
        {
            var course = await _courses.GetAsync(id, Viewer);
            if (course == null)
            {
                return NotFound();
            }

            if (!course.CanManage)
            {
                return Forbid();
            }

            var own = await _courses.GetOwnContentAsync(id, Viewer);
            if (!own.Succeeded)
            {
                return Refused(own, id);
            }

            return View(new CourseDeleteViewModel(course, own.Value!));
        }

        [HttpPost, ActionName(nameof(Delete))]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var result = await _courses.DeleteAsync(id, Viewer);
            if (!result.Succeeded)
            {
                return Refused(result, id);
            }

            TempData["SuccessMessage"] = "Курсът е изтрит.";
            return RedirectToAction(nameof(Index));
        }

        // GET: Courses/Copy/5 — what the copy will have and what will be left out, before the teacher confirms
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> Copy(int id, [FromServices] ICourseCopyService copies, CancellationToken cancellationToken)
        {
            var preview = await copies.PreviewAsync(id, Viewer, cancellationToken);
            return preview.Succeeded ? View(preview.Value) : CopyRefused(preview, id);
        }

        // POST: Courses/Copy/5 — makes the copy; with "archive" the old course is archived after that
        [HttpPost, ActionName(nameof(Copy))]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.Teacher)]
        [EnableRateLimiting(RateLimits.CourseCopy)]
        public async Task<IActionResult> CopyConfirmed(int id, [FromServices] ICourseCopyService copies, bool archive = false,
            CancellationToken cancellationToken = default)
        {
            var result = await copies.CopyAsync(id, Viewer, cancellationToken);
            if (!result.Succeeded)
            {
                return CopyRefused(result, id);
            }

            var message = CourseCopyLabels.Done(result.Value!);
            if (archive)
            {
                // The copy is there already, so a refusal here is only told
                var archived = await _courses.SetArchivedAsync(id, true, Viewer);
                if (archived.Succeeded)
                {
                    message += " Старият курс е архивиран.";
                }
                else
                {
                    TempData["ErrorMessage"] = "Старият курс не е архивиран: " + archived.Message;
                }
            }

            TempData["SuccessMessage"] = message;
            return RedirectToAction(nameof(Details), new { id = result.Value!.CourseId });
        }

        // The teacher sees the course, so the reason (its license, for example) is told on its page
        private IActionResult CopyRefused(ServiceResult result, int id) =>
            result.Error == ServiceError.NotFound ? NotFound() : Message(result.Message!, id);

        // POST: Courses/Join/5 — a signed-in visitor joins an open or public course
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Join([FromServices] ICourseMembershipService members, int id)
        {
            var result = await members.JoinAsync(id, Viewer);
            if (!result.Succeeded)
            {
                return Refused(result, id);
            }

            TempData["SuccessMessage"] = result.Value!.IsPending ? "Заявката е изпратена на учителя." : "Записахте се в курса.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Courses/Leave/5 — a member leaves (the owner cannot)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Leave([FromServices] ICourseMembershipService members, int id)
        {
            var result = await members.LeaveAsync(id, Viewer);
            if (!result.Succeeded)
            {
                return Refused(result, id);
            }

            TempData["SuccessMessage"] = "Напуснахте курса.";
            return RedirectToAction(nameof(Index));
        }

        // GET: Courses/Enroll?code=ABCD2345 — the code from the teacher (also as a link)
        public IActionResult Enroll(string? code = null) => View(new CourseEnrollViewModel { Code = code });

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.CourseCode)]
        public async Task<IActionResult> Enroll([FromServices] ICourseMembershipService members, CourseEnrollViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var result = await members.JoinByCodeAsync(model.Code, Viewer);
            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message!);
                return View(model);
            }

            TempData["SuccessMessage"] = result.Value!.IsPending
                ? "Заявката е изпратена. Ще видите съдържанието, след като учителят ви одобри."
                : "Записахте се в курса.";
            return RedirectToAction(nameof(Details), new { id = result.Value.CourseId });
        }

        /// <summary>Not found and forbidden as such; a conflict or a wrong value as a message on the course page.</summary>
        private IActionResult Refused(ServiceResult result, int id) => result.Error switch
        {
            ServiceError.NotFound => NotFound(),
            ServiceError.Forbidden => Forbid(),
            _ => Message(result.Message!, id)
        };

        private IActionResult Message(string error, int id)
        {
            TempData["ErrorMessage"] = error;
            return RedirectToAction(nameof(Details), new { id });
        }

        private IActionResult Done(ServiceResult result, int id, string success)
        {
            if (!result.Succeeded)
            {
                return Refused(result, id);
            }

            TempData["SuccessMessage"] = success;
            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task FillChoicesAsync(CourseFormViewModel model, ILicenseService licenses)
        {
            model.AllCategories = await _categories.GetOptionsAsync();
            model.AllGradeLevels = await _gradeLevels.GetAllAsync();
            model.Licenses = await licenses.GetOptionsAsync();
        }
    }
}
