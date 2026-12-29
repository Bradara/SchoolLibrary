using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Areas.Admin.Controllers
{
    // Pictures for the resources that have none: looked up on their site (Wikipedia and PhET), or a picture of the page
    // itself, taken by the administrator's browser and sent here, one at a time
    public class ResourcePicturesController : AdminController
    {
        private readonly IResourcePictureService _pictures;

        public ResourcePicturesController(IResourcePictureService pictures)
        {
            _pictures = pictures;
        }

        // POST: Admin/ResourcePictures/LookUp — only puts them in the queue; ResourcePictureWorker does the rest
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LookUp(CancellationToken cancellationToken)
        {
            TempData["SuccessMessage"] = await _pictures.QueueMissingAsync(cancellationToken) switch
            {
                0 => "Няма ресурси, за които да се търси картинка.",
                1 => "Търси се картинка за 1 ресурс. Това става във фонов режим.",
                var queued => $"Търсят се картинки за {queued} ресурса. Това става във фонов режим."
            };

            return RedirectToAction("Index", "Home");
        }

        // GET: Admin/ResourcePictures/Pages — the pages to photograph; sl-page-shots-admin.js does it
        public async Task<IActionResult> Pages(CancellationToken cancellationToken) =>
            View(await _pictures.GetPagesWithoutPictureAsync(cancellationToken));

        // POST: Admin/ResourcePictures/SetPageShot/5 — the picture of one page (fetch, JSON)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(Resource.MaxPictureBytes + 64 * 1024)]
        public async Task<IActionResult> SetPageShot(int id, IFormFile? picture, CancellationToken cancellationToken)
        {
            await using var stream = picture?.OpenReadStream();
            var file = picture == null ? null : new UploadedFile(picture.FileName, picture.ContentType, picture.Length, stream!);
            var result = await _pictures.SetMissingPageShotAsync(id, file, cancellationToken);
            return result.Error switch
            {
                ServiceError.None => Json(new { ok = true }),
                ServiceError.NotFound => NotFound(new { ok = false, message = result.Message }),
                ServiceError.Conflict => Conflict(new { ok = false, message = result.Message }),
                _ => BadRequest(new { ok = false, message = result.Message })
            };
        }
    }
}
