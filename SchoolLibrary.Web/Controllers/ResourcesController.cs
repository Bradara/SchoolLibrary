using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.RateLimiting;
using SchoolLibrary.Data.Constants;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Extensions;
using SchoolLibrary.Services.Categories;
using SchoolLibrary.Services.Comments;
using SchoolLibrary.Services.Courses;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Favorites;
using SchoolLibrary.Services.GradeLevels;
using SchoolLibrary.Services.Lessons;
using SchoolLibrary.Services.Licenses;
using SchoolLibrary.Services.Markdown;
using SchoolLibrary.Services.Reading;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Storage;
using SchoolLibrary.ViewModels;
using System.Security.Claims;
using System.Text;

namespace SchoolLibrary.Controllers
{
    [Authorize]
    public class ResourcesController : Controller
    {
        // The whole upload request (the file plus the form fields): refused by the server beyond this
        private const long MaxUploadRequestBytes = UploadConstraints.MaxFileSizeBytes + 1024 * 1024;

        // A written document (up to 200 000 characters, form-encoded) with the form fields
        private const long MaxDocumentRequestBytes = 4 * 1024 * 1024;

        private readonly IResourceService _resources;
        private readonly IResourceUploadService _uploads;
        private readonly IFileStorage _storage;
        private readonly IMarkdownRenderer _markdown;
        private readonly ICategoryService _categories;
        private readonly IGradeLevelService _gradeLevels;
        private readonly ILicenseService _licenses;
        private readonly IFavoriteService _favorites;
        private readonly ICommentService _comments;
        private readonly IReadingPositionService _reading;
        private readonly IBookmarkService _bookmarks;
        private readonly IHighlightService _highlights;

        public ResourcesController(
            IResourceService resources,
            IResourceUploadService uploads,
            IFileStorage storage,
            IMarkdownRenderer markdown,
            ICategoryService categories,
            IGradeLevelService gradeLevels,
            ILicenseService licenses,
            IFavoriteService favorites,
            ICommentService comments,
            IReadingPositionService reading,
            IBookmarkService bookmarks,
            IHighlightService highlights)
        {
            _resources = resources;
            _uploads = uploads;
            _storage = storage;
            _markdown = markdown;
            _categories = categories;
            _gradeLevels = gradeLevels;
            _licenses = licenses;
            _favorites = favorites;
            _comments = comments;
            _reading = reading;
            _bookmarks = bookmarks;
            _highlights = highlights;
        }

        private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

        private bool IsSignedIn => User.Identity?.IsAuthenticated == true;

        private bool IsAdministrator => User.IsInRole(Roles.Administrator);

        // Who is looking: decides which resources are listed and opened
        private ResourceViewer Viewer => ResourceViewer.For(User);

        // GET: Resources
        [AllowAnonymous]
        public async Task<IActionResult> Index(
            ResourceKind? kind,
            string? searchTitle,
            int? categoryId,
            int? gradeLevelId,
            string? ownerId,
            DateTime? fromDate,
            DateTime? toDate,
            ResourceSortOrder? sortOrder,
            bool all = false,
            int page = 1)
        {
            var filter = new ResourceFilter
            {
                Kind = kind,
                SearchText = searchTitle,
                CategoryId = categoryId,
                GradeLevelId = gradeLevelId,
                OwnerId = ownerId,
                FromDate = fromDate,
                ToDate = toDate,
                SortOrder = sortOrder ?? ResourceSortOrder.DateDesc,
                Page = page,
                Viewer = Viewer
            };

            var vm = new ResourceIndexViewModel
            {
                Kind = kind,
                SearchTitle = searchTitle,
                CategoryId = categoryId,
                GradeLevelId = gradeLevelId,
                OwnerId = ownerId,
                FromDate = fromDate,
                ToDate = toDate,
                SortOrder = filter.SortOrder,
                All = all
            };

            // Nothing narrows the catalog yet: the subject tiles, and under them only the newest few
            if (vm.Query.ShowsTiles)
            {
                filter.Page = 1;
                filter.PageSize = ResourceIndexViewModel.NewestOnTiles;
                filter.SortOrder = ResourceSortOrder.DateDesc;
            }

            var result = await _resources.SearchAsync(filter);
            var facets = await _resources.GetCatalogFacetsAsync(filter);

            var owners = await _resources.GetOwnersAsync(Viewer);

            // The hearts of the page: only signed-in users have favorites
            var favoriteIds = IsSignedIn
                ? await _favorites.GetFavoriteIdsAsync(CurrentUserId, result.Items.Select(r => r.Id))
                : new HashSet<int>();

            vm.Categories = await _categories.GetOptionsAsync();
            vm.GradeLevels = await _gradeLevels.GetAllAsync();
            vm.Owners = owners.Select(o => new SelectListItem { Value = o.Id, Text = o.FullName }).ToList();
            vm.Facets = facets;
            vm.Resources = result.Items;
            vm.FavoriteIds = favoriteIds;
            vm.Page = result.Page;
            vm.TotalPages = result.TotalPages;
            vm.TotalCount = result.TotalCount;

            return View(vm);
        }

