namespace SchoolLibrary.Data.Models;

/// <summary>
/// Who made a picture taken from another site and under what license. The licenses allow showing the picture only
/// with this next to it. A picture of a video has the name of the channel and of YouTube.
/// </summary>
public sealed record PictureCredit(string Author, string License, string? LicenseUrl, string SourceUrl)
{
    public const string PhetAuthor = "PhET Interactive Simulations, University of Colorado Boulder";
    public const string PhetSite = "https://phet.colorado.edu";

    /// <summary>Stands in the place of the license: the picture of a video is shown under the terms of YouTube.</summary>
    public const string YouTube = "YouTube";
    public const string YouTubeVideoPrefix = "https://www.youtube.com/watch?v=";

    /// <summary>
    /// The picture of a YouTube video: shown unchanged, with nothing over it, with the icon of YouTube and a link to the
    /// video, and kept for a limited time.
    /// </summary>
    public bool IsYouTube => License == YouTube && SourceUrl.StartsWith(YouTubeVideoPrefix, StringComparison.Ordinal);

    /// <summary>The whole credit in one line.</summary>
    public string Text => Author == PhetAuthor
        // The exact wording PhET asks for, translated; nothing in it may be changed or left out
        ? $"Симулация на {PhetAuthor}, с лиценз {License} ({PhetSite})."
        : $"Картинка: {Author}, {License}";
}
