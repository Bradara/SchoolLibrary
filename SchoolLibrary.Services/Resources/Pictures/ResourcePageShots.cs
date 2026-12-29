using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Resources.Pictures;

/// <summary>A resource without a picture whose page can be shown in a frame and photographed by the browser.</summary>
public record PageWithoutPicture(int ResourceId, string Title, string PageUrl);

/// <summary>
/// Which resources can have a picture of their own page. The browser of the administrator or the teacher shows the page
/// in a frame and takes the picture; the server only decides for which pages and whose name stands next to it.
/// </summary>
public static class ResourcePageShots
{
    // YouTube gives the picture of a video through its API and allows no other copies, Project Gutenberg allows no automated visits,
    // and PhET gives a picture of its own (PhetPictureSource)
    private static readonly string[] ExcludedDomains =
        { "youtube.com", "youtu.be", "youtube-nocookie.com", "gutenberg.org", "phet.colorado.edu" };

    /// <summary>The address to show in the frame, or null when the page cannot or may not be photographed.</summary>
    public static string? PageOf(Resource resource)
    {
        // A page over http stays empty in a frame of a site over https
        if (resource.Kind == ResourceKind.Upload || resource.EmbedUrl is not { } url
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        return ExcludedDomains.Any(d => uri.Host == d || uri.Host.EndsWith("." + d)) ? null : url;
    }

    /// <summary>
    /// The credit under a picture of someone else's page: its author, the license and a link to it. A lesson is the
    /// teacher's own page and needs none.
    /// </summary>
    public static PictureCredit? CreditFor(Resource resource)
    {
        if (resource.Kind == ResourceKind.Lesson)
        {
            return null;
        }

        var license = resource.License?.Name ?? "условията са в източника";
        return new PictureCredit(
            resource.Author,
            license.Length <= Resource.PictureLicenseMaxLength ? license : license[..(Resource.PictureLicenseMaxLength - 1)] + "…",
            resource.License?.Url is { Length: > 0 and <= Resource.PictureLicenseUrlMaxLength } url ? url : null,
            resource.Url);
    }
}