        // GET: Resources/Details
        [AllowAnonymous]
        public async Task<IActionResult> Details(int? id, int commentPage = 1, int? lesson = null, [FromServices] ILessonService? lessons = null,
            int? course = null, int? courseItem = null, [FromServices] ICourseService? courses = null,
            [FromServices] ICourseCompletionService? completion = null)
        {
            if (id == null)
            {
                return NotFound();
            }

            // A hidden resource looks the same as a missing one, so its existence is not revealed
            var resource = await _resources.GetDetailsAsync(id.Value, Viewer);
            if (resource == null)
            {
                return NotFound();
            }

            var comments = await _comments.GetForResourceAsync(resource.Id, commentPage);

            // A signed-in reader continues a book or a PDF where they stopped, on whichever device they read it
            var readingPosition = IsSignedIn && ReadingPositionService.KeepsPosition(resource.File?.ContentType)
                ? await _reading.GetAsync(CurrentUserId, resource.Id)
                : null;

            return View(new ResourceDetailsViewModel
            {
                Resource = resource,
                MarkdownHtml = await RenderMarkdownAsync(resource),
                IsFavorite = IsSignedIn && await _favorites.IsFavoriteAsync(CurrentUserId, resource.Id),
                FavoriteCount = await _favorites.CountAsync(resource.Id),
                Comments = comments.Items,
                CommentPage = comments.Page,
                CommentTotalPages = comments.TotalPages,
                CommentTotal = comments.TotalCount,
                CommentError = TempData["CommentError"] as string,
                CommentDraft = TempData["CommentDraft"] as string,
                ReadingPosition = readingPosition,
                LessonPath = await LessonPathAsync(resource, lesson, lessons, course, courseItem),
                CoursePath = await CoursePathBarModel.OpenedAsync(
                    await CoursePathBarModel.LoadAsync(courses, course, courseItem, CourseItemKind.Resource, resource.Id, Viewer), completion, Viewer),
                // A course's own material: the course decides who sees it
                CanChangeAudience = IsSignedIn && resource.CourseId == null
                    && ResourcePermissions.CanEdit(resource, CurrentUserId, IsAdministrator)
            });
        }

        // The path bar. On a lesson: to students only when it has steps, to its teacher always.
        // On a resource opened from a lesson (?lesson=5): only if it really is a step of that lesson.
        // When the lesson is a course item, the course context is kept on every link.
        private async Task<LessonPathBarModel?> LessonPathAsync(Data.Models.Resource resource, int? lessonId, ILessonService? lessons,
            int? courseId = null, int? courseItemId = null)
        {
            if (lessons == null)
            {
                return null;
            }

            if (resource.Kind == ResourceKind.Lesson)
            {
                var path = await lessons.GetPathAsync(resource.Id, Viewer);
                return path != null && (path.Steps.Count > 0 || path.CanEdit) ? new LessonPathBarModel(path, 1, courseId, courseItemId) : null;
            }

            return lessonId is int id && id > 0
                ? LessonPathBarModel.ForStep(await lessons.GetPathAsync(id, Viewer), LessonStepKind.Resource, resource.Id, courseId, courseItemId)
                : null;
        }

