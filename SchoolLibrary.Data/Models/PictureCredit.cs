namespace SchoolLibrary.Data.Models;

/// <summary>
/// Who made a picture taken from another site and under what license. The licenses allow showing the picture only
/// with this next to it.
/// </summary>
public sealed record PictureCredit(string Author, string License, string? LicenseUrl, string SourceUrl)
{
    public const string PhetAuthor = "PhET Interactive Simulations, University of Colorado Boulder";
    public const string PhetSite = "https://phet.colorado.edu";

    /// <summary>The whole credit in one line.</summary>
    public string Text => Author == PhetAuthor
        // The exact wording PhET asks for, translated; nothing in it may be changed or left out
        ? $"Симулация на {PhetAuthor}, с лиценз {License} ({PhetSite})."
        : $"Картинка: {Author}, {License}";
}
