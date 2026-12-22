using System.Text.RegularExpressions;

namespace SchoolLibrary.MdPreview;

/// <summary>
/// Which local files the preview may read: Markdown documents that were opened, and pictures in the folder
/// of a document (or below it). Nothing outside that folder and no other kind of file is ever served.
/// </summary>
public static partial class LocalFiles
{
    public static readonly IReadOnlySet<string> MarkdownExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".md", ".markdown" };

    public static readonly IReadOnlyDictionary<string, string> ImageTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".svg"] = "image/svg+xml",
        };

    public static bool IsMarkdown(string path) => MarkdownExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// The full path of <paramref name="relative"/> (as written in the document, URL-encoded or not)
    /// inside <paramref name="folder"/>, or null when it leaves the folder or is not a relative path.
    /// </summary>
    public static string? Resolve(string folder, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains('\0'))
        {
            return null;
        }

        var decoded = Uri.UnescapeDataString(relative.Split('#', '?')[0]);

        if (decoded.Length == 0 || decoded.Contains('\0') || Path.IsPathRooted(decoded) || decoded.StartsWith('/')
            || decoded.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, decoded));
        return full.StartsWith(root, StringComparison.Ordinal) ? full : null;
    }

    /// <summary>The content type of a picture the preview may serve, or null.</summary>
    public static string? ImageType(string path) =>
        ImageTypes.TryGetValue(Path.GetExtension(path), out var type) ? type : null;

    /// <summary>True for the id of a picture uploaded to SchoolLibrary (<c>/Resources/Image/{id}</c>).</summary>
    public static bool IsSiteImageId(string id) => SiteImageId().IsMatch(id);

    [GeneratedRegex("^[0-9a-fA-F]{32}$")]
    private static partial Regex SiteImageId();
}
