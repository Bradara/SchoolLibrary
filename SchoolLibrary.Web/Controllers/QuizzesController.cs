using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Extensions;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Exams;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Quizzes;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.ViewModels;

namespace SchoolLibrary.Controllers
{
    // Practice quizzes and exams are open to everyone, including visitors who are not signed in.
    // The exam endpoints create and grade an attempt anonymously by design (students are not
    // registered); every write still checks the anti-forgery token. A signed-in student's practice is kept in
    // their profile (IPracticeService), and those endpoints reach only the student's own runs.
    [AllowAnonymous]
    public class QuizzesController : Controller
    {
        private readonly IQuizService _quizzes;

        public QuizzesController(IQuizService quizzes)
        {
            _quizzes = quizzes;
        }

        // GET: Quizzes — the list of published practice quizzes
        public async Task<IActionResult> Index(int page = 1)
        {
            var result = await _quizzes.GetPublishedPracticeAsync(page);
            return View(result);
        }

        // GET: Quizzes/Image/{fileId} — a picture in a question text. The id is the random guid of the stored
        // file, known only to someone shown the question; a file never changes, so the browser may keep it.
        [HttpGet]
        public async Task<IActionResult> Image(string id, [FromServices] IQuestionImageService images, CancellationToken cancellationToken)
        {
            if (!Guid.TryParseExact(id, "N", out var fileId))
            {
                return NotFound();
            }

            var image = await images.OpenAsync(fileId, cancellationToken);
            if (image == null)
            {
                return NotFound();
            }

            Response.Headers.CacheControl = "private, max-age=86400";
            return File(image.Content, image.ContentType);
        }

        // GET: Quizzes/Solve/5?lesson=3 — the questions to answer (with the lesson's path when opened from a lesson).
        // A signed-in student goes on with the run in their profile (or sees its result once submitted). For a
        // visitor the browser keeps the draw, so coming back shows the same questions until the practice is
        // started over.
        public async Task<IActionResult> Solve(int id, int? lesson = null, [FromServices] ILessonService? lessons = null,
            [FromServices] IPracticeService? practice = null,
            int? course = null, int? courseItem = null, [FromServices] ICourseService? courses = null,
            [FromServices] ICourseCompletionService? completion = null)
        {
            // When the quiz is a lesson step within a course, the course item is the lesson (Resource), not the quiz
            if (lesson is int lessonForCourse && course != null)
                await SetCoursePathAsync(CourseItemKind.Resource, lessonForCourse, course, courseItem, courses, completion);
            else
                await SetCoursePathAsync(CourseItemKind.Quiz, id, course, courseItem, courses, completion);
            if (practice != null && CurrentUserId is { } userId)
            {
                var run = await practice.GetOrStartAsync(id, userId);
                if (!run.Succeeded)
                {
                    return NotFound();
                }

                await SetLessonPathAsync(id, lesson, lessons, course, courseItem);
                ViewData["PracticeRun"] = run.Value;
                return run.Value!.Result is { } finished
                    ? View("Result", finished)
                    : View(new PracticeSet(run.Value.Quiz, run.Value.Questions));
            }

            var seed = PracticeSeedCookie.Read(Request, id) ?? Random.Shared.Next();
            var result = await _quizzes.GetPracticeSetAsync(id, seed, ResourceViewer.For(User));
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            // Written on every visit, so the draw lasts as long as the answers kept in the browser
            PracticeSeedCookie.Remember(HttpContext, id, seed);

            await SetLessonPathAsync(id, lesson, lessons, course, courseItem);
            return View(result.Value);
        }