        // POST: Resources/SetAudience/5 — the owner changes who may see the resource (from the details page)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetAudience(int id, List<ResourceAudience>? audience)
        {
            var result = await _resources.SetAudienceAsync(id, ResourceVisibility.Combine(audience), CurrentUserId, IsAdministrator);
            if (!result.Succeeded)
            {
                return ToActionResult(result);
            }

            TempData["SuccessMessage"] = $"Видимост: {ResourceVisibility.Describe(result.Value!.Audience)}.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Resources/SaveReadingPosition/5 — the EPUB and PDF readers save where the user is (fetch, JSON)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveReadingPosition(int id, string? location, int percent)
        {
            var result = await _reading.SaveAsync(CurrentUserId, id, location, percent);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            return result.Succeeded
                ? Json(new { ok = true })
                : BadRequest(new { ok = false, message = result.Message });
        }

        // GET: Resources/Bookmarks/5 — the signed-in user's bookmarks in this book (fetch, JSON)
        [HttpGet]
        public async Task<IActionResult> Bookmarks(int id)
        {
            var list = await _bookmarks.GetAsync(CurrentUserId, id);
            return Json(list.Select(b => new { id = b.Id, cfi = b.Cfi, label = b.Label, percent = b.Percent }));
        }

        // POST: Resources/AddBookmark/5 — marks the page the reader is on (fetch, JSON)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddBookmark(int id, string? cfi, string? label, int percent)
        {
            var result = await _bookmarks.AddAsync(CurrentUserId, id, cfi, label, percent);
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            if (!result.Succeeded)
            {
                return BadRequest(new { ok = false, message = result.Message });
            }

            var b = result.Value!;
            return Json(new { ok = true, bookmark = new { id = b.Id, cfi = b.Cfi, label = b.Label, percent = b.Percent } });
        }

        // POST: Resources/DeleteBookmark — removes one of the user's own bookmarks (fetch, JSON)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteBookmark(int bookmarkId)
        {
            var result = await _bookmarks.RemoveAsync(CurrentUserId, bookmarkId);
            return result.Succeeded ? Json(new { ok = true }) : NotFound();
        }

        // GET: Resources/Highlights/5 — the signed-in user's highlights and notes in this book (fetch, JSON)
        [HttpGet]
        public async Task<IActionResult> Highlights(int id)
        {
            var list = await _highlights.GetAsync(CurrentUserId, id);
            return Json(list.Select(ToJson));
        }

        // POST: Resources/AddHighlight/5 — highlights the selected passage (fetch, JSON)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddHighlight(int id, string? cfi, string? text, string? color, string? note, int percent)
            => HighlightResponse(await _highlights.AddAsync(CurrentUserId, id, new HighlightInput(cfi, text, color, note, percent)));

        // POST: Resources/UpdateHighlight — changes the color and the note (fetch, JSON)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateHighlight(int highlightId, string? color, string? note)
            => HighlightResponse(await _highlights.UpdateAsync(CurrentUserId, highlightId, color, note));

        // POST: Resources/DeleteHighlight — removes one of the user's own highlights (fetch, JSON)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteHighlight(int highlightId)
        {
            var result = await _highlights.RemoveAsync(CurrentUserId, highlightId);
            return result.Succeeded ? Json(new { ok = true }) : NotFound();
        }

        private IActionResult HighlightResponse(ServiceResult<HighlightInfo> result)
        {
            if (result.Error == ServiceError.NotFound)
            {
                return NotFound();
            }

            return result.Succeeded
                ? Json(new { ok = true, highlight = ToJson(result.Value!) })
                : BadRequest(new { ok = false, message = result.Message });
        }

        private static object ToJson(HighlightInfo h) =>
            new { id = h.Id, cfi = h.Cfi, text = h.Text, color = h.Color, note = h.Note, percent = h.Percent };

        // GET: Resources/Download — serves an uploaded file for preview (inline) or download
        [AllowAnonymous]
        public async Task<IActionResult> Download(int id, bool download = false)
        {
            var file = await _resources.GetFileAsync(id, Viewer);
            if (file == null)
            {
                return NotFound();
            }

            var stream = await _storage.OpenReadAsync(file.StorageKey);
            if (stream == null)
            {
                return NotFound();
            }

            // The global policy forbids all framing; relax it so this site's own details page can show
            // the file in a frame (for example the PDF preview), while other sites still cannot frame it.
            Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
            Response.Headers["Content-Security-Policy"] = "frame-ancestors 'self'";

            // nosniff is set globally; the content type was validated from the bytes when the file was uploaded.
            // Range processing lets the browser seek inside a PDF.
            return download
                ? File(stream, file.ContentType, file.FileName, enableRangeProcessing: true)
                : File(stream, file.ContentType, enableRangeProcessing: true);
        }

        // GET: Resources/Cover/5?v=… — the picture of a resource: the one its teacher chose or the cover of the file,
        // with the same visibility as the resource. The address changes with the picture (v), so the browser may keep
        // it for a long time.
        [AllowAnonymous]
        public async Task<IActionResult> Cover(int id, [FromServices] IResourcePictureService pictures,
            CancellationToken cancellationToken = default)
        {
            var picture = await pictures.OpenAsync(id, Viewer, cancellationToken);
            if (picture == null)
            {
                return NotFound();
            }

            // Private: a picture of a resource hidden from some roles must not be kept by shared caches
            Response.Headers.CacheControl = "private, max-age=604800";
            return File(picture.Content, picture.ContentType);
        }

        // GET: Resources/Picture/5 — where the teacher chooses the picture on the card
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> Picture(int id, [FromServices] IResourcePictureService pictures) =>
            await PicturePageAsync(id, new ResourcePictureViewModel(), pictures);

        // POST: Resources/Picture/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        [RequestSizeLimit(Data.Models.Resource.MaxPictureBytes + 64 * 1024)]
        public async Task<IActionResult> Picture(int id, ResourcePictureViewModel vm,
            [FromServices] IResourcePictureService pictures, CancellationToken cancellationToken = default)
        {
            await using var stream = vm.File?.OpenReadStream();
            var file = vm.File == null ? null : new UploadedFile(vm.File.FileName, vm.File.ContentType, vm.File.Length, stream!);
            var result = vm.IsPageShot
                ? await pictures.SetPageShotAsync(id, file, CurrentUserId, IsAdministrator, cancellationToken)
                : await pictures.SetAsync(id, file, CurrentUserId, IsAdministrator, cancellationToken);
            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = "Картинката е запазена.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (result.Error != ServiceError.Invalid)
            {
                return ToActionResult(result);
            }

            ModelState.AddModelError(string.Empty, result.Message!);
            return await PicturePageAsync(id, vm, pictures);
        }

        // POST: Resources/RemovePicture/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> RemovePicture(int id, [FromServices] IResourcePictureService pictures,
            CancellationToken cancellationToken = default)
        {
            var result = await pictures.RemoveAsync(id, CurrentUserId, IsAdministrator, cancellationToken);
            if (!result.Succeeded)
            {
                return ToActionResult(result);
            }

            TempData["SuccessMessage"] = "Картинката е махната.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Resources/LookUpPicture/5 — takes the picture from the site of the resource (Wikipedia, PhET, YouTube)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        [EnableRateLimiting(RateLimits.PictureLookup)]
        public async Task<IActionResult> LookUpPicture(int id, [FromServices] IResourcePictureService pictures,
            CancellationToken cancellationToken = default)
        {
            var result = await pictures.LookUpAsync(id, CurrentUserId, IsAdministrator, cancellationToken);
            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = "Картинката е взета от сайта на ресурса.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (result.Error != ServiceError.Invalid)
            {
                return ToActionResult(result);
            }

            ModelState.AddModelError(string.Empty, result.Message!);
            return await PicturePageAsync(id, new ResourcePictureViewModel(), pictures);
        }

        private async Task<IActionResult> PicturePageAsync(int id, ResourcePictureViewModel vm, IResourcePictureService pictures)
        {
            var result = await _resources.GetForEditAsync(id, CurrentUserId, IsAdministrator);
            if (!result.Succeeded)
            {
                return ToActionResult(result);
            }

            vm.Resource = result.Value!;
            vm.CanLookUp = pictures.CanLookUp(vm.Resource);
            vm.Thumb = new ResourceCardModel(vm.Resource, null, string.Empty).Thumb;
            return View(nameof(Picture), vm);
        }

        // GET: Resources/Create
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> Create(ResourceKind kind = ResourceKind.Lesson, int? topic = null, [FromServices] ICourseService? courses = null)
        {
            var (placement, refusal) = await PlacementAsync(courses, topic);
            if (refusal != null)
            {
                return refusal;
            }

            var vm = new ResourceFormViewModel { Kind = kind, CourseTopicId = placement?.TopicId, Placement = placement };
            await LoadOptionsAsync(vm);
            return View(vm);
        }

        // POST: Resources/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> Create(ResourceFormViewModel vm, [FromServices] ICourseService? courses = null)
        {
            var (placement, refusal) = await PlacementAsync(courses, vm.CourseTopicId);
            if (refusal != null)
            {
                return refusal;
            }

            vm.Placement = placement;
            ValidateSelections(vm);

            if (ModelState.IsValid)
            {
                var result = await _resources.CreateAsync(ToInput(vm), CurrentUserId);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = $"Ресурсът {result.Value!.Title} е създаден успешно.";
                    return placement != null ? BackToCourse(placement) : RedirectToAction(nameof(Index));
                }

                await AddFailureAsync(vm, result, placement?.CourseId);
            }

            await LoadOptionsAsync(vm);
            return View(vm);
        }

