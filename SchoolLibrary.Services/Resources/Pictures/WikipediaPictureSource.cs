using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Discovery;

namespace SchoolLibrary.Services.Resources.Pictures;

/// <summary>
/// The main picture of a Wikipedia article. Only a picture from Wikimedia Commons under a free license is taken, and
/// only with its author and license: the ones Wikipedia itself shows as "fair use" may not be copied.
/// </summary>
public partial class WikipediaPictureSource : IResourcePictureSource
{
    /// <summary>A width Wikimedia keeps ready; the cards show it at 300–400 px.</summary>
    private const int Width = 960;

    /// <summary>Smaller ones are icons and flags in a corner of the article.</summary>
    private const int MinWidth = 200;

    private const int MaxAuthorLength = Resource.PictureAuthorMaxLength - 1; // room for the ellipsis

    private static readonly string[] FileHosts = { "upload.wikimedia.org", "thumb.wikimedia.org" };

    private readonly IHttpClientFactory _httpFactory;

    public WikipediaPictureSource(IHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public bool Handles(string url) => ParsePage(url) != null;

    public async Task<FoundPicture?> FindAsync(string url, CancellationToken cancellationToken)
    {
        if (ParsePage(url) is not var (host, title))
        {
            return null;
        }

        using var http = _httpFactory.CreateClient(ResourcePictureSources.HttpClientName);

        var article = await AskAsync(http, host,
            "prop=pageimages&piprop=name&pilicense=free&redirects=1&titles=" + Uri.EscapeDataString(title), cancellationToken);
        if (Text(article, "pageimage") is not { } fileName)
        {
            return null;
        }

        // Asked on Commons: a file kept only by one Wikipedia is not there and is not taken
        var file = await AskAsync(http, "commons.wikimedia.org",
            $"prop=imageinfo&iiprop=url|size|extmetadata&iiurlwidth={Width}&titles=" + Uri.EscapeDataString("File:" + fileName),
            cancellationToken);
        if (file is not { ValueKind: JsonValueKind.Object } || !file.Value.TryGetProperty("imageinfo", out var infos)
            || infos.ValueKind != JsonValueKind.Array || infos.GetArrayLength() == 0)
        {
            return null;
        }

        var info = infos[0];
        if (!info.TryGetProperty("width", out var width) || width.GetInt32() < MinWidth
            || CreditOf(info) is not { } credit
            || !Uri.TryCreate(Text(info, "thumburl"), UriKind.Absolute, out var picture)
            || picture.Scheme != Uri.UriSchemeHttps || !FileHosts.Contains(picture.Host))
        {
            return null;
        }

        var content = await ResourcePictureSources.DownloadAsync(http, picture.AbsoluteUri, cancellationToken);
        return content == null ? null : new FoundPicture(content, credit);
    }

    /// <summary>The host and the title of the article in an address like https://bg.wikipedia.org/wiki/Спарта.</summary>
    public static (string Host, string Title)? ParsePage(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        // Only a language of Wikipedia: the address is typed by a user and must not lead the server elsewhere
        var host = WikipediaHost().Match(uri.Host.ToLowerInvariant());
        if (!host.Success || !uri.AbsolutePath.StartsWith("/wiki/", StringComparison.Ordinal))
        {
            return null;
        }

        var title = Uri.UnescapeDataString(uri.AbsolutePath["/wiki/".Length..]).Replace('_', ' ').Trim();
        // "|" would ask for several articles at once
        return title.Length is 0 or > 255 || title.Contains('|')
            ? null
            : ($"{host.Groups["language"].Value}.wikipedia.org", title);
    }

    private static PictureCredit? CreditOf(JsonElement info)
    {
        if (!info.TryGetProperty("extmetadata", out var metadata) || metadata.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? Value(string name) => metadata.TryGetProperty(name, out var field) ? Text(field, "value")?.Trim() : null;

        // Portraits ("personality") are fine in a school library; trademarks, banned symbols and the like are not
        if (Value("Restrictions") is { Length: > 0 } restrictions && restrictions != "personality")
        {
            return null;
        }

        var license = Value("License")?.ToLowerInvariant() ?? string.Empty;
        var source = Text(info, "descriptionurl");
        if (!FreeLicense().IsMatch(license) || source == null || source.Length > Resource.PictureSourceUrlMaxLength
            || !source.StartsWith("https://commons.wikimedia.org/", StringComparison.Ordinal))
        {
            return null;
        }

        var isPublicDomain = !license.StartsWith("cc-by", StringComparison.Ordinal);
        // Some authors say exactly how to name them
        var author = DiscoveryText.Clean(Value("Attribution"), MaxAuthorLength);
        if (author.Length == 0)
        {
            author = DiscoveryText.Clean(Value("Artist"), MaxAuthorLength);
        }

        if (author.Length == 0)
        {
            if (!isPublicDomain)
            {
                return null; // the license asks for the author
            }

            author = "Wikimedia Commons";
        }

        var name = license.StartsWith("pd", StringComparison.Ordinal)
            ? "обществено достояние"
            : DiscoveryText.Clean(Value("LicenseShortName"), Resource.PictureLicenseMaxLength - 1);
        var address = Value("LicenseUrl");
        return name.Length == 0 ? null : new PictureCredit(author, name,
            address != null && address.Length <= Resource.PictureLicenseUrlMaxLength && CreativeCommons().IsMatch(address) ? address : null,
            source);
    }

    // The first page of the answer; null when the article or the file does not exist
    private static async Task<JsonElement?> AskAsync(HttpClient http, string host, string query, CancellationToken cancellationToken)
    {
        var body = await ResourcePictureSources.DownloadAsync(
            http, $"https://{host}/w/api.php?action=query&format=json&formatversion=2&{query}", cancellationToken);
        if (body == null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("query", out var result)
                && result.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Array && pages.GetArrayLength() > 0
                ? pages[0].Clone()
                : null;
        }
        catch (JsonException ex)
        {
            throw new HttpRequestException("The answer of Wikimedia is not JSON.", ex);
        }
    }

    private static string? Text(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } && element.Value.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"^(?<language>[a-z]{2,3}(?:-[a-z]{2,10}){0,2}|simple)(?:\.m)?\.wikipedia\.org\z")]
    private static partial Regex WikipediaHost();

    // Public domain, CC0, CC BY and CC BY-SA; "cc-by-nc" and "cc-by-nd" do not match
    [GeneratedRegex(@"^(?:pd\b.*|cc0|cc-zero|cc-by(?:-sa)?-\d.*)\z")]
    private static partial Regex FreeLicense();

    [GeneratedRegex(@"^https?://creativecommons\.org/")]
    private static partial Regex CreativeCommons();
}
