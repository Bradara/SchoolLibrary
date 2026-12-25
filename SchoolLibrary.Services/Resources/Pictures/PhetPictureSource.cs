using System.Net.Http;
using System.Text.RegularExpressions;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Resources.Pictures;

/// <summary>
/// The screenshot of a PhET simulation, at the address PhET lists for it in its public catalog. The simulations and
/// their screenshots are under CC BY-NC 4.0: free for non-commercial use with the credit next to them
/// (phet.colorado.edu/en/licensing). The old Java and Flash simulations have other terms and are left out.
/// </summary>
public partial class PhetPictureSource : IResourcePictureSource
{
    private readonly IHttpClientFactory _httpFactory;

    public PhetPictureSource(IHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public bool Handles(string url) => ParseSimulation(url) != null;

    public async Task<FoundPicture?> FindAsync(string url, CancellationToken cancellationToken)
    {
        if (ParseSimulation(url) is not { } name)
        {
            return null;
        }

        using var http = _httpFactory.CreateClient(ResourcePictureSources.HttpClientName);
        var content = await ResourcePictureSources.DownloadAsync(
            http, $"{PictureCredit.PhetSite}/sims/html/{name}/latest/{name}-600.png", cancellationToken);

        return content == null ? null : new FoundPicture(content, new PictureCredit(
            PictureCredit.PhetAuthor, "CC BY-NC 4.0", "https://creativecommons.org/licenses/by-nc/4.0/",
            $"{PictureCredit.PhetSite}/en/simulations/{name}"));
    }

    /// <summary>
    /// The name of the simulation in the address of the simulation itself
    /// (/sims/html/fractions-intro/latest/fractions-intro_bg.html) or of its page (/bg/simulations/fractions-intro).
    /// </summary>
    public static string? ParseSimulation(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !uri.Host.Equals("phet.colorado.edu", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var match = SimulationPath().Match(uri.AbsolutePath);
        return match.Success ? match.Groups["name"].Value : null;
    }

    [GeneratedRegex(@"^/(?:sims/html/(?<name>[a-z0-9-]{1,80})/[^/]+/[^/]+\.html|[a-zA-Z_-]{2,8}/simulations?/(?!legacy(?:/|\z))(?<name>[a-z0-9-]{1,80})(?:/.*)?)\z")]
    private static partial Regex SimulationPath();
}