        // The picture of the file that the browser has drawn and sent with the form, if any
        private static UploadedFile? CoverOf(IFormFile? cover, Stream? content) =>
            cover == null || content == null ? null : new UploadedFile(cover.FileName, cover.ContentType, cover.Length, content);

        // GET: Resources/Write
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> Write(int? topic = null, [FromServices] ICourseService? courses = null)
        {
            var (placement, refusal) = await PlacementAsync(courses, topic);
            if (refusal != null)
            {
                return refusal;
            }

            var vm = new ResourceWriteViewModel { CourseTopicId = placement?.TopicId, Placement = placement };
            await LoadUploadOptionsAsync(vm);
            return View(vm);
        }

        // POST: Resources/Write
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        [RequestSizeLimit(MaxDocumentRequestBytes)]
        public async Task<IActionResult> Write(ResourceWriteViewModel vm, [FromServices] ICourseService? courses = null)
        {
            var (placement, refusal) = await PlacementAsync(courses, vm.CourseTopicId);
            if (refusal != null)
            {
                return refusal;
            }

            vm.Placement = placement;
            ValidateChoices(vm.SelectedCategoryIds, vm.SelectedGradeLevelIds);

            if (ModelState.IsValid)
            {
                await using var coverStream = vm.Cover?.OpenReadStream();
                var cover = CoverOf(vm.Cover, coverStream);
                var result = await _uploads.CreateDocumentAsync(ToUploadInput(vm), vm.Content, CurrentUserId, cover);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = $"Документът {result.Value!.Title} е запазен.";
                    return RedirectToAction(nameof(Details), new { id = result.Value.Id });
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            await LoadUploadOptionsAsync(vm);
            return View(vm);
        }

        // GET: Resources/EditText/5 — the text of a Markdown document in the editor
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> EditText(int id)
        {
            var result = await _uploads.GetDocumentTextAsync(id, CurrentUserId, IsAdministrator);
            if (!result.Succeeded)
            {
                return ToActionResult(result);
            }

            return View(new ResourceEditTextViewModel
            {
                Id = id,
                Title = result.Value!.Title,
                Content = result.Value.Text
            });
        }

        // POST: Resources/EditText/5 — saves the text as a new version of the document's file
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        [RequestSizeLimit(MaxDocumentRequestBytes)]
        public async Task<IActionResult> EditText(int id, ResourceEditTextViewModel vm)
        {
            if (id != vm.Id)
            {
                return NotFound();
            }

            if (ModelState.IsValid)
            {
                await using var coverStream = vm.Cover?.OpenReadStream();
                var cover = CoverOf(vm.Cover, coverStream);
                var result = await _uploads.UpdateDocumentAsync(id, vm.Content, CurrentUserId, IsAdministrator, cover);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = $"Документът {result.Value!.Title} е запазен.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (result.Error != ServiceError.Invalid && result.Error != ServiceError.Conflict)
                {
                    return ToActionResult(result);
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            // The heading comes from the document again, not from the form (it also checks the rights)
            var current = await _uploads.GetDocumentTextAsync(id, CurrentUserId, IsAdministrator);
            if (!current.Succeeded)
            {
                return ToActionResult(current);
            }

            vm.Title = current.Value!.Title;
            return View(vm);
        }

        // POST: Resources/PreviewMarkdown — the editor's live preview: the same renderer and sanitizer as
        // the document page, so the preview never shows more than the saved document will
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        [RequestSizeLimit(MaxDocumentRequestBytes)]
        public IActionResult PreviewMarkdown(string? markdown)
        {
            var text = MarkdownDocument.Normalize(markdown);
            if (text.Length > MarkdownDocument.MaxLength)
            {
                return BadRequest();
            }

            return Content(_markdown.RenderToHtml(text), "text/html; charset=utf-8");
        }

        // POST: Resources/UploadImage — a picture for a document in the editor; answers with its address
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        [RequestSizeLimit(Data.Models.DocumentImage.MaxSizeBytes + 64 * 1024)]
        public async Task<IActionResult> UploadImage(IFormFile? file, [FromServices] IDocumentImageService images,
            CancellationToken cancellationToken)
        {
            if (file == null)
            {
                return BadRequest(new { error = "Изберете изображение." });
            }

            await using var stream = file.OpenReadStream();
            var result = await images.UploadAsync(
                new UploadedFile(file.FileName, file.ContentType, file.Length, stream), CurrentUserId, cancellationToken);
            if (!result.Succeeded)
            {
                return BadRequest(new { error = result.Message });
            }

            var fileId = DocumentImageService.FileIdOf(result.Value!.StorageKey)!.Value;
            return Json(new
            {
                url = Url.Action(nameof(Image), new { id = fileId.ToString("N") }),
                name = Path.GetFileNameWithoutExtension(result.Value.FileName)
            });
        }

        // GET: Resources/Image/{fileId} — a picture in a written document. The id is the random guid of the
        // stored file, known only to someone shown the document; a file never changes, so the browser may keep it.
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> Image(string id, [FromServices] IDocumentImageService images,
            CancellationToken cancellationToken)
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

            Response.Headers.CacheControl = "private, max-age=604800";
            return File(image.Content, image.ContentType);
        }

        // GET: Resources/Upload
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> Upload(int? topic = null, [FromServices] ICourseService? courses = null)
        {
            var (placement, refusal) = await PlacementAsync(courses, topic);
            if (refusal != null)
            {
                return refusal;
            }

            var vm = new ResourceUploadViewModel { CourseTopicId = placement?.TopicId, Placement = placement };
            await LoadUploadOptionsAsync(vm);
            return View(vm);
        }

        // POST: Resources/Upload
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        [RequestSizeLimit(MaxUploadRequestBytes)]
        public async Task<IActionResult> Upload(ResourceUploadViewModel vm, [FromServices] ICourseService? courses = null)
        {
            var (placement, refusal) = await PlacementAsync(courses, vm.CourseTopicId);
            if (refusal != null)
            {
                return refusal;
            }

            vm.Placement = placement;
            ValidateUploadSelections(vm);

            if (ModelState.IsValid)
            {
                await using var stream = vm.File!.OpenReadStream();
                var file = new UploadedFile(vm.File.FileName, vm.File.ContentType, vm.File.Length, stream);
                await using var coverStream = vm.Cover?.OpenReadStream();
                var cover = CoverOf(vm.Cover, coverStream);

                var result = await _uploads.UploadAsync(ToUploadInput(vm), file, CurrentUserId, cover);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = $"Материалът {result.Value!.Title} е качен успешно.";
                    return AfterUpload(placement != null
                        ? BackToCourse(placement)
                        : RedirectToAction(nameof(Index), new { kind = ResourceKind.Upload }));
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            await LoadUploadOptionsAsync(vm);
            return View(vm);
        }

        // GET: Resources/Edit
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var result = await _resources.GetForEditAsync(id.Value, CurrentUserId, IsAdministrator);
            if (!result.Succeeded)
            {
                return ToActionResult(result);
            }

            var resource = result.Value!;
            var vm = new ResourceFormViewModel
            {
                Id = resource.Id,
                Title = resource.Title,
                Author = resource.Author,
                Source = resource.Source,
                Description = resource.Description,
                Url = resource.Url,
                Kind = resource.Kind,
                Audience = ResourceVisibility.Groups.Select(g => g.Group).Where(g => resource.Audience.HasFlag(g)).ToList(),
                LicenseId = resource.LicenseId,
                SelectedCategoryIds = resource.Categories.Select(c => c.Id).ToList(),
                SelectedGradeLevelIds = resource.GradeLevels.Select(g => g.Id).ToList(),
                FileName = resource.File?.FileName,
                FileSizeBytes = resource.File?.SizeBytes ?? 0,
                InCourse = resource.CourseId != null
            };
            await LoadOptionsAsync(vm);
            return View(vm);
        }

        // POST: Resources/Edit
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> Edit(int id, ResourceFormViewModel vm)
        {
            if (id != vm.Id)
            {
                return NotFound();
            }

            ValidateSelections(vm);
            if (vm.IsUpload)
            {
                // An uploaded resource has no link; the service keeps its kind whatever the form says
                ModelState.Remove(nameof(vm.Url));
            }

            ServiceResult? failure = null;
            if (ModelState.IsValid)
            {
                var result = await _resources.UpdateAsync(id, ToInput(vm), CurrentUserId, IsAdministrator);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = $"Ресурсът {result.Value!.Title} е редактиран успешно.";
                    return RedirectToAction(nameof(Index));
                }

                if (result.Error != ServiceError.Invalid && result.Error != ServiceError.Conflict)
                {
                    return ToActionResult(result);
                }

                failure = result;
            }

            // What the form does not send back: the file of an upload and the course that owns the resource
            var stored = (await _resources.GetForEditAsync(id, CurrentUserId, IsAdministrator)).Value;
            vm.FileName = stored?.File?.FileName;
            vm.FileSizeBytes = stored?.File?.SizeBytes ?? 0;
            vm.InCourse = stored?.CourseId != null;
            if (failure != null)
            {
                await AddFailureAsync(vm, failure, stored?.CourseId);
            }

            await LoadOptionsAsync(vm);
            return View(vm);
        }

        // GET: Resources/ReplaceFile/5 — a new version of the file of an uploaded resource
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        public async Task<IActionResult> ReplaceFile(int id)
        {
            var vm = new ResourceReplaceFileViewModel { Id = id };
            var found = await LoadReplaceFileAsync(vm);
            return found ?? View(vm);
        }

        // POST: Resources/ReplaceFile/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Roles.TeacherOrAdministrator)]
        [RequestSizeLimit(MaxUploadRequestBytes)]
        public async Task<IActionResult> ReplaceFile(int id, ResourceReplaceFileViewModel vm)
        {
            if (id != vm.Id)
            {
                return NotFound();
            }

            if (vm.File == null)
            {
                ModelState.AddModelError(nameof(vm.File), "Изберете файл за качване.");
            }

            if (ModelState.IsValid)
            {
                await using var stream = vm.File!.OpenReadStream();
                var file = new UploadedFile(vm.File.FileName, vm.File.ContentType, vm.File.Length, stream);
                await using var coverStream = vm.Cover?.OpenReadStream();
                var cover = CoverOf(vm.Cover, coverStream);

                var result = await _uploads.ReplaceFileAsync(id, file, CurrentUserId, IsAdministrator, cover);
                if (result.Succeeded)
                {
                    TempData["SuccessMessage"] = $"Файлът на {result.Value!.Title} е сменен.";
                    return AfterUpload(RedirectToAction(nameof(Details), new { id }));
                }

                if (result.Error != ServiceError.Invalid && result.Error != ServiceError.Conflict)
                {
                    return ToActionResult(result);
                }

                ModelState.AddModelError(string.Empty, result.Message!);
            }

            var found = await LoadReplaceFileAsync(vm);
            return found ?? View(vm);
        }

        // The title and the current file of an uploaded resource the user may change; otherwise the error page
        private async Task<IActionResult?> LoadReplaceFileAsync(ResourceReplaceFileViewModel vm)
        {
            var result = await _resources.GetForEditAsync(vm.Id, CurrentUserId, IsAdministrator);
            if (!result.Succeeded)
            {
                return ToActionResult(result);
            }

            var resource = result.Value!;
            if (resource.Kind != ResourceKind.Upload || resource.File == null)
            {
                return NotFound();
            }

            vm.Title = resource.Title;
            vm.CurrentFileName = resource.File.FileName;
            vm.CurrentFileSizeBytes = resource.File.SizeBytes;
            return null;
        }

        // GET: Resources/Delete
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var result = await _resources.GetForDeleteAsync(id.Value, CurrentUserId, IsAdministrator);
            if (!result.Succeeded)
            {
                return ToActionResult(result);
            }

            return View(result.Value);
        }

