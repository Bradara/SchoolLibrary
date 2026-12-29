using Microsoft.AspNetCore.Mvc;
using SchoolLibrary.Services.Resources;
using SchoolLibrary.Services.Resources.Videos;
using SchoolLibrary.Services.Statistics;

namespace SchoolLibrary.Areas.Admin.Controllers
{
    public class HomeController : AdminController
    {
        private readonly IStatisticsService _statistics;

        public HomeController(IStatisticsService statistics)
        {
            _statistics = statistics;
        }

        // GET: Admin
        public async Task<IActionResult> Index([FromServices] IResourceCoverService covers, [FromServices] IResourcePictureService pictures,
            [FromServices] IVideoCheckService videos)
        {
            // The books uploaded before covers were kept; the dashboard offers to take their covers out
            ViewData["BooksWithoutCover"] = await covers.CountBooksWithoutCoverAsync();
            ViewData["DocumentsWithoutCover"] = await covers.CountDocumentsWithoutCoverAsync();
            // Links added before pictures were looked up by themselves
            ViewData["MissingPictures"] = await pictures.CountMissingAsync();
            // Resources without a picture whose page the administrator's browser can photograph
            ViewData["PagesWithoutPicture"] = (await pictures.GetPagesWithoutPictureAsync()).Count;
            // Videos that were deleted or made private on YouTube
            ViewData["UnavailableVideos"] = await videos.GetUnavailableAsync();
            return View(await _statistics.GetDashboardAsync());
        }
    }
}
