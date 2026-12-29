using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;
using SchoolLibrary.Data.Enums;

namespace SchoolLibrary.Data.Models
{
    public class Resource
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Заглавието е задължително")]
        [MaxLength(100, ErrorMessage = "Заглавието не може да бъде по-дълго от 100 символа")]
        [Display(Name = "Заглавие")]
        public string Title { get; set; } = string.Empty;

        [MaxLength(1000, ErrorMessage = "Описанието не може да бъде по-дълго от 1000 символа")]
        [Display(Name = "Описание")]
        public string Description { get; set; } = string.Empty;

        [Required(ErrorMessage = "Уеб адресът е задължителен")]
        [MaxLength(500, ErrorMessage = "Уеб адресът не може да бъде по-дълъг от 500 символа")]
        [Display(Name = "Уеб адрес")]
        public string Url { get; set; } = string.Empty;

        // The link in a canonical form (see UrlNormalizer), used to find duplicates.
        // Null only until the startup backfill fills it for resources added before this column existed.
        [MaxLength(600)]
        public string? NormalizedUrl { get; set; }

        public DateTime CreatedOn { get; set; }

        [Display(Name = "Вид")]
        public ResourceKind Kind { get; set; } = ResourceKind.Lesson;

        // Who besides the owner and the administrators may see the resource (bit flags)
        [Display(Name = "Видимост")]
        public ResourceAudience Audience { get; set; } = ResourceAudience.Everyone;

        // Many-to-many: a resource can belong to several subjects and several grades.
        // EF Core creates the join tables (CategoryResource, GradeLevelResource) by convention.
        [Display(Name = "Предмети")]
        public ICollection<Category> Categories { get; set; } = new List<Category>();

        [Display(Name = "Класове")]
        public ICollection<GradeLevel> GradeLevels { get; set; } = new List<GradeLevel>();

        // Null when the author deleted their account: the resource stays in the catalog
        public string? OwnerId { get; set; }
        public ApplicationUser? Owner { get; set; }

        // Null only for resources added before licenses existed; new resources must have one
        [Display(Name = "Лиценз")]
        public int? LicenseId { get; set; }
        public License? License { get; set; }

        /// <summary>
        /// The course the resource was made in; null for the catalog. A course's own resource is not listed in the
        /// catalog and is seen only by those who can see the course.
        /// </summary>
        public int? CourseId { get; set; }
        public Course? Course { get; set; }

        /// <summary>The steps of a lesson (only lessons have them); used to find what a lesson shows.</summary>
        public ICollection<LessonItem> Steps { get; set; } = new List<LessonItem>();

        // Set only for uploaded resources (Kind == Upload): the file shown and previewed in the platform
        public ResourceFile? File { get; set; }

        /// <summary>What YouTube said about the video at the address; null for other resources and before the first check.</summary>
        public ResourceVideo? Video { get; set; }

        /// <summary>The largest picture accepted for a card (the browser makes it smaller before sending).</summary>
        public const int MaxPictureBytes = 2 * 1024 * 1024;

        /// <summary>
        /// The key of the picture the teacher chose for the card ("pictures/{guid}.jpg"); it is shown instead of the
        /// cover of the file or the drawing. Null without one.
        /// </summary>
        [MaxLength(ResourceFile.StorageKeyMaxLength)]
        public string? PictureKey { get; set; }

        /// <summary>The type of the picture, recognized from its bytes; null without a picture.</summary>
        [MaxLength(ResourceFile.ContentTypeMaxLength)]
        public string? PictureContentType { get; set; }

        public const int PictureAuthorMaxLength = 200;
        public const int PictureLicenseMaxLength = 60;
        public const int PictureLicenseUrlMaxLength = 300;
        public const int PictureSourceUrlMaxLength = 1000;

        // The credit of a picture the site found by itself (Wikipedia, PhET, YouTube); null for the teacher's own picture
        [MaxLength(PictureAuthorMaxLength)]
        public string? PictureAuthor { get; set; }

        [MaxLength(PictureLicenseMaxLength)]
        public string? PictureLicense { get; set; }

        [MaxLength(PictureLicenseUrlMaxLength)]
        public string? PictureLicenseUrl { get; set; }

        [MaxLength(PictureSourceUrlMaxLength)]
        public string? PictureSourceUrl { get; set; }

        /// <summary>When (UTC) to look for a picture on the site of the resource; null when there is nothing to look for.</summary>
        public DateTime? PictureLookupOn { get; set; }

        /// <summary>The credit to show next to the picture; null when the picture needs none.</summary>
        [NotMapped]
        public PictureCredit? PictureCredit
        {
            get => PictureSourceUrl == null ? null
                : new PictureCredit(PictureAuthor ?? string.Empty, PictureLicense ?? string.Empty, PictureLicenseUrl, PictureSourceUrl);
            set => (PictureAuthor, PictureLicense, PictureLicenseUrl, PictureSourceUrl) =
                (value?.Author, value?.License, value?.LicenseUrl, value?.SourceUrl);
        }