        // POST: Resources/Delete
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            // Read the file before deleting, so its bytes can be removed from storage afterwards
            var file = await _resources.GetFileAsync(id, Viewer);

            var result = await _resources.DeleteAsync(id, CurrentUserId, IsAdministrator);
            if (!result.Succeeded)
            {
                return ToActionResult(result);
            }

            // The database row is gone (cascade); now remove the stored file so nothing is orphaned
            if (file != null)
            {
                await _storage.DeleteAsync(file.StorageKey);
                if (file.CoverKey != null)
                {
                    await _storage.DeleteAsync(file.CoverKey);
                }
            }

            if (result.Value!.PictureKey is { } pictureKey)
            {
                await _storage.DeleteAsync(pictureKey);
            }

            TempData["SuccessMessage"] = $"Ресурсът {result.Value.Title} е изтрит успешно.";
            return RedirectToAction(nameof(Index));
        }

        // Maps a failed service result to the matching HTTP response
        private IActionResult ToActionResult(ServiceResult result) => result.Error switch
        {
            ServiceError.NotFound => NotFound(),
            ServiceError.Forbidden => Forbid(),
            _ => BadRequest(result.Message)
        };

        // Shows the failure on the form; for a duplicate link also remembers which resource of the same place (the
        // catalog or this course) already has it
        private async Task AddFailureAsync(ResourceFormViewModel vm, ServiceResult result, int? courseId)
        {
            ModelState.AddModelError(string.Empty, result.Message!);

            if (result.Error == ServiceError.Conflict)
            {
                vm.DuplicateOfId = (await _resources.FindByUrlAsync(vm.Url, courseId))?.Id;
            }
        }

