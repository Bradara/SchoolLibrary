using System.ComponentModel.DataAnnotations;
using SchoolLibrary.Data.Common;

namespace SchoolLibrary.Data.Models;

/// <summary>
/// What YouTube said about the video of a resource the last time it was asked. YouTube allows keeping such data, the
/// picture of the video included, for 30 days at most: then it is asked again, or the data is deleted.
/// </summary>
public class ResourceVideo
{
    /// <summary>The beginning of <see cref="Resource.NormalizedUrl"/> of a YouTube video; its id follows.</summary>
    public const string AddressPrefix = "https://youtube.com/watch?v=";

    public const int TextMaxLength = 200;

    [Key]
    public int ResourceId { get; set; }

    public Resource Resource { get; set; } = null!;

    /// <summary>The normalized address that was checked; the resource may have got another one since.</summary>
    [MaxLength(UrlNormalizer.MaxLength)]
    public string Address { get; set; } = string.Empty;

    /// <summary>The title on YouTube; null when the video is not available.</summary>
    [MaxLength(TextMaxLength)]
    public string? Title { get; set; }

    /// <summary>The name of the channel; null when the video is not available.</summary>
    [MaxLength(TextMaxLength)]
    public string? Channel { get; set; }

    /// <summary>When (UTC) YouTube was asked.</summary>
    public DateTime CheckedOn { get; set; }

    /// <summary>Since when (UTC) the video is known to be deleted, private or not allowed on other sites; null when it works.</summary>
    public DateTime? UnavailableSince { get; set; }
}
