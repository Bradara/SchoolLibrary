using System.Net.Http;
using SchoolLibrary.Data.Models;

namespace SchoolLibrary.Services.Resources.Pictures;

/// <summary>A picture found on another site, with the credit that must be shown next to it.</summary>
public record FoundPicture(byte[] Content, PictureCredit Credit);

/// <summary>
/// A site whose pictures may be kept and shown here: its terms were read, and every picture comes with its author and
/// license.
/// </summary>
public interface IResourcePictureSource
{
    /// <summary>Whether the address is a page of this site that may have a picture.</summary>
    bool Handles(string url);

    /// <summary>
    /// The picture of the page, or null when it has none that may be used.
    /// </summary>
    /// <exception cref="HttpRequestException">The site did not answer as expected: worth trying again later.</exception>
    Task<FoundPicture?> FindAsync(string url, CancellationToken cancellationToken);
}

/// <summary>The sources of pictures and what they share.</summary>
public static class ResourcePictureSources
{
    public const string HttpClientName = "resource-pictures";

    /// <summary>
    /// Whether the background job may look for a picture at the address. The videos of YouTube have a job of their own,
    /// which also keeps their pictures fresh.
    /// </summary>
    public static bool Handles(string? url) =>
        WikipediaPictureSource.ParsePage(url) != null || PhetPictureSource.ParseSimulation(url) != null;

    /// <summary>The bytes at the address; null when there is no such file or it is larger than the limit of the client.</summary>
    internal static async Task<byte[]?> DownloadAsync(HttpClient http, string url, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(url, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return null;
        }
    }
}