        private static ResourceInput ToInput(ResourceFormViewModel vm) => new()
        {
            Title = vm.Title,
            Author = vm.Author,
            Source = vm.Source,
            Description = vm.Description,
            Url = vm.Url,
            Kind = vm.Kind,
            Audience = ResourceVisibility.Combine(vm.Audience),
            LicenseId = vm.LicenseId,
            CategoryIds = vm.SelectedCategoryIds,
            GradeLevelIds = vm.SelectedGradeLevelIds,
            CourseTopicId = vm.Id == 0 ? vm.Placement?.TopicId : null
        };

        // The course topic a creation form was opened from (?topic=), when the user may add to it. A topic that is
        // not seen is a 404, one the user may not change a 403; an archived course or a full topic goes back to the course
        private async Task<(CourseTopicPlacement? Placement, IActionResult? Refusal)> PlacementAsync(ICourseService? courses, int? topicId)
        {
            if (topicId is not int id)
            {
                return (null, null);
            }

            // Never fall back to the catalog when a course was asked for
            ArgumentNullException.ThrowIfNull(courses);

            var result = await courses.GetPlacementAsync(id, Viewer);
            if (result.Succeeded)
            {
                return (result.Value, null);
            }

            if (result.Error == ServiceError.NotFound)
            {
                return (null, NotFound());
            }

            if (result.Error == ServiceError.Forbidden)
            {
                return (null, Forbid());
            }

            TempData["ErrorMessage"] = result.Message;
            return (null, RedirectToAction("Index", "Courses"));
        }