        /// <summary>
        /// The address for a link (href), or null when it is not an http(s) address. A "javascript:" or
        /// "data:" address that got into the database must never become a clickable link.
        /// </summary>
        [NotMapped]
        public string? SafeUrl => IsHttpUrl(Url) ? Url : null;

        private static bool IsHttpUrl(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

        [NotMapped]
        public bool IsEmbeddable => GetEmbedUrl() != null;

        [NotMapped]
        public string? EmbedUrl => GetEmbedUrl();

        private string? GetEmbedUrl()
        {
            if (string.IsNullOrEmpty(Url)) return null;

            try
            {
                var uri = new Uri(Url);

                // "javascript:...//a.pdf" ends like a PDF link: without this check it would be put into
                // an iframe and run script on this site
                if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;

                var host = uri.Host.ToLowerInvariant();

                // YouTube
                if (host.Contains("youtube.com") || host.Contains("youtu.be"))
                {
                    var videoId = ExtractYouTubeId(uri);
                    return videoId != null
                        ? $"https://www.youtube-nocookie.com/embed/{videoId}"
                        : null;
                }

                // За Google Drive (pdf файл)
                if (host == "drive.google.com" && Url.Contains("/file/d/"))
                {
                    return Url.Replace("/view", "/preview").Replace("?usp=sharing", "");
                }

                // За Google Docs / Slides / Sheets
                if (host == "docs.google.com")
                {
                    if (Url.Contains("/presentation/")) return Url.Replace("/edit", "/embed");
                    if (Url.Contains("/document/") || Url.Contains("/spreadsheets/"))
                        return Url.Replace("/edit", "/preview");
                }

                // Опитва да вгради и статични страници и общо достъпни pdf (pdf, html, htm)
                if (Url.EndsWith(".html") || Url.EndsWith(".htm") || Url.EndsWith(".pdf"))
                {
                    return Url;
                }

                //За Github Pages
                if (host.EndsWith("github.io"))
                {
                    return Url;
                }

                // Internet Archive: страницата /details/{id} не се вгражда, но плейърът /embed/{id} се вгражда
                // (проверено: без X-Frame-Options и frame-ancestors). Само за истински идентификатори.
                if (host == "archive.org" || host == "www.archive.org")
                {
                    var match = System.Text.RegularExpressions.Regex.Match(uri.AbsolutePath, @"^/details/([A-Za-z0-9][A-Za-z0-9._-]*)/?$");
                    return match.Success ? $"https://archive.org/embed/{match.Groups[1].Value}" : null;
                }

                // Scratch: the project page refuses frames (X-Frame-Options: SAMEORIGIN), but the player at
                // /projects/{id}/embed allows them (checked on 20.11.2026). Only for a numeric project id.
                if (host == "scratch.mit.edu")
                {
                    var match = System.Text.RegularExpressions.Regex.Match(uri.AbsolutePath, @"^/projects/([0-9]{1,12})(/|/embed/?)?$");
                    return match.Success ? $"https://scratch.mit.edu/projects/{match.Groups[1].Value}/embed" : null;
                }

                // Доверени сайтове със свободно съдържание, които позволяват вграждане.
                // Страниците им не завършват на .html, затова се разпознават по домейна.
                if (IsTrustedEmbedHost(host))
                {
                    // Страница по http в https рамка би била блокирана от браузъра
                    return Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                        ? "https://" + Url["http://".Length..]
                        : Url;
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        // Проверени на 13.11.2026: не пращат X-Frame-Options и frame-ancestors.
        // Добавяйте домейн тук само след като сте проверили, че страниците му се показват в рамка.
        public static readonly string[] TrustedEmbedDomains =
        {
            "wikisource.org",
            "wikibooks.org",
            "gutenberg.org",
            "blockly.games",
            "jspaint.app",
            "wikipedia.org",
            // Checked on 20.11.2026: the /m/{id} pages send frame-ancestors *
            "geogebra.org"
        };

        // Самият домейн или негов поддомейн (bg.wikisource.org), но не evilwikisource.org
        // и не wikisource.org.evil.com
        private static bool IsTrustedEmbedHost(string host) =>
            TrustedEmbedDomains.Any(d => host == d || host.EndsWith("." + d));

        private static string? ExtractYouTubeId(Uri uri)
        {
            if (uri.Host.Contains("youtu.be"))
                return uri.AbsolutePath.Trim('/');

            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            return query["v"];
        }

        [Required(ErrorMessage = "Посочете автора на материала.")]
        [MaxLength(100)]
        [Display(Name = "Автор")]
        public string Author { get; set; } = string.Empty;

        [MaxLength(100)]
        [Display(Name = "Източник")]
        public string? Source { get; set; }
    }
}