        // POST: Quizzes/Solve/5 — grade the answers and show the result
        // Answers arrive as answers[questionId] = optionId (one pick), multi[questionId] = optionId, repeated
        // (ticked options), text[questionId] (typed answers), match[questionId][itemOptionId] = answer text
        // (matching) and code[questionId] (programs, run on the sandbox server in the
        // language codeLanguage[questionId]); questionIds carries the shown
        // set (for random draws).
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.CodeRun)]
        public async Task<IActionResult> Solve(int id, [FromForm] List<int>? questionIds, [FromForm] Dictionary<int, int?>? answers,
            [FromForm] Dictionary<int, List<int>>? multi = null, [FromForm] Dictionary<int, string?>? text = null,
            [FromForm] Dictionary<int, Dictionary<int, string?>>? match = null,
            [FromForm] Dictionary<int, string?>? code = null, [FromForm] Dictionary<int, int>? wrongChecks = null,
            [FromForm] Dictionary<int, string?>? codeLanguage = null,
            [FromForm] int? lesson = null, [FromServices] ILessonService? lessons = null,
            [FromForm] int? session = null, [FromServices] IPracticeService? practice = null,
            [FromForm] int? course = null, [FromForm] int? courseItem = null, [FromServices] ICourseService? courses = null)
        {
            var submitted = SubmittedAnswer.FromForm(answers, multi, text, match, code, codeLanguage);
            if (practice != null && session is int sessionId && CurrentUserId is { } userId)
            {
                // Graded on the questions stored with the run; the page with the result is the run itself
                var stored = await practice.SubmitAsync(sessionId, userId, submitted, wrongChecks);
                if (stored.Error == ServiceError.NotFound)
                {
                    return NotFound();
                }

                if (!stored.Succeeded)
                {
                    TempData["ErrorMessage"] = stored.Message;
                }

                return RedirectToAction(nameof(Solve), new { id, lesson, course, courseItem });
            }

            var result = await _quizzes.GradePracticeAsync(id, questionIds ?? new List<int>(), submitted, wrongChecks, ResourceViewer.For(User));
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            await SetLessonPathAsync(id, lesson, lessons, course, courseItem);
            if (lesson is int lessonForCourse && course != null)
                await SetCoursePathAsync(CourseItemKind.Resource, lessonForCourse, course, courseItem, courses);
            else
                await SetCoursePathAsync(CourseItemKind.Quiz, id, course, courseItem, courses);
            return View("Result", result.Value);
        }

        // POST: Quizzes/SavePractice?session=7 — a signed-in student's answers, saved as they go (fetch). The reply
        // tells the page when the run was submitted or started over on another page.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxDraftBytes)]
        public async Task<IActionResult> SavePractice(int session, [FromServices] IPracticeService practice,
            [FromForm] Dictionary<int, int?>? answers = null,
            [FromForm] Dictionary<int, List<int>>? multi = null, [FromForm] Dictionary<int, string?>? text = null,
            [FromForm] Dictionary<int, Dictionary<int, string?>>? match = null,
            [FromForm] Dictionary<int, string?>? code = null, [FromForm] Dictionary<int, int>? wrongChecks = null,
            [FromForm] Dictionary<int, string?>? codeLanguage = null)
        {
            if (CurrentUserId is not { } userId)
            {
                return NotFound();
            }

            var result = await practice.SaveAsync(session, userId,
                SubmittedAnswer.FromForm(answers, multi, text, match, code, codeLanguage), wrongChecks);
            return result.Succeeded
                ? Json(new { state = result.Value.ToString().ToLowerInvariant() })
                : NotFound();
        }

        // POST: Quizzes/Restart/5 — start the practice over with a new draw of questions. A signed-in student's
        // run goes to their archive; hardOnly gives them only the questions that are hard for them.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Restart(int id, [FromForm] int? lesson = null, [FromForm] bool hardOnly = false,
            [FromServices] IPracticeService? practice = null, [FromForm] int? course = null, [FromForm] int? courseItem = null)
        {
            if (practice != null && CurrentUserId is { } userId)
            {
                var result = await practice.RestartAsync(id, userId, hardOnly ? PracticeKind.HardOnly : PracticeKind.Full);
                if (result.Error == ServiceError.NotFound)
                {
                    return NotFound();
                }

                if (!result.Succeeded)
                {
                    TempData["ErrorMessage"] = result.Message;
                }
            }
            else
            {
                PracticeSeedCookie.Remember(HttpContext, id, Random.Shared.Next());
            }

            return RedirectToAction(nameof(Solve), new { id, lesson, course, courseItem });
        }

        // Null for a visitor who is not signed in
        private string? CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

        // The course bar for a page opened from a course, only if the item really is in the course for this viewer
        private async Task SetCoursePathAsync(CourseItemKind kind, int targetId, int? courseId, int? courseItemId, ICourseService? courses,
            ICourseCompletionService? completion = null)
        {
            var viewer = ResourceViewer.For(User);
            ViewData[CoursePathBarModel.ViewDataKey] = await CoursePathBarModel.OpenedAsync(
                await CoursePathBarModel.LoadAsync(courses, courseId, courseItemId, kind, targetId, viewer), completion, viewer);
        }

        // The lesson's path bar for a practice quiz opened from a lesson, only if the quiz is a step of it
        private async Task SetLessonPathAsync(int quizId, int? lessonId, ILessonService? lessons,
            int? courseId = null, int? courseItemId = null)
        {
            if (lessons != null && lessonId is int id && id > 0)
            {
                ViewData["LessonPath"] = LessonPathBarModel.ForStep(
                    await lessons.GetPathAsync(id, ResourceViewer.For(User)), LessonStepKind.Quiz, quizId, courseId, courseItemId);
            }
        }

        // The lesson's path bar on the exam entry pages, only if the class exam is a step of that lesson
        private async Task<bool> SetExamLessonPathAsync(int? lessonId, int? examId, ILessonService? lessons,
            int? courseId = null, int? courseItemId = null)
        {
            if (lessons == null || lessonId is not int id || id <= 0 || examId is not int exam)
            {
                return false;
            }

            var bar = LessonPathBarModel.ForStep(
                await lessons.GetPathAsync(id, ResourceViewer.For(User)), LessonStepKind.Exam, exam, courseId, courseItemId);
            ViewData["LessonPath"] = bar;
            return bar != null;
        }

        // The second step keeps the path only while the code typed is the one of the lesson's exam
        // (another code leads to another exam, which is not a stop of this lesson)
        private async Task KeepExamLessonPathAsync(ExamEntryViewModel entry, int? lessonId, int? examId, ILessonService? lessons,
            int? courseId = null, int? courseItemId = null)
        {
            if (examId == null || entry.Exam?.ExamAssignmentId != examId)
            {
                return;
            }

            if (await SetExamLessonPathAsync(lessonId, examId, lessons, courseId, courseItemId))
            {
                entry.Lesson = lessonId;
                entry.LessonExam = examId;
                entry.Course = courseId;
                entry.CourseItem = courseItemId;
            }
        }

        // POST: Quizzes/CheckCode/5 — "Провери" on a code question while practising (fetch); nothing is stored
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.CodeRun)]
        public async Task<IActionResult> CheckCode(int id, int questionId, string? code, [FromServices] ICodeCheckService checks,
            string? language = null)
            => CheckResponse(await checks.CheckPracticeAsync(id, questionId, code, language, ResourceViewer.For(User)));

        // POST: Quizzes/CheckExamCode/{token} — "Провери" during an exam (fetch); the check is stored and counted
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.CodeRun)]
        public async Task<IActionResult> CheckExamCode(Guid token, int questionId, string? code, [FromServices] ICodeCheckService checks,
            string? language = null)
            => CheckResponse(await checks.CheckExamAsync(token, questionId, code, language));

        // The check as JSON for the page's script; a refusal carries its message
        private IActionResult CheckResponse(ServiceResult<CodeCheckResult> result)
        {
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (!result.Succeeded)
            {
                return Json(new { ok = false, message = result.Message });
            }

            var check = result.Value!;
            return Json(new
            {
                ok = true,
                status = check.Status.ToString(),
                check.Message,
                check.Passed,
                check.Counted,
                check.PenaltyPercent,
                penaltyPoints = QuizPoints.Format(check.PenaltyPointsPerCheck),
                check.WrongChecks,
                check.ChecksLeft,
                tests = check.Tests
            });
        }

        // GET: Quizzes/Exam?lesson=3&exam=5 — step 1: enter the exam code. Opened from a lesson, the lesson's
        // path is shown above the form; the code itself is never part of the lesson.
        [HttpGet]
        public async Task<IActionResult> Exam(int? lesson = null, int? exam = null,
            int? course = null, int? courseItem = null, [FromServices] ILessonService? lessons = null)
        {
            var vm = new ExamCodeViewModel();
            if (await SetExamLessonPathAsync(lesson, exam, lessons, course, courseItem))
            {
                vm.Lesson = lesson;
                vm.LessonExam = exam;
                vm.Course = course;
                vm.CourseItem = courseItem;
            }

            return View(vm);
        }

        // POST: Quizzes/Exam — check the code, then ask for the name and number (step 2)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.ExamEntry)]
        public async Task<IActionResult> Exam(ExamCodeViewModel vm, [FromServices] ILessonService? lessons = null)
        {
            if (!ModelState.IsValid)
            {
                await SetExamLessonPathAsync(vm.Lesson, vm.LessonExam, lessons, vm.Course, vm.CourseItem);
                return View(vm);
            }

            var found = await _quizzes.FindExamAsync(vm.Code);
            if (!found.Succeeded)
            {
                await SetExamLessonPathAsync(vm.Lesson, vm.LessonExam, lessons, vm.Course, vm.CourseItem);
                ModelState.AddModelError(string.Empty, found.Message!);
                return View(vm);
            }

            var entry = new ExamEntryViewModel { Code = found.Value!.Code, Exam = found.Value };
            await KeepExamLessonPathAsync(entry, vm.Lesson, vm.LessonExam, lessons, vm.Course, vm.CourseItem);
            return View(nameof(ExamStudent), entry);
        }

        // POST: Quizzes/ExamStudent — step 2: start (or resume) the exam, or open a submitted one's result
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimits.ExamEntry)]
        public async Task<IActionResult> ExamStudent(ExamEntryViewModel vm, [FromServices] ILessonService? lessons = null)
        {
            var found = await _quizzes.FindExamAsync(vm.Code);
            if (!found.Succeeded)
            {
                // The code was changed in the hidden field, or the exam was deleted meanwhile
                ModelState.AddModelError(string.Empty, found.Message!);
                return View(nameof(Exam), new ExamCodeViewModel { Code = vm.Code });
            }

            vm.Exam = found.Value;
            if (!ModelState.IsValid)
            {
                await KeepExamLessonPathAsync(vm, vm.Lesson, vm.LessonExam, lessons, vm.Course, vm.CourseItem);
                return View(vm);
            }

            // An unfinished attempt goes on only in the browser that started it (or after the teacher allows it)
            var result = await _quizzes.StartExamAsync(vm.Code, vm.StudentName, vm.StudentNumber,
                ExamDeviceCookie.Read(Request));
            if (!result.Succeeded)
            {
                await KeepExamLessonPathAsync(vm, vm.Lesson, vm.LessonExam, lessons, vm.Course, vm.CourseItem);
                ModelState.AddModelError(string.Empty, result.Message!);
                return View(vm);
            }

            ExamDeviceCookie.Remember(HttpContext, result.Value!.Token);
            return RedirectToAction(nameof(Take), new { token = result.Value!.Token });
        }

        // GET: Quizzes/CourseExam/5 — a course exam before starting: the student is signed in, so there is no code,
        // name or number to type. The course's teachers are sent to the exam's page instead
        [Authorize]
        [HttpGet]
        public async Task<IActionResult> CourseExam(int id, [FromServices] ICourseExamService exams,
            int? course = null, int? courseItem = null, [FromServices] ICourseService? courses = null,
            [FromServices] ICourseCompletionService? completion = null)
        {
            var result = await exams.GetEntryAsync(id, CurrentUserId!);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return result.Message == CourseExamService.ForTeachersMessage
                    ? RedirectToAction("Details", "Exams", new { id })
                    : Forbid();
            }

            await SetCoursePathAsync(CourseItemKind.Exam, id, course, courseItem, courses, completion);
            return View(result.Value!);
        }

        // POST: Quizzes/StartCourseExam/5 — start the student's attempt (or go on with it, from any device)
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> StartCourseExam(int id, [FromServices] ICourseExamService exams,
            [FromForm] int? course = null, [FromForm] int? courseItem = null)
        {
            var result = await exams.StartAsync(id, CurrentUserId!);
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
                return RedirectToAction(nameof(CourseExam), new { id, course, courseItem });
            }

            return RedirectToAction(nameof(Take), new { token = result.Value!.Token });
        }

        // GET: Quizzes/Take/{token} — answer the exam
        [HttpGet]
        public async Task<IActionResult> Take(Guid token)
        {
            var attempt = await _quizzes.GetExamAttemptAsync(token);
            if (attempt == null || !IsOwnAttempt(attempt))
            {
                return NotFound();
            }

            if (attempt.SubmittedOn != null)
            {
                return RedirectToAction(nameof(ExamResult), new { token });
            }

            // Flagged by proctoring but never handed in (e.g. the page was reloaded or closed instead of
            // being submitted): it is submitted now with the answers saved so far, so leaving cannot buy more time
            if (attempt.Flagged)
            {
                await _quizzes.SubmitDraftAsync(attempt.Id, AttemptSubmitter.Student);
                return RedirectToAction(nameof(ExamResult), new { token });
            }

            return View(new ExamTakeViewModel { Attempt = attempt, RemainingSeconds = RemainingSeconds(attempt) });
        }

        // POST: Quizzes/Take/{token}
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Take(Guid token, [FromForm] Dictionary<int, int?>? answers,
            [FromForm] Dictionary<int, List<int>>? multi = null, [FromForm] Dictionary<int, string?>? text = null,
            [FromForm] Dictionary<int, Dictionary<int, string?>>? match = null,
            [FromForm] Dictionary<int, string?>? code = null, [FromForm] Dictionary<int, string?>? codeLanguage = null)
        {
            var result = await _quizzes.SubmitExamAsync(token, SubmittedAnswer.FromForm(answers, multi, text, match, code, codeLanguage));
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            return RedirectToAction(nameof(ExamResult), new { token });
        }

        // POST: Quizzes/SaveDraft/{token} — the exam page saves its answers as it goes (fetch) and so shows it
        // is still open; the reply tells it when the teacher or the server has handed the attempt in
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxDraftBytes)]
        public async Task<IActionResult> SaveDraft(Guid token, [FromForm] Dictionary<int, int?>? answers,
            [FromForm] Dictionary<int, List<int>>? multi = null, [FromForm] Dictionary<int, string?>? text = null,
            [FromForm] Dictionary<int, Dictionary<int, string?>>? match = null,
            [FromForm] Dictionary<int, string?>? code = null, [FromForm] Dictionary<int, string?>? codeLanguage = null)
        {
            var result = await _quizzes.SaveDraftAsync(token, SubmittedAnswer.FromForm(answers, multi, text, match, code, codeLanguage));
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            var state = result.Value switch
            {
                DraftState.Submitted => "submitted",
                DraftState.Closed => "closed",
                _ => "saved"
            };
            return Json(new { state });
        }

        /// <summary>The largest draft accepted: many programs of up to 10 000 characters each, plus the other answers.</summary>
        public const int MaxDraftBytes = 2 * 1024 * 1024;

        // POST: Quizzes/RecordLeave/{token} — a proctoring ping sent by the exam page (fetch)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RecordLeave(Guid token)
        {
            var result = await _quizzes.RecordLeaveAsync(token);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            var status = result.Value!;
            return Json(new { leaveCount = status.LeaveCount, flagged = status.Flagged, shouldSubmit = status.ShouldSubmit });
        }

        // GET: Quizzes/ExamResult/{token}
        public async Task<IActionResult> ExamResult(Guid token)
        {
            var result = await _quizzes.GetExamResultAsync(token);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            var attempt = await _quizzes.GetExamAttemptAsync(token);
            if (attempt != null && !IsOwnAttempt(attempt))
            {
                return NotFound();
            }

            // Submitted by force after too many leaves: a notice instead of the answers (the score and
            // grade only once the result is visible)
            if (attempt is { Flagged: true, SubmittedOn: not null })
            {
                return View("ExamForced", new ExamForcedViewModel
                {
                    Title = attempt.Quiz.Title,
                    ClassName = attempt.ExamAssignment?.TargetName,
                    StudentName = attempt.StudentName,
                    SubmittedOn = attempt.SubmittedOn,
                    Result = result.Succeeded ? result.Value : null
                });
            }

            if (result.Error == ServiceError.Forbidden)
            {
                // A class exam whose result the teacher has not released yet
                return View("ExamPending", new ExamPendingViewModel
                {
                    Title = attempt?.Quiz.Title ?? string.Empty,
                    ClassName = attempt?.ExamAssignment?.TargetName,
                    StudentName = attempt?.StudentName ?? string.Empty,
                    SubmittedOn = attempt?.SubmittedOn
                });
            }

            if (!result.Succeeded)
            {
                // Not submitted yet — send the student back to finish answering
                return RedirectToAction(nameof(Take), new { token });
            }

            return View(new ExamResultViewModel
            {
                Result = result.Value!,
                StudentName = attempt?.StudentName ?? string.Empty,
                SubmittedOn = attempt?.SubmittedOn
            });
        }

        // A course exam's attempt is the signed-in student's own: its link opens nothing for anyone else
        private bool IsOwnAttempt(QuizAttempt attempt) => attempt.UserId == null || attempt.UserId == CurrentUserId;

        // Seconds left for a timed exam; null when the exam has no time limit
        private static int? RemainingSeconds(QuizAttempt attempt)
        {
            if (attempt.TimeLimitMinutes is not int minutes)
            {
                return null;
            }

            var elapsed = (DateTime.UtcNow - attempt.StartedOn).TotalSeconds;
            return Math.Max(0, minutes * 60 - (int)elapsed);
        }
    }
}
