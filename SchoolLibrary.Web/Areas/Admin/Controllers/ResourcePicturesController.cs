using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.Areas.Admin.Controllers
{
    // Pictures for the links added before they were looked up by themselves (Wikipedia and PhET)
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
    }
}