        // sl-upload-progress.js sends the file in the background and opens the page itself: a redirect would be
        // followed by the request, and the success message would be spent on a page nobody sees
        private IActionResult AfterUpload(RedirectToActionResult page) =>
            Request.Headers.XRequestedWith == "fetch"
                ? Json(new { url = Url.Action(page.ActionName, page.ControllerName, page.RouteValues, null, null, page.Fragment) })
                : page;

        private RedirectToActionResult BackToCourse(CourseTopicPlacement placement) =>
            RedirectToAction("EditTopic", "Courses", new { id = placement.TopicId, courseId = placement.CourseId }, "items");

        private async Task LoadOptionsAsync(ResourceFormViewModel vm)
        {
            vm.AllCategories = (await _categories.GetOptionsAsync()).ToList();
            vm.AllGradeLevels = (await _gradeLevels.GetAllAsync()).ToList();
            vm.AllLicenses = (await _licenses.GetOptionsAsync()).ToList();
        }

        // Reads an uploaded Markdown file and renders it to sanitized HTML for inline display
        private async Task<string?> RenderMarkdownAsync(Data.Models.Resource resource)
        {
            if (resource.Kind != ResourceKind.Upload
                || resource.File == null
                || !resource.File.ContentType.StartsWith("text/markdown", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var stream = await _storage.OpenReadAsync(resource.File.StorageKey);
            if (stream == null)
            {
                return null;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8);
            var text = await reader.ReadToEndAsync();
            return _markdown.RenderToHtml(text);
        }

        private async Task LoadUploadOptionsAsync(ResourceUploadViewModel vm)
        {
            vm.AllCategories = (await _categories.GetOptionsAsync()).ToList();
            vm.AllGradeLevels = (await _gradeLevels.GetAllAsync()).ToList();
            vm.AllLicenses = (await _licenses.GetOptionsAsync()).ToList();
        }

        private static ResourceInput ToUploadInput(ResourceUploadViewModel vm) => new()
        {
            Title = vm.Title,
            Author = vm.Author,
            Source = vm.Source,
            Description = vm.Description,
            Kind = ResourceKind.Upload,
            Audience = ResourceVisibility.Combine(vm.Audience),
            LicenseId = vm.LicenseId,
            CategoryIds = vm.SelectedCategoryIds,
            GradeLevelIds = vm.SelectedGradeLevelIds,
            CourseTopicId = vm.Placement?.TopicId
        };

        // Keeps the errors next to the file input and the checkbox groups; the service validates again
        private void ValidateUploadSelections(ResourceUploadViewModel vm)
        {
            if (vm.File == null || vm.File.Length == 0)
            {
                ModelState.AddModelError(nameof(vm.File), "Изберете файл за качване.");
            }

            ValidateChoices(vm.SelectedCategoryIds, vm.SelectedGradeLevelIds);
        }

        private void ValidateChoices(List<int> categoryIds, List<int> gradeLevelIds)
        {
            if (categoryIds.Count == 0)
            {
                ModelState.AddModelError(nameof(ResourceUploadViewModel.SelectedCategoryIds), "Изберете поне един предмет.");
            }
            if (gradeLevelIds.Count == 0)
            {
                ModelState.AddModelError(nameof(ResourceUploadViewModel.SelectedGradeLevelIds), "Изберете поне един клас.");
            }
        }

        // Keeps the error next to the checkbox groups; the service validates the same rules again
        private void ValidateSelections(ResourceFormViewModel vm)
        {
            if (vm.SelectedCategoryIds.Count == 0)
            {
                ModelState.AddModelError(nameof(vm.SelectedCategoryIds), "Изберете поне един предмет.");
            }
            if (vm.SelectedGradeLevelIds.Count == 0)
            {
                ModelState.AddModelError(nameof(vm.SelectedGradeLevelIds), "Изберете поне един клас.");
            }
        }
    }
}
